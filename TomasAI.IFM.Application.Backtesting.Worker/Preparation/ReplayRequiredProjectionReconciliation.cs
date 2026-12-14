using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventProjector.ReadModels;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;

public sealed record ReplayRequiredProjectionReport(int Version, bool Reconciled, string[] Differences,
    long SourceFence, int SourcesInspected, int RequiredSources, int Completed, int AlreadyCompleted,
    int Superseded, int MissingDispositions, int UnresolvedDispositions, int FailedDispositions,
    int IdentityMismatches, int RoutingMismatches, long UnpublishedOutbox, int UnavailableProjectors, int UndecodableSources = 0, string? ContractPlanSha256 = null);

public sealed record ReplayRequiredProjectionDisposition(long EventId, Guid DomainEventId, Guid CommandId, long EventStreamId, long StreamVersion,
    string EventName, string PayloadSha256, string ActorName, string ProjectorName,
    string? Outcome, string? Stage, long? Revision, long UnpublishedOutbox, string[] Problems,
    long? ActualStateStreamId, long? ActualStateStreamVersion, string? ActualStateSourceName,
    string? BlockedReason, string? ErrorMessage);

public sealed record ReplayRequiredProjectionContract(string ActorName, string ProjectorName,
    string SourceEventTypeName, bool UseDurableReplay, string IdempotencyStrategy, bool PublishTerminalEvent);
public sealed record ReplayRequiredProjectionDecodeIssue(long EventId, long EventStreamId, long StreamVersion,
    string EventName, string EventTypeName, string PayloadSha256, string ErrorType);
public sealed record ReplayRequiredProjectionEvidence(ReplayRequiredProjectionReport Summary,
    ReplayRequiredProjectionDisposition[] Dispositions, ReplayRequiredProjectionContract[]? Contracts = null,
    string[]? UnavailableProjectors = null, ReplayRequiredProjectionDecodeIssue[]? DecodeIssues = null);

/// <summary>Observes committed instance requirements and exact owner terminal transitions.
/// It never dispatches, repairs, acknowledges or substitutes a stream checkpoint for a source disposition.</summary>
public sealed class ReplayRequiredProjectionReconciliation(IEventSourceActorDbReadContext source,
    Func<SupervisorProjectionContractPlan> capturePlan)
{
    const int PageSize = 128;
    // Explicit single-run capacity: 4,194,304 source instances, not an unlimited scan.
    // Keep page materialization bounded; hitting this budget still fails reconciliation.
    internal const int MaximumPages = 32768;
    readonly int pageBudget = MaximumPages;

    internal ReplayRequiredProjectionReconciliation(IEventSourceActorDbReadContext source,
        Func<SupervisorProjectionContractPlan> capturePlan, int pageBudget) : this(source, capturePlan)
    {
        if (pageBudget is < 1 or > MaximumPages) throw new ArgumentOutOfRangeException(nameof(pageBudget));
        this.pageBudget = pageBudget;
    }

    public async Task<ReplayRequiredProjectionEvidence> CaptureAsync(CancellationToken token)
    {
        var plan = capturePlan();
        var differences = new List<string>();
        if (plan.UnavailableProjectors.Length != 0 || plan.Contracts.Length == 0)
            differences.Add("Actual registered projector contract plan is incomplete.");
        var dispositions = new List<ReplayRequiredProjectionDisposition>();
        var decodeIssues = new List<ReplayRequiredProjectionDecodeIssue>();
        long cursor = 0, fence = long.MaxValue;
        var inspected = 0;
        var exhausted = false;
        for (var page = 0; page < pageBudget; page++)
        {
            token.ThrowIfCancellationRequested();
            var rows = await source.ReadRequiredProjectionAuditPageAsync(cursor, fence, PageSize, token).ConfigureAwait(false);
            if (rows.Count == 0) { exhausted = true; break; }
            var groups = rows.GroupBy(row => row.Source.EventVersion).ToArray();
            if (groups.Length > PageSize) throw new InvalidDataException("BACKTEST.REQUIRED_PROJECTIONS.PAGE_BOUND");
            foreach (var group in groups)
            {
                var original = group.First();
                if (fence == long.MaxValue) fence = original.SourceFence;
                if (original.Source.EventVersion <= cursor || original.Source.EventVersion > fence
                    || group.Any(row => row.SourceFence != fence || row.Source.EventStreamId != original.Source.EventStreamId
                        || row.Source.StreamVersion != original.Source.StreamVersion
                        || !row.Source.EventData.AsSpan().SequenceEqual(original.Source.EventData)))
                    throw new InvalidDataException("BACKTEST.REQUIRED_PROJECTIONS.SOURCE_FENCE_CHANGED");
                inspected++;
                IEvent instance;
                try
                {
                    // This owning reader restores the versioned event-log envelope, custom entity-ID formatter,
                    // historical Portfolio aliases/null metadata, original origin and authoritative storage EventId.
                    instance = original.Source.ToDomainEvent();
                    if (instance is UnknownEvent) throw new InvalidDataException("Committed source type is unavailable.");
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    // Preserve a failed result without pretending an undecodable instance is optional.
                    decodeIssues.Add(new(original.Source.EventVersion, original.Source.EventStreamId, original.Source.StreamVersion,
                        original.Source.EventName, original.Source.EventTypeName,
                        Convert.ToHexStringLower(SHA256.HashData(original.Source.EventData)), error.GetType().Name));
                    if (decodeIssues.Count <= 8)
                        differences.Add($"Source {original.Source.EventVersion} could not be decoded: {error.GetType().Name}.");
                    cursor = original.Source.EventVersion;
                    continue;
                }
                if (instance is IRequireDurableProjection { RequiresDurableProjection: true } required)
                    dispositions.Add(Evaluate(original, group.ToArray(), instance, required.RequiredProjection, plan));
                cursor = original.Source.EventVersion;
            }
            if (groups.Length < PageSize) { exhausted = true; break; }
        }
        if (decodeIssues.Count != 0) differences.Add($"{decodeIssues.Count} committed sources could not be decoded; complete source references are retained in the original audit evidence.");
        if (!exhausted) differences.Add("Required projection source scan exceeded its explicit page bound.");
        if (exhausted && cursor > 0)
        {
            var advanced = await source.ReadRequiredProjectionAuditPageAsync(cursor, long.MaxValue, 1, token).ConfigureAwait(false);
            if (advanced.Count != 0) differences.Add("Committed sources advanced beyond the pinned final capture fence.");
        }
        var latest = capturePlan();
        if (!plan.Contracts.SequenceEqual(latest.Contracts) || !plan.UnavailableProjectors.SequenceEqual(latest.UnavailableProjectors))
            differences.Add("Registered projector contract plan changed during final capture.");
        if (dispositions.Any(row => row.Problems.Length != 0))
            differences.Add("Committed required sources lack exact successful owning projection dispositions.");
        int Count(string problem) => dispositions.Count(row => row.Problems.Contains(problem, StringComparer.Ordinal));
        var contracts = plan.Contracts.Select(contract => new ReplayRequiredProjectionContract(
            contract.ActorName, contract.ProjectorName, contract.SourceEventType.AssemblyQualifiedName!, contract.UseDurableReplay,
            contract.IdempotencyStrategy.ToString(), contract.PublishTerminalEvent))
            .OrderBy(contract => contract.ActorName, StringComparer.Ordinal).ThenBy(contract => contract.ProjectorName, StringComparer.Ordinal)
            .ThenBy(contract => contract.SourceEventTypeName, StringComparer.Ordinal).ToArray();
        var unavailable = plan.UnavailableProjectors.Order(StringComparer.Ordinal).ToArray();
        var planSha256 = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { Contracts = contracts, UnavailableProjectors = unavailable })));
        var report = new ReplayRequiredProjectionReport(1, differences.Count == 0, differences.ToArray(),
            fence == long.MaxValue ? 0 : fence, inspected, dispositions.Count,
            dispositions.Count(row => row.Problems.Length == 0 && row.Outcome == "Completed"),
            dispositions.Count(row => row.Problems.Length == 0 && row.Outcome == "AlreadyCompleted"),
            dispositions.Count(row => row.Problems.Length == 0 && row.Outcome == "Superseded"),
            Count("MissingDisposition"), Count("UnresolvedDisposition"), Count("FailedDisposition"),
            Count("IdentityMismatch"), Count("RoutingMismatch"), dispositions.Sum(row => row.UnpublishedOutbox),
            plan.UnavailableProjectors.Length, decodeIssues.Count, planSha256);
        return new(report, dispositions.ToArray(), contracts, unavailable, decodeIssues.ToArray());
    }

    internal static ReplayRequiredProjectionDisposition Evaluate(RequiredProjectionAuditRow original,
        IReadOnlyList<RequiredProjectionAuditRow> rows, IEvent instance, DurableProjectionRequirement requirement,
        SupervisorProjectionContractPlan plan)
    {
        var problems = new List<string>();
        var sourceType = instance.GetType();
        if (instance.CommandId != original.Source.CommandId
            || (instance.EventId != 0 && instance.EventId != original.Source.EventVersion)
            || EventWriteIdentityRegistry.Default.GetIdentity(sourceType).EventName != original.Source.EventName)
            problems.Add("IdentityMismatch");
        var contracts = plan.Contracts.Where(contract => contract.SourceEventType == sourceType
            && contract.ActorName == requirement.ActorName && contract.ProjectorName == requirement.ProjectorName).ToArray();
        if (contracts.Length != 1 || !contracts[0].UseDurableReplay
            || contracts[0].IdempotencyStrategy == EventProjectionIdempotencyStrategy.Unspecified)
            problems.Add("RoutingMismatch");
        var owners = rows.Where(row => row.ProjectorName == requirement.ProjectorName).ToArray();
        var owner = owners.Length == 1 ? owners[0] : null;
        if (owner is null) problems.Add("MissingDisposition");
        else
        {
            if (owner.ActorName != requirement.ActorName || owner.StateStreamId != original.Source.EventStreamId
                || owner.StateStreamVersion != original.Source.StreamVersion || owner.StateSourceName != original.Source.EventName
                || owner.Revision is not > 0 || original.Source.EventStreamId <= 0 || original.Source.StreamVersion <= 0)
                problems.Add("IdentityMismatch");
            if (owner.Outcome is "Failed" or "Cancelled" || !string.IsNullOrEmpty(owner.BlockedReason))
                problems.Add("FailedDisposition");
            else if (owner.Outcome is not ("Completed" or "AlreadyCompleted" or "Superseded") || owner.Stage != "Completed")
                problems.Add("UnresolvedDisposition");

        }
        if (original.UnpublishedOutbox != 0) problems.Add("UnpublishedOutbox");
        return new(original.Source.EventVersion, instance.Id, original.Source.CommandId, original.Source.EventStreamId, original.Source.StreamVersion,
            original.Source.EventName, Convert.ToHexStringLower(SHA256.HashData(original.Source.EventData)),
            requirement.ActorName, requirement.ProjectorName, owner?.Outcome, owner?.Stage, owner?.Revision,
            original.UnpublishedOutbox, problems.Distinct(StringComparer.Ordinal).ToArray(),
            owner?.StateStreamId, owner?.StateStreamVersion, owner?.StateSourceName, owner?.BlockedReason, owner?.ErrorMessage);
    }
}
