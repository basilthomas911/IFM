using System.Text.Json;
using System.Security.Cryptography;
using TomasAI.IFM.Application.MarketData.Subscriptions.Persistence;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;

namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;

public sealed record ReplaySubscriptionReconciliationReport(int Version, bool Reconciled, string[] Differences,
    int ObservedBusinessAuthorities, int ExpectedWorkflows, int ExpectedOrders, int ExpectedPositions,
    int UnknownAuthorities, int ActiveBusinessLeases, int PendingHandoffs, int PendingProjectionEvents, int PendingOutbox,
    int RejectedProjectionEvents)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ReplaySingleActorSubscriptionCoverage? SingleActorExecution { get; init; }
}

/// <summary>Original owning-store evidence. Identifiers and source-event references are
/// retained here rather than being treated as comparable economic output.</summary>
public sealed record ReplaySubscriptionReconciliationEvidence(ReplaySubscriptionReconciliationReport Summary,
    DurableSubscriptionSnapshot Snapshot, string[] ExpectedSources,
    IReadOnlyList<ReplayPendingBusinessSource> Handoffs, IReadOnlyList<ReplayPendingBusinessSource> ProjectionEvents,
    IReadOnlyList<DurableSubscriptionOutboxItem> Outbox, IReadOnlyList<DurableCompactionProof> TerminalCompactionProofs,
    IReadOnlyList<CommittedBusinessProjectionIssue> RejectedSources);

public sealed record ReplayPendingBusinessSource(long EventStreamId, long EventVersion, long StreamVersion,
    string EventName, Guid CommandId, int OriginalPayloadBytes, string OriginalPayloadSha256);

/// <summary>Final read-only audit. It never realizes intent, acknowledges an outbox,
/// repairs a handoff, requests an actor or removes resident baseline subscriptions.</summary>
public sealed class ReplaySubscriptionReconciliation(IDurableSubscriptionIntentStore intent,
    ICommittedBusinessEventJournal journal, IReadOnlyList<string> businessEventNames)
{
    static readonly string[] Kinds = ["IntrinsicTimeWorkflow", "TradeOrder", "TradePosition"];

    public async Task<ReplaySubscriptionReconciliationEvidence> CaptureAsync(IReadOnlyList<string> expectedSources,
        int establishedTrades, bool requireFlat, CancellationToken token)
    {
        if (businessEventNames.Count == 0) throw new InvalidOperationException("BACKTEST.SUBSCRIPTIONS.BUSINESS_EVENT_CATALOG_REQUIRED");
        var expected = expectedSources.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (expectedSources.Count != expected.Length || establishedTrades < 0
            || expected.Any(id => !Kinds.Any(kind => id.StartsWith(kind + ":", StringComparison.Ordinal) && id.Length > kind.Length + 1)))
            throw new ArgumentException("Exact distinct business source identities are required.", nameof(expectedSources));
        var snapshot = DurableSubscriptionContract.Freeze(await intent.ReadAsync("IFM", "GLBX.MDP3", token).ConfigureAwait(false));
        var handoffs = await journal.ReadPendingHandoffsAsync(token).ConfigureAwait(false);
        var projections = await journal.ReadPendingAsync(businessEventNames, token).ConfigureAwait(false);
        var issues = await journal.ReadIssuesAsync(businessEventNames, token).ConfigureAwait(false);
        var outbox = await intent.ReadPendingOutboxAsync("IFM", "GLBX.MDP3", 1000, token).ConfigureAwait(false);
        var terminalProofs = new List<DurableCompactionProof>();
        foreach (var group in expected.Where(id => !snapshot.Authorities.Any(a => a.SourceId == id)).Chunk(4))
        {
            var requests = group.Select(id =>
            {
                var colon = id.IndexOf(':');
                return new DurableCompactionRequest(id, new(id[..colon], id[(colon + 1)..], "SelectedContracts"));
            }).ToArray();
            // The owning API checks exact snapshot revision, owner, persisted
            // terminal state and absence. Unknown/missing sources cannot forge it.
            try
            {
                var proofs = await intent.ReadCompactionProofsAsync("IFM", "GLBX.MDP3", snapshot.Revision, requests, token).ConfigureAwait(false);
                if (proofs is not null) terminalProofs.AddRange(proofs.Where(proof => group.Contains(proof.SourceId, StringComparer.Ordinal)
                    && proof.SourceVersion > 0 && proof.SourceEventId != Guid.Empty && proof.FactDigest.Length == 64
                    && proof.FactDigest.All(Uri.IsHexDigit)));
            }
            catch (InvalidDataException) { /* Missing/foreign/nonterminal owner remains missing evidence below. */ }
            catch (InvalidOperationException error) when (error.Message == "Committed source was superseded by a newer handoff")
            { /* Missing or superseded exact revision is never release proof. */ }
        }
        var latest = DurableSubscriptionContract.Freeze(await intent.ReadAsync("IFM", "GLBX.MDP3", token).ConfigureAwait(false));
        var differences = new List<string>();
        if (snapshot.Scope != "IFM" || snapshot.Dataset != "GLBX.MDP3") differences.Add("Subscription snapshot has a foreign scope or dataset.");
        if (!JsonSerializer.SerializeToUtf8Bytes(snapshot).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(latest)))
            differences.Add("Subscription authority changed during final read-only capture.");
        var business = snapshot.Authorities.Where(a => Kinds.Contains(a.Owner.WorkflowType, StringComparer.Ordinal)).ToArray();
        if (business.Select(a => a.SourceId).Distinct(StringComparer.Ordinal).Count() != business.Length)
            differences.Add("Business source authority identities are duplicated.");
        if (business.Any(a => a.SourceId != a.Owner.WorkflowType + ":" + a.Owner.WorkflowId
            || a.Owner.LegId != "SelectedContracts" || a.SourceVersion <= 0 || a.SourceEventId == Guid.Empty
            || string.IsNullOrWhiteSpace(a.FactDigest))) differences.Add("Business authority lacks exact committed source provenance.");
        var workflows = expected.Count(id => id.StartsWith("IntrinsicTimeWorkflow:", StringComparison.Ordinal));
        var orders = expected.Count(id => id.StartsWith("TradeOrder:", StringComparison.Ordinal));
        var positions = expected.Count(id => id.StartsWith("TradePosition:", StringComparison.Ordinal));
        if (establishedTrades > 0 && (workflows == 0 || orders == 0 || positions != establishedTrades))
            differences.Add("Actual established trades lack complete workflow, order and position coverage.");
        if (expected.Any(id => !business.Any(a => a.SourceId == id) && !terminalProofs.Any(proof => proof.SourceId == id)))
            differences.Add("Expected committed business source authority and exact terminal-compaction proof are missing.");
        var unknown = business.Count(a => a.Status == DurableAuthorityStatus.Unknown);
        var activeLeases = business.Sum(a => a.Leases.Count);
        if (unknown != 0) differences.Add("Business subscription authority remains Unknown.");
        if (requireFlat && (activeLeases != 0 || business.Any(a => a.Status != DurableAuthorityStatus.Terminal)))
            differences.Add("Expected flat closing left nonterminal business authority or selected-contract leases.");
        if (handoffs.Count != 0) differences.Add("Committed business handoffs remain pending.");
        if (projections.Count != 0) differences.Add("Committed subscription projections remain pending.");
        if (outbox.Count != 0) differences.Add("Durable subscription delivery outbox remains pending.");
        if (issues.Count != 0) differences.Add("Committed business sources remain rejected or quarantined.");
        var report = new ReplaySubscriptionReconciliationReport(1, differences.Count == 0, differences.ToArray(),
            business.Select(a => a.SourceId).Concat(terminalProofs.Select(proof => proof.SourceId)).Distinct(StringComparer.Ordinal).Count(),
            workflows, orders, positions, unknown, activeLeases, handoffs.Count, projections.Count, outbox.Count, issues.Count);
        return new(report, snapshot, expected, handoffs.Select(Reference).ToArray(), projections.Select(Reference).ToArray(), outbox, terminalProofs, issues);
    }

    static ReplayPendingBusinessSource Reference(EventLogReadModel row) => new(row.EventStreamId, row.EventVersion,
        row.StreamVersion, row.EventName, row.CommandId, row.EventData.Length, Convert.ToHexStringLower(SHA256.HashData(row.EventData)));
}
