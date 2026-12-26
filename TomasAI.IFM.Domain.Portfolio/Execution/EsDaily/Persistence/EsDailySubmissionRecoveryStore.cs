using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;
using static TomasAI.IFM.Domain.Portfolio.Financial.Repository.FinancialRepositorySupport;

namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;

/// <summary>
/// Off-path durable fence preparation. The host must first exclude its old physical submitter.
/// This repository never arms an actor, submits an order or releases a financial encumbrance.
/// </summary>
public sealed class EsDailySubmissionRecoveryStore(IPostgresEventTransaction transactions, ITradeBroker broker)
{
    /// <summary>Reads the prior owner's committed retirement; rollover never discards lane history.</summary>
    public Task<EsDailyStandingGrantRetiredEvent?> ReadRetirementAsync(EsDailyExecutionGrant previous, CancellationToken token = default)
        => new TomasAI.IFM.Domain.Portfolio.Financial.Repository.PortfolioFinancialStore(transactions)
            .ReadOperationAsync<EsDailyStandingGrantRetiredEvent>(previous.PortfolioId, previous.OwnerGeneration, token: token);
    /// <summary>
    /// A new physical recovery uses a new attempt ID. Lost replies reuse that ID and its already committed request.
    /// Metadata inspection supports grant rollover or fences advanced by another qualified control operation.
    /// It never substitutes metadata for full order/position recovery.
    /// </summary>
    public async Task<EsDailySubmissionRecoveryEvidence> CaptureFromCurrentOwnerAsync(EsDailyExecutionGrant grant,
        Guid recoveryAttemptId, int maximumRecords, EsDailyTradeExecutionCheckpointEvent? known = null, CancellationToken token = default)
    {
        if (recoveryAttemptId == Guid.Empty || maximumRecords is < 1 or > 1_000_000 || !broker.SupportsSubmissionOwnershipInspection ||
            !broker.SupportsAcknowledgedSubmissionRecovery || broker.Environment != BrokerEnvironment.Emulator ||
            grant.AccountAlias != broker.AccountAlias || grant.CommittedEventId <= 0 ||
            grant.Lane != $"Emulator/{Uri.EscapeDataString(broker.AccountAlias)}/ES/Daily")
            throw new NotSupportedException("Current-owner recovery requires a committed exact-scope grant and qualified inspection/full-history ports.");
        var stream = $"EsDailySubmissionRecoveryAttempt.{grant.PortfolioId}.{grant.GrantId:N}.{recoveryAttemptId:N}";
        var minimum = known?.Exposure?.SnapshotRevision ?? 0;
        var intent = await ReadAttemptAsync(stream, grant, recoveryAttemptId, maximumRecords, minimum, token).ConfigureAwait(false);
        if (intent is null)
        {
            var inspection = await broker.ReadSubmissionOwnershipAsync(token).ConfigureAwait(false);
            if (inspection.AccountAlias != grant.AccountAlias || inspection.OwnerEpoch < (known?.BrokerOwnerEpoch ?? 0) ||
                inspection.BrokerGeneration <= 0 || inspection.CommitRevision < minimum || inspection.ObservedAtUtc.Kind != DateTimeKind.Utc)
                throw new InvalidDataException("Broker owner inspection conflicts with the committed local recovery cut.");
            intent = await transactions.ExecuteOnceAsync(async (db, cancellation) =>
            {
                await LockAuthorityAsync(db, grant.PortfolioId, null, cancellation).ConfigureAwait(false);
                var active = await EsDailyStandingGrantRetirement.ReadActiveAsync(db, grant.PortfolioId, grant.GrantId, cancellation).ConfigureAwait(false);
                DemandSameGrant(active, grant);
                var existing = await db.ReadLatestCommittedEventAsync(stream, cancellation).ConfigureAwait(false);
                if (existing is not null) return ValidateAttempt(existing.ToDomainEvent(), grant, recoveryAttemptId, maximumRecords, minimum);
                var now = db.BusinessTime.GetUtcNow().UtcDateTime;
                if (inspection.ObservedAtUtc > now || now - inspection.ObservedAtUtc > TimeSpan.FromSeconds(2))
                    throw new InvalidDataException("Broker owner inspection expired before request preparation.");
                var source = new EsDailySubmissionRecoveryRequestedEvent { Id = Guid.NewGuid(), CommandId = recoveryAttemptId,
                    AggregateId = stream, Subject = new(ActorType.Event, ArmEsDailyExecutionCommand.Actor,
                        nameof(EsDailySubmissionRecoveryRequestedEvent), grant.Lane), ReceivedOn = now, Grant = active,
                    ExpectedBrokerOwnerEpoch = inspection.OwnerEpoch, MinimumBrokerCommitRevision = minimum, MaximumRecoveryRecords = maximumRecords,
                    InspectedBrokerGeneration = inspection.BrokerGeneration, InspectedBrokerCommitRevision = inspection.CommitRevision,
                    BrokerOwnershipObservedAtUtc = inspection.ObservedAtUtc };
                await db.AppendAsync(new(stream, recoveryAttemptId, source, 0), cancellation).ConfigureAwait(false);
                return source;
            }, token).ConfigureAwait(false);
        }
        return await CapturePreparedAsync(intent, known, inspected: true, token).ConfigureAwait(false);
    }

    Task<EsDailySubmissionRecoveryRequestedEvent?> ReadAttemptAsync(string stream, EsDailyExecutionGrant grant, Guid attempt,
        int maximum, long minimum, CancellationToken token) => transactions.ExecuteOnceAsync(async (db, cancellation) =>
    {
        await LockAuthorityAsync(db, grant.PortfolioId, null, cancellation).ConfigureAwait(false);
        DemandSameGrant(await EsDailyStandingGrantRetirement.ReadActiveAsync(db, grant.PortfolioId, grant.GrantId, cancellation).ConfigureAwait(false), grant);
        var row = await db.ReadLatestCommittedEventAsync(stream, cancellation).ConfigureAwait(false);
        return row is null ? null : ValidateAttempt(row.ToDomainEvent(), grant, attempt, maximum, minimum);
    }, token);

    static EsDailySubmissionRecoveryRequestedEvent ValidateAttempt(IEvent? source, EsDailyExecutionGrant grant, Guid attempt, int maximum, long minimum)
    {
        if (source is not EsDailySubmissionRecoveryRequestedEvent original || original.CommandId != attempt ||
            original.MaximumRecoveryRecords != maximum || original.MinimumBrokerCommitRevision != minimum || original.InspectedBrokerGeneration <= 0)
            throw new InvalidDataException("Reuse the immutable prepared recovery attempt.");
        DemandSameGrant(original.Grant, grant);
        return original;
    }

    static void DemandSameGrant(EsDailyExecutionGrant left, EsDailyExecutionGrant right)
    {
        if (FinancialCanonicalHash.Compute(left) != FinancialCanonicalHash.Compute(right))
            throw new InvalidDataException("Recovery authority differs from the current committed grant.");
    }
    /// <summary>Exact keyed fence head, independent of a possibly lost private risk tail. This never arms an actor.</summary>
    public Task<long> ReadRecordedOwnerEpochAsync(EsDailyExecutionGrant grant, CancellationToken token = default)
        => transactions.ExecuteOnceAsync(async (db, cancellation) =>
        {
            var row = await db.ReadLatestCommittedEventAsync(OwnerStream(grant), cancellation).ConfigureAwait(false);
            if (row is null) return 0L;
            if (row.ToDomainEvent() is not EsDailySubmissionRecoveryCompletedEvent source ||
                source.GrantId != grant.GrantId || source.OwnerGeneration != grant.OwnerGeneration || source.BrokerOwnerEpoch <= 0)
                throw new InvalidDataException("The committed recovery owner head is invalid.");
            return source.BrokerOwnerEpoch;
        }, token);

    public async Task<EsDailySubmissionRecoveryEvidence> CaptureAsync(EsDailyExecutionGrant grant,
        long expectedBrokerEpoch, long minimumBrokerCommitRevision, int maximumRecords,
        EsDailyTradeExecutionCheckpointEvent? known = null, CancellationToken token = default)
    {
        if (broker.Environment != BrokerEnvironment.Emulator || !broker.SupportsAcknowledgedSubmissionRecovery ||
            grant.AccountAlias != broker.AccountAlias || grant.CommittedEventId <= 0 || grant.PortfolioId <= 0 ||
            grant.GrantId == Guid.Empty || grant.OwnerGeneration == Guid.Empty || expectedBrokerEpoch < 0 ||
            minimumBrokerCommitRevision < 0 || maximumRecords is < 1 or > 1_000_000 ||
            grant.Lane != $"Emulator/{Uri.EscapeDataString(broker.AccountAlias)}/ES/Daily" ||
            known is not null && (known.Grant?.GrantId != grant.GrantId || known.OwnerGeneration != grant.OwnerGeneration ||
                known.BrokerOwnerEpoch != expectedBrokerEpoch))
            throw new InvalidDataException("Recovery requires a committed owning grant, exact qualified account and bounded source cut.");

        var intent = await PrepareAsync(grant, expectedBrokerEpoch, minimumBrokerCommitRevision, maximumRecords, token)
            .ConfigureAwait(false);
        return await CapturePreparedAsync(intent, known, inspected: false, token).ConfigureAwait(false);
    }

    async Task<EsDailySubmissionRecoveryEvidence> CapturePreparedAsync(EsDailySubmissionRecoveryRequestedEvent intent,
        EsDailyTradeExecutionCheckpointEvent? known, bool inspected, CancellationToken token)
    {
        // No broker side effect is attempted before the exact request is committed. Lost replies reuse the persisted ID.
        var result = await broker.CaptureSubmissionRecoveryAsync(new(intent.Grant.AccountAlias,
            intent.ExpectedBrokerOwnerEpoch, intent.MinimumBrokerCommitRevision, intent.MaximumRecoveryRecords)
            { RecoveryOperationId = intent.Id }, token).ConfigureAwait(false);
        if (result.OwnerEpoch != intent.ExpectedBrokerOwnerEpoch + 1 || result.CommitRevision < intent.MinimumBrokerCommitRevision ||
            inspected && (result.CommitRevision < intent.InspectedBrokerCommitRevision || result.BrokerGeneration < intent.InspectedBrokerGeneration))
            throw new InvalidDataException("Broker recovery did not cover the persisted fence request.");
        var evidence = EsDailyBrokerRecoveryNormalizer.Normalize(intent.Grant, result, intent.Id, known);
        await RecordCompletedAsync(intent.Grant, evidence, intent.ExpectedBrokerOwnerEpoch, inspected, token).ConfigureAwait(false);
        return evidence;
    }

    Task RecordCompletedAsync(EsDailyExecutionGrant grant, EsDailySubmissionRecoveryEvidence evidence, long expectedEpoch, bool inspected, CancellationToken token)
        => transactions.ExecuteOnceAsync(async (db, cancellation) =>
        {
            await LockAuthorityAsync(db, grant.PortfolioId, null, cancellation).ConfigureAwait(false);
            var active = await EsDailyStandingGrantRetirement.ReadActiveAsync(db, grant.PortfolioId, grant.GrantId, cancellation).ConfigureAwait(false);
            Require(FinancialCanonicalHash.Compute(active) == FinancialCanonicalHash.Compute(grant),
                FinancialReasons.AuthorityDenied, "Recovered grant changed before owner-fence publication.");
            var stream = OwnerStream(grant);
            var row = await db.ReadLatestCommittedEventAsync(stream, cancellation).ConfigureAwait(false);
            var previous = row?.ToDomainEvent() as EsDailySubmissionRecoveryCompletedEvent;
            if (row is not null && previous is null) throw new InvalidDataException("Unexpected recovery owner head type.");
            if (previous?.BrokerOwnerEpoch == evidence.BrokerOwnerEpoch)
            {
                if (previous.RecoveryRequestId != evidence.RecoveryOperationId || previous.OwnerGeneration != grant.OwnerGeneration)
                    throw new InvalidDataException("The recovery fence has conflicting ownership.");
                return true;
            }
            if ((previous?.BrokerOwnerEpoch ?? 0) > expectedEpoch || !inspected && (previous?.BrokerOwnerEpoch ?? 0) != expectedEpoch ||
                evidence.BrokerOwnerEpoch != expectedEpoch + 1)
                throw new InvalidDataException("Recovery owner fence has a gap or is stale.");
            var source = new EsDailySubmissionRecoveryCompletedEvent { Id = Guid.NewGuid(), CommandId = evidence.RecoveryOperationId,
                AggregateId = stream, Subject = new(ActorType.Event, ArmEsDailyExecutionCommand.Actor,
                    nameof(EsDailySubmissionRecoveryCompletedEvent), grant.Lane), ReceivedOn = db.BusinessTime.GetUtcNow().UtcDateTime,
                GrantId = grant.GrantId, OwnerGeneration = grant.OwnerGeneration, BrokerOwnerEpoch = evidence.BrokerOwnerEpoch,
                BrokerCommitRevision = evidence.BrokerCommitRevision, RecoveryRequestId = evidence.RecoveryOperationId,
                ExpectedPreviousBrokerOwnerEpoch = expectedEpoch };
            // Latest-event payload reads intentionally do not populate StreamVersion. Read the keyed committed head.
            var head = await db.ReadCommittedStreamRevisionAsync(stream, cancellation).ConfigureAwait(false);
            await db.AppendAsync(new(stream, source.CommandId, source, head), cancellation).ConfigureAwait(false);
            return true;
        }, token);

    static string OwnerStream(EsDailyExecutionGrant grant) => $"EsDailySubmissionRecoveryOwner.{grant.PortfolioId}.{grant.GrantId:N}";

    Task<EsDailySubmissionRecoveryRequestedEvent> PrepareAsync(EsDailyExecutionGrant grant, long epoch,
        long minimum, int maximum, CancellationToken token)
        => transactions.ExecuteOnceAsync(async (db, cancellation) =>
        {
            // The ordinary financial lock serializes this request against grant retirement/configuration replacement.
            await LockAuthorityAsync(db, grant.PortfolioId, null, cancellation).ConfigureAwait(false);
            var active = await EsDailyStandingGrantRetirement.ReadActiveAsync(db, grant.PortfolioId, grant.GrantId, cancellation)
                .ConfigureAwait(false);
            Require(FinancialCanonicalHash.Compute(active) == FinancialCanonicalHash.Compute(grant),
                FinancialReasons.AuthorityDenied, "Recovery grant is not the current committed financial authority.");
            var stream = $"EsDailySubmissionRecovery.{grant.PortfolioId}.{grant.GrantId:N}.{epoch}";
            var previous = await db.ReadLatestCommittedEventAsync(stream, cancellation).ConfigureAwait(false);
            if (previous is not null)
            {
                if (previous.ToDomainEvent() is not EsDailySubmissionRecoveryRequestedEvent original ||
                    original.MinimumBrokerCommitRevision != minimum || original.MaximumRecoveryRecords != maximum ||
                    original.ExpectedBrokerOwnerEpoch != epoch ||
                    FinancialCanonicalHash.Compute(original.Grant) != FinancialCanonicalHash.Compute(grant))
                    throw new InvalidDataException("Reuse the original committed recovery request for this owner epoch.");
                return original;
            }
            var ownerRow = await db.ReadLatestCommittedEventAsync(OwnerStream(grant), cancellation).ConfigureAwait(false);
            var ownerHead = ownerRow?.ToDomainEvent() as EsDailySubmissionRecoveryCompletedEvent;
            if (ownerRow is not null && ownerHead is null || (ownerHead?.BrokerOwnerEpoch ?? 0) != epoch)
                throw new InvalidDataException("A new recovery request must continue the exact committed owner-fence head.");
            var id = Guid.NewGuid();
            var intent = new EsDailySubmissionRecoveryRequestedEvent { Id = id, CommandId = id, AggregateId = stream,
                Subject = new(ActorType.Event, ArmEsDailyExecutionCommand.Actor, nameof(EsDailySubmissionRecoveryRequestedEvent),
                    grant.Lane), ReceivedOn = db.BusinessTime.GetUtcNow().UtcDateTime, Grant = active,
                ExpectedBrokerOwnerEpoch = epoch, MinimumBrokerCommitRevision = minimum, MaximumRecoveryRecords = maximum };
            await db.AppendAsync(new(stream, id, intent, 0), cancellation).ConfigureAwait(false);
            return intent;
        }, token);
}
