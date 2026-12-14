using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.PortfolioDb;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.CapacityReservation.Model;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;
using static TomasAI.IFM.Domain.Portfolio.Financial.Repository.FinancialRepositorySupport;

namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;

/// <summary>Off-path retire/fence/reconcile coordination. No fills, cancellation or broker lifecycle is implemented here.</summary>
public sealed class EsDailyStandingGrantRetirement(IPostgresEventTransaction transactions, ITradeBroker broker)
{
    public async Task<EsDailyStandingGrantRetiredEvent> RetireAsync(RetireEsDailyStandingGrantCommand command, CancellationToken token = default)
    {
        var replay = await new PortfolioFinancialStore(transactions).ReadOperationAsync<EsDailyStandingGrantRetiredEvent>(command.PortfolioId,
            command.OperationId, command.InputSha256, token).ConfigureAwait(false);
        if (replay is not null) return replay;
        if (broker.Environment != BrokerEnvironment.Emulator || !broker.SupportsAcknowledgedSubmissionRecovery)
            throw new NotSupportedException("Standing grant retirement requires the qualified isolated emulator recovery port.");
        var intent = await PrepareAsync(command, token).ConfigureAwait(false);
        var recovered = await broker.CaptureSubmissionRecoveryAsync(new(intent.Grant.AccountAlias, intent.ExpectedBrokerOwnerEpoch,
            intent.MinimumBrokerCommitRevision, intent.MaximumRecoveryRecords) { RecoveryOperationId = intent.Id }, token).ConfigureAwait(false);
        Require(recovered.AccountAlias == intent.Grant.AccountAlias && recovered.OwnerEpoch > intent.ExpectedBrokerOwnerEpoch &&
            recovered.CommitRevision >= intent.MinimumBrokerCommitRevision && recovered.Account.Complete &&
            recovered.Account.AccountAlias == intent.Grant.AccountAlias && recovered.Account.Currency == "USD" &&
            recovered.Account.Generation == recovered.BrokerGeneration && recovered.Account.Positions.Length == 0 &&
            recovered.Account.SourceSequence == recovered.CommitRevision &&
            recovered.Orders.All(x => x.Filled || x.Cancelled), FinancialReasons.InvalidLifecycle,
            "The grant remains encumbered: the fenced broker account still has a position or working order.");
        // Broker owner validates again under its ledger lock. Lost replies can repeat this exact release safely.
        await broker.ReleaseSubmissionOwnershipAsync(recovered.OwnerEpoch, token).ConfigureAwait(false);
        return await transactions.ExecuteOnceAsync(async (db, cancellation) =>
        {
            var completed = await ReadOperationAsync<EsDailyStandingGrantRetiredEvent>(db, command.PortfolioId,
                command.OperationId, command.InputSha256, cancellation).ConfigureAwait(false);
            if (completed is not null) return completed;
            var authority = await LockAuthorityAsync(db, command.PortfolioId, null, cancellation).ConfigureAwait(false);
            completed = await ReadOperationAsync<EsDailyStandingGrantRetiredEvent>(db, command.PortfolioId,
                command.OperationId, command.InputSha256, cancellation).ConfigureAwait(false);
            if (completed is not null) return completed;
            var active = await ReadActiveAsync(db, command.PortfolioId, command.Body.GrantId, cancellation).ConfigureAwait(false);
            Require(active == intent.Grant || FinancialCanonicalHash.Compute(active) == FinancialCanonicalHash.Compute(intent.Grant),
                FinancialReasons.RequestMismatch, "The grant changed after its durable retirement request.");
            var cash = Convert.ToDecimal(await db.ScalarAsync(PortfolioDbSql.Financial_EsDailyStandingGrant_BookCash,
                [active.BookId], cancellation).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
            Require(cash == recovered.Account.CashBalance, FinancialReasons.UnreconciledMigration,
                "The grant remains encumbered until ledger cash agrees with the fenced broker account.");
            var revision = checked(authority.Revision + 1);
            await ReleaseEnvelopeAsync(db, active, revision, cancellation).ConfigureAwait(false);
            completed = new() { Id = Guid.NewGuid(), CommandId = command.CommandId,
                Subject = command.Subject with { ActorType = ActorType.Event, Verb = nameof(EsDailyStandingGrantRetiredEvent) },
                OperationId = command.OperationId, PortfolioId = command.PortfolioId, InputHash = command.InputSha256,
                CommittedAtUtc = db.BusinessTime.GetUtcNow().UtcDateTime, ReceivedOn = db.BusinessTime.GetUtcNow().UtcDateTime,
                AggregateId = command.StreamId, Grant = active, FinancialRevision = revision, BrokerOwnerEpoch = recovered.OwnerEpoch,
                BrokerCommitRevision = recovered.CommitRevision, RetirementIntentId = intent.Id };
            await SaveOutcomeAsync(db, command, completed, revision, false, cancellation).ConfigureAwait(false);
            await LedgerFinancialProjection.RecordAppliedAsync(db, completed, revision, cancellation).ConfigureAwait(false);
            return completed;
        }, token).ConfigureAwait(false);
    }

    Task<EsDailyStandingGrantRetirementRequestedEvent> PrepareAsync(RetireEsDailyStandingGrantCommand command, CancellationToken token)
        => transactions.ExecuteOnceAsync(async (db, cancellation) =>
        {
            var stream = $"EsDailyStandingGrantRetirement.{command.PortfolioId}.{command.Body.GrantId:N}";
            var authority = await LockAuthorityAsync(db, command.PortfolioId, null, cancellation).ConfigureAwait(false);
            var previous = await db.ReadLatestCommittedEventAsync(stream, cancellation).ConfigureAwait(false);
            if (previous is not null)
            {
                Require(previous.ToDomainEvent() is EsDailyStandingGrantRetirementRequestedEvent original &&
                    original.OperationId == command.OperationId && original.CommandId == command.CommandId && original.InputHash == command.InputSha256,
                    FinancialReasons.RequestMismatch, "Reuse the original standing grant retirement operation.");
                return (EsDailyStandingGrantRetirementRequestedEvent)previous.ToDomainEvent()!;
            }
            FinancialRequestValidation.Demand(command, "EsDailyGrantRetire", db.BusinessTime.GetUtcNow().UtcDateTime);
            Require(command.ExpectedFinancialRevision == authority.Revision && command.Body.GrantId != Guid.Empty &&
                command.Body.ExpectedBrokerOwnerEpoch > 0 && command.Body.MinimumBrokerCommitRevision >= 0 &&
                command.Body.MaximumRecoveryRecords is > 0 and <= 1_000_000 && command.InputSha256 == FinancialCanonicalHash.Request(command) &&
                command.CommandId != Guid.Empty && command.OperationId != Guid.Empty &&
                command.EntityId.PortfolioId == command.PortfolioId && command.EntityId.OperationId == command.OperationId,
                FinancialReasons.InvalidContract, "Retirement identity, financial revision or broker fence is invalid.");
            var grant = await ReadActiveAsync(db, command.PortfolioId, command.Body.GrantId, cancellation).ConfigureAwait(false);
            Require(grant.AccountAlias == broker.AccountAlias, FinancialReasons.AuthorityDenied, "Retirement broker account does not own this grant.");
            var intent = new EsDailyStandingGrantRetirementRequestedEvent { Id = Guid.NewGuid(), CommandId = command.CommandId,
                OperationId = command.OperationId, InputHash = command.InputSha256, Subject = new(ActorType.Event,
                    IssueEsDailyStandingGrantCommand.Actor, nameof(EsDailyStandingGrantRetirementRequestedEvent), grant.GrantId.ToString("N")),
                AggregateId = stream, ReceivedOn = db.BusinessTime.GetUtcNow().UtcDateTime, Grant = grant,
                ExpectedBrokerOwnerEpoch = command.Body.ExpectedBrokerOwnerEpoch, MinimumBrokerCommitRevision = command.Body.MinimumBrokerCommitRevision,
                MaximumRecoveryRecords = command.Body.MaximumRecoveryRecords };
            await db.AppendAsync(new(stream, command.CommandId, intent, 0), cancellation).ConfigureAwait(false);
            return intent;
        }, token);

    internal static async Task<EsDailyExecutionGrant> ReadActiveAsync(EnlistedEventTransaction db, int portfolioId, Guid grantId, CancellationToken token)
    {
        var rows = await db.QueryAsync(PortfolioDbSql.Financial_EsDailyStandingGrant_ReadActive, [portfolioId],
            row => (Id: row.GetGuid(0), Grant: Decode<EsDailyExecutionGrant>(row.GetString(1))), token).ConfigureAwait(false);
        var grant = rows.SingleOrDefault(x => x.Id == grantId).Grant;
        Require(grant is not null, FinancialReasons.AuthorityDenied, "An active standing grant was not found.");
        return grant!;
    }

    internal static async Task ReleaseEnvelopeAsync(EnlistedEventTransaction db, EsDailyExecutionGrant grant, long revision, CancellationToken token)
    {
        Require(await db.ExecuteAsync(PortfolioDbSql.Financial_EsDailyStandingGrant_Release,
            [grant.PortfolioId, grant.GrantId, revision], token).ConfigureAwait(false) == 1,
            FinancialReasons.RevisionConflict, "The grant has already changed or been released.");
        foreach (var exposure in grant.Envelope.Exposures)
            await CapacityReservationStore.ApplyUsageAsync(db, grant.PortfolioId,
                CapacityReservationStore.CalculateUsage(exposure, (1, 0, 0), (0, 0, 0)), revision, token).ConfigureAwait(false);
    }
}
