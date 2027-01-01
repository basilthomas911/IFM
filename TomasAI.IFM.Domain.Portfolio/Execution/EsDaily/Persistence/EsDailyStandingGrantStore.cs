using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.PortfolioDb;
using TomasAI.IFM.Domain.Portfolio.CapacityReservation.Model;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Shared.EventSourcing;
using static TomasAI.IFM.Domain.Portfolio.Financial.Repository.FinancialRepositorySupport;

namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;

/// <summary>Exact trusted Development binding. Never supplied by a command, publication or broker message.</summary>
public sealed record EsDailyDevelopmentAccountBinding(int PortfolioId, int BookId, int FundId,
    string FinancialReference, string BrokerAlias, Guid GrantId, Guid OwnerGeneration, string Manifest, string Contract)
{
    public bool Matches(FinancialBookConfiguration book, IssueEsDailyStandingGrantCommand request) =>
        book.Environment == "Emulator" && book.Currency == "USD" && PortfolioId == book.PortfolioId &&
        PortfolioId == request.PortfolioId && BookId == book.BookId && FundId == request.Body.FundId &&
        !string.IsNullOrWhiteSpace(FinancialReference) && book.ExecutionAccountReference == FinancialReference &&
        !string.IsNullOrWhiteSpace(BrokerAlias) && request.Body.AccountAlias == BrokerAlias &&
        GrantId == request.Body.GrantId && OwnerGeneration == request.Body.OwnerGeneration &&
        Manifest == request.Body.PolicyHash && Contract == request.Body.ExactContract &&
        request.Body.DeploymentAuthorities is { Length: 4 };
}

/// <summary>Off-path financial grant issuance under the same durable authority lock as legacy writers.</summary>
public sealed class EsDailyStandingGrantStore(IPostgresEventTransaction transactions, EsDailyDevelopmentAccountBinding? development = null)
{
    public Task<EsDailyExecutionGrant?> FindActiveAsync(int portfolio, Guid grant, CancellationToken token)
        => transactions.ExecuteOnceAsync(async (db, ct) =>
        {
            var rows = await db.QueryAsync(PortfolioDbSql.Financial_EsDailyStandingGrant_ReadActive, [portfolio],
                row => (Id: row.GetGuid(0), Grant: Decode<EsDailyExecutionGrant>(row.GetString(1))), ct).ConfigureAwait(false);
            return rows.SingleOrDefault(x => x.Id == grant).Grant;
        },token);

    public Task<EsDailyExecutionGrant> ReadActiveAsync(int portfolio, Guid grant, CancellationToken token)
        => transactions.ExecuteOnceAsync((db, ct) => EsDailyStandingGrantRetirement.ReadActiveAsync(db, portfolio, grant, ct), token);

    public Task ReplayAsync(EsDailyStandingGrantRetiredEvent source, CancellationToken token = default)
    {
        if (source.EventId <= 0 || source.Id == Guid.Empty || source.BrokerOwnerEpoch <= 0 || source.RetirementIntentId == Guid.Empty ||
            source.Grant.PortfolioId != source.PortfolioId || source.FinancialRevision <= source.Grant.GrantRevision)
            throw new InvalidDataException("Grant retirement reconstruction requires complete committed facts.");
        return transactions.ExecuteOnceAsync(async (db, cancellation) =>
        {
            await db.ScalarAsync(PortfolioDbSql.Financial_LedgerConfigurationStore_Select01, [source.PortfolioId], cancellation).ConfigureAwait(false);
            if (!await LedgerFinancialProjection.RecordAppliedAsync(db, source, source.FinancialRevision, cancellation).ConfigureAwait(false)) return false;
            await LockAuthorityAsync(db, source.PortfolioId, source.FinancialRevision - 1, cancellation).ConfigureAwait(false);
            await EsDailyStandingGrantRetirement.ReleaseEnvelopeAsync(db, source.Grant, source.FinancialRevision, cancellation).ConfigureAwait(false);
            await db.ExecuteAsync(PortfolioDbSql.Financial_PortfolioDbFinancialSupport_Insert06,
                [source.PortfolioId, source.OperationId, RetireEsDailyStandingGrantCommand.Actor, source.InputHash, source.EventId, source.FinancialRevision], cancellation).ConfigureAwait(false);
            await db.ExecuteAsync(PortfolioDbSql.Financial_PortfolioDbFinancialSupport_Update01,
                [source.PortfolioId, source.FinancialRevision], cancellation).ConfigureAwait(false);
            return true;
        }, token);
    }

    /// <summary>Rebuilds the encumbrance and its parent usage from committed facts, without reauthorizing or dispatching.</summary>
    public Task ReplayAsync(EsDailyStandingGrantIssuedEvent source, CancellationToken token = default)
    {
        var grant = source.ToCommittedGrant();
        if (source.Id == Guid.Empty || grant.GrantId == Guid.Empty || grant.PortfolioId != source.PortfolioId || grant.GrantRevision <= 0)
            throw new InvalidDataException("Standing grant reconstruction requires complete committed facts.");
        return transactions.ExecuteOnceAsync(async (db, cancellation) =>
        {
            await db.ScalarAsync(PortfolioDbSql.Financial_LedgerConfigurationStore_Select01, [source.PortfolioId], cancellation).ConfigureAwait(false);
            if (!await LedgerFinancialProjection.RecordAppliedAsync(db, source, grant.GrantRevision, cancellation).ConfigureAwait(false)) return false;
            await LockAuthorityAsync(db, source.PortfolioId, grant.GrantRevision - 1, cancellation).ConfigureAwait(false);
            await db.ExecuteAsync(PortfolioDbSql.Financial_EsDailyStandingGrant_Insert,
                [grant.GrantId, source.PortfolioId, grant.BookId, grant.FundId, source.AggregateId,
                    CapacityAdmissionModel.Funding(grant.Envelope), grant.GrantRevision, Json(grant)], cancellation).ConfigureAwait(false);
            foreach (var exposure in grant.Envelope.Exposures)
                await CapacityReservationStore.ApplyUsageAsync(db, source.PortfolioId,
                    CapacityReservationStore.CalculateUsage(exposure, (0, 0, 0), (1, 0, 0)), grant.GrantRevision, cancellation).ConfigureAwait(false);
            await db.ExecuteAsync(PortfolioDbSql.Financial_PortfolioDbFinancialSupport_Insert06,
                [source.PortfolioId, source.OperationId, IssueEsDailyStandingGrantCommand.Actor, source.InputHash, source.EventId, grant.GrantRevision], cancellation).ConfigureAwait(false);
            await db.ExecuteAsync(PortfolioDbSql.Financial_PortfolioDbFinancialSupport_Update01,
                [source.PortfolioId, grant.GrantRevision], cancellation).ConfigureAwait(false);
            return true;
        }, token);
    }

    /// <summary>The independently prepared envelope must come from the owning published-policy preparation, not the ingress payload.</summary>
    public Task<EsDailyStandingGrantIssuedEvent> IssueAsync(IssueEsDailyStandingGrantCommand request,
        CapacityRequirements independentlyPrepared, CancellationToken token = default)
        => transactions.ExecuteOnceAsync(async (db, cancellation) =>
        {
            var replay = await ReadOperationAsync<EsDailyStandingGrantIssuedEvent>(db, request.PortfolioId,
                request.OperationId, request.InputSha256, cancellation).ConfigureAwait(false);
            if (replay is not null) return replay;
            var authority = await LockAuthorityAsync(db, request.PortfolioId, request.ExpectedFinancialRevision, cancellation).ConfigureAwait(false);
            replay = await ReadOperationAsync<EsDailyStandingGrantIssuedEvent>(db, request.PortfolioId,
                request.OperationId, request.InputSha256, cancellation).ConfigureAwait(false);
            if (replay is not null) return replay;
            FinancialRequestValidation.Demand(request, "EsDailyGrantIssue", db.BusinessTime.GetUtcNow().UtcDateTime);
            Require(request.CommandId != Guid.Empty && request.OperationId != Guid.Empty && request.PortfolioId > 0 &&
                request.EntityId.PortfolioId == request.PortfolioId && request.EntityId.OperationId == request.OperationId &&
                request.Subject.ActorType == TomasAI.IFM.Shared.EventModelActor.ActorType.Command &&
                request.Subject.Name == IssueEsDailyStandingGrantCommand.Actor && request.Subject.Verb == IssueEsDailyStandingGrantCommand.Verb &&
                request.Subject.EntityId == request.EntityId.Format() &&
                request.InputSha256 == FinancialCanonicalHash.Request(request) &&
                (request.Access.Roles.Contains("PortfolioAdministrator", StringComparer.Ordinal) || request.Access.PortfolioIds?.Contains(request.PortfolioId) == true),
                FinancialReasons.InvalidContract, "Standing grant command identity, scope or fingerprint is invalid.");
            var value = request.Body;
            var book = authority.Book;
            Require(authority.State == "Active" && book.MigrationQualified && book.Environment == "Emulator" &&
                value.BookId == book.BookId && (value.AccountAlias == book.ExecutionAccountReference || development?.Matches(book, request) == true),
                FinancialReasons.AuthorityDenied, "Standing grants require the exact qualified emulator financial book.");
            await ValidateFundSourcesAsync(db, book, value.FundId, true, cancellation).ConfigureAwait(false);
            var fund = book.Funds.Single(x => x.FundId == value.FundId);
            var deployment = fund.Deployments.SingleOrDefault(x => x.Reference == value.Authority);
            Require((value.Authority == fund.Reference || deployment is not null) && book.AuthorityEpoch > 0 &&
                value.Authority.AuthorityEpoch == book.AuthorityEpoch &&
                value.Authority.SourceWatermark == book.SourceWatermark && value.Authority.ValuationWatermark == book.ValuationWatermark,
                FinancialReasons.AuthorityDenied, "Standing grant does not match current Fund/deployment authority.");
            Require(value.GrantId != Guid.Empty && value.OwnerGeneration != Guid.Empty && value.PolicyHash.Length == 64 &&
                value.ExactContract.StartsWith("ES", StringComparison.Ordinal) && value.InitialAccountCash > 0 &&
                value.ValidUntilUtc.Kind == DateTimeKind.Utc && value.ValidUntilUtc > db.BusinessTime.GetUtcNow().UtcDateTime &&
                value.ValidUntilUtc <= value.Authority.ValidUntilUtc && value.MaximumConsumedIntents is > 0 and <= 100_000 &&
                value.Envelope.GrossContracts >= 1 && value.Envelope.GrossContracts <= (value.CapitalPolicy?.IsQualifiedPaperPolicy == true ? 15 : 1) && (value.CapitalPolicy is null || value.CapitalPolicy.IsQualifiedPaperPolicy) && value.Envelope.PositionSlots == 1,
                FinancialReasons.InvalidContract, "Standing grant envelope identity or lifetime is invalid.");
            var active = await db.QueryAsync(PortfolioDbSql.Financial_EsDailyStandingGrant_ReadActive, [request.PortfolioId],
                row => row.GetGuid(0), cancellation).ConfigureAwait(false);
            Require(active.Count == 0, FinancialReasons.InsufficientCapacity, "An outstanding grant must be fenced and reconciled before replacement.");
            var selectedDeployments = value.DeploymentAuthorities is null ? [] : ResolveDeployments(fund, value.Authority, value.DeploymentAuthorities);
            Require(selectedDeployments.All(item => item.Reference.ValidUntilUtc >= value.ValidUntilUtc),
                FinancialReasons.AuthorityDenied, "The shared grant cannot outlive a selected deployment authority.");
            var limits = selectedDeployments.Length != 0
                ? fund.Limits.Concat(selectedDeployments.SelectMany(item => item.Limits)).ToArray()
                : deployment is null ? fund.Limits : fund.Limits.Concat(deployment.Limits).ToArray();
            var usage = await db.QueryAsync(PortfolioDbSql.Financial_CapacityReservationStore_Select01,
                [request.PortfolioId, Json(value.Envelope.Exposures.Select(x => new { scope_kind = (int)x.ScopeKind, scope_key = x.ScopeKey,
                    measure = (int)x.Measure, unit = (int)x.Unit }).ToArray())],
                row => new CapacityUsed((CapacityScopeKind)row.GetInt32(0), row.GetString(1), (CapacityMeasure)row.GetInt32(2),
                    (CapacityUnit)row.GetInt32(3), row.GetDecimal(4), row.GetDecimal(5), row.GetDecimal(6)), cancellation).ConfigureAwait(false);
            var cash = await GeneralLedgerStore.AvailableCash(db, book.BookId, value.FundId, cancellation).ConfigureAwait(false);
            CapacityAdmissionModel.ValidateScopeVector(value.Envelope, CapacityScopeKind.Portfolio, FinancialScopeKeys.Portfolio(book.PortfolioId), false);
            CapacityAdmissionModel.ValidateScopeVector(value.Envelope, CapacityScopeKind.Fund, FinancialScopeKeys.Fund(value.FundId), true);
            if (deployment is not null)
            {
                CapacityAdmissionModel.ValidateScopeVector(value.Envelope, CapacityScopeKind.Deployment, FinancialScopeKeys.Deployment(value.Authority.DeploymentKey), true);
                Require(deployment.MaximumRiskPerTrade > 0 && value.Envelope.LossCharge <= deployment.MaximumRiskPerTrade,
                    FinancialReasons.InsufficientCapacity, "Standing grant exceeds published deployment risk per trade.");
            }
            CapacityAdmissionModel.ValidateEnvelope(value.Envelope, independentlyPrepared, cash, 0, 0, limits, usage);
            foreach (var selected in selectedDeployments) ValidateDeploymentEnvelope(value.Envelope, selected);
            var revision = checked(authority.Revision + 1);
            var grant = new EsDailyExecutionGrant { GrantId = value.GrantId, PortfolioId = request.PortfolioId, FundId = value.FundId,
                BookId = book.BookId, AccountAlias = value.AccountAlias, Lane = $"Emulator/{Uri.EscapeDataString(value.AccountAlias)}/ES/Daily",
                OwnerGeneration = value.OwnerGeneration, GrantRevision = revision, PolicyHash = value.PolicyHash,
                ValidUntilUtc = value.ValidUntilUtc, Envelope = value.Envelope, AvailableCash = cash, Limits = limits,
                MaximumConsumedIntents = value.MaximumConsumedIntents, AuthorityEpoch = book.AuthorityEpoch,
                InitialAccountCash = value.InitialAccountCash, ExactContract = value.ExactContract,
                DeploymentAuthorities = value.DeploymentAuthorities?.ToArray(), CapitalPolicy = value.CapitalPolicy };
            var completed = new EsDailyStandingGrantIssuedEvent { Id = Guid.NewGuid(), CommandId = request.CommandId,
                OperationId = request.OperationId, PortfolioId = request.PortfolioId, InputHash = request.InputSha256,
                CommittedAtUtc = db.BusinessTime.GetUtcNow().UtcDateTime, ReceivedOn = db.BusinessTime.GetUtcNow().UtcDateTime,
                Subject = request.Subject with { ActorType = TomasAI.IFM.Shared.EventModelActor.ActorType.Event,
                    Verb = nameof(EsDailyStandingGrantIssuedEvent) }, AggregateId = request.StreamId, Grant = grant };
            await db.ExecuteAsync(PortfolioDbSql.Financial_EsDailyStandingGrant_Insert,
                [grant.GrantId, request.PortfolioId, grant.BookId, grant.FundId, request.StreamId,
                    CapacityAdmissionModel.Funding(grant.Envelope), revision, Json(grant)], cancellation).ConfigureAwait(false);
            foreach (var exposure in grant.Envelope.Exposures)
                await CapacityReservationStore.ApplyUsageAsync(db, request.PortfolioId,
                    CapacityReservationStore.CalculateUsage(exposure, (0, 0, 0), (1, 0, 0)), revision, cancellation).ConfigureAwait(false);
            await SaveOutcomeAsync(db, request, completed, revision, false, cancellation).ConfigureAwait(false);
            await LedgerFinancialProjection.RecordAppliedAsync(db, completed, revision, cancellation).ConfigureAwait(false);
            await db.ExecuteAsync(PortfolioDbSql.Financial_EsDailyStandingGrant_UpdateEvidence,
                [request.PortfolioId, grant.GrantId, Json(completed.ToCommittedGrant())], cancellation).ConfigureAwait(false);
            return completed;
        }, token);

    static FinancialDeploymentAuthority[] ResolveDeployments(FinancialFundAuthority fund, FinancialAuthorityReference authority,
        FinancialAuthorityReference[] references)
    {
        Require(authority == fund.Reference && references.Length == 4 && references.All(x => x is not null) &&
            references.Select(x => x.DeploymentKey).Distinct().Count() == 4,
            FinancialReasons.AuthorityDenied, "A shared ES/Daily grant requires Fund authority and four distinct assigned deployments.");
        var kinds = Enum.GetValues<TomasAI.IFM.Domain.Reference.Shared.ParameterSets.EsDailyStrategyKind>();
        Require(kinds.All(kind => references.Count(value => TomasAI.IFM.Domain.Reference.Shared.ParameterSets.EsDailyPolicyIds
                .IsExecutionDeployment(kind, value.DeploymentKey)) == 1),
            FinancialReasons.AuthorityDenied, "The shared grant must name the exact four ES/Daily deployment families.");
        return references.Select(reference => fund.Deployments.SingleOrDefault(value => value.Reference == reference)
            ?? throw new FinancialOperationException(FinancialReasons.AuthorityDenied, "An ES/Daily deployment authority is not currently assigned.")).ToArray();
    }

    static void ValidateDeploymentEnvelope(CapacityRequirements envelope, FinancialDeploymentAuthority deployment)
    {
        var key = FinancialScopeKeys.Deployment(deployment.Reference.DeploymentKey);
        var values = envelope.Exposures.Where(value => value.ScopeKind == CapacityScopeKind.Deployment && value.ScopeKey == key).ToArray();
        decimal Amount(CapacityMeasure measure, CapacityUnit unit) => values.SingleOrDefault(value => value.Measure == measure && value.Unit == unit)?.Amount
            ?? throw new FinancialOperationException(FinancialReasons.InvalidContract, "A required deployment envelope measure is missing.");
        var funding = Amount(CapacityMeasure.SettlementCash, CapacityUnit.Usd);
        var slice = new CapacityRequirements { Currency = envelope.Currency, MarginFunding = funding,
            LossCharge = Amount(CapacityMeasure.LossCharge, CapacityUnit.Usd), MarginRequirement = Amount(CapacityMeasure.Margin, CapacityUnit.Usd),
            GrossNotional = Amount(CapacityMeasure.GrossNotional, CapacityUnit.Usd),
            GrossContracts = checked((int)Amount(CapacityMeasure.GrossContracts, CapacityUnit.Contracts)),
            PositionSlots = checked((int)Amount(CapacityMeasure.PositionSlots, CapacityUnit.Positions)), Exposures = values };
        CapacityAdmissionModel.ValidateScopeVector(slice, CapacityScopeKind.Deployment, key, true);
        Require(deployment.MaximumRiskPerTrade > 0 && slice.LossCharge <= deployment.MaximumRiskPerTrade &&
            slice.GrossContracts >= 1 && slice.GrossContracts <= envelope.GrossContracts && slice.PositionSlots == 1 && funding >= 0 && slice.LossCharge >= 0 && slice.MarginRequirement >= 0 &&
            slice.GrossNotional >= 0 && funding <= CapacityAdmissionModel.Funding(envelope) &&
            slice.LossCharge <= envelope.LossCharge && slice.MarginRequirement <= envelope.MarginRequirement && slice.GrossNotional <= envelope.GrossNotional,
            FinancialReasons.InsufficientCapacity, "A deployment envelope exceeds its own per-trade policy or the shared parent.");
    }
}
