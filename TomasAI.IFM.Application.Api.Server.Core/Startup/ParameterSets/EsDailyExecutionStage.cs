using System.Text.Json;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Development;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.ParameterSets.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

public sealed record EsDailyRiskPin(EsDailyStrategyKind Strategy, Guid DeploymentId, int Version,
    Guid PolicyId, int PolicyVersion, string PolicyHash);

public sealed record EsDailyExecutionPlan(string Account, int Portfolio, int Fund, Guid SetId, int Version,
    string Hash, long PublishedEventId, DateOnly FirstSession, string Contract, EsDailyRiskPin[] Policies,
    Guid GrantId, Guid OwnerGeneration, int Book, string FinancialReference)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public EsDailyCapitalPolicy? CapitalPolicy { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? MaximumContracts {get;init;}
    public bool Automatic { get; init; }
    public long ExpectedAssignmentRevision { get; init; }
    public bool CanActivate(EsDailySessionEntityId id, DateTime now, DateTime open, DateTime flatten,
        bool currentInput, bool pinned) =>
        currentInput && !pinned && CanBindSession(id,now,open,flatten);

    /// <summary>Financial session identity and lifetime only; no strategy acceptance is inferred.</summary>
    public bool CanBindSession(EsDailySessionEntityId id,DateTime now,DateTime open,DateTime flatten) =>
        Automatic && ExpectedAssignmentRevision > 0 && id.ScopeId == SetId &&
        id.Contract == Contract && id.Date >= FirstSession && Contract.Length == 10 &&
        DateOnly.TryParseExact(Contract[2..],"yyyyMMdd",out var expiry) && id.Date <= expiry &&
        now.Kind == DateTimeKind.Utc && open.Kind == DateTimeKind.Utc && flatten.Kind == DateTimeKind.Utc &&
        DateOnly.FromDateTime(open) == id.Date && now >= open.AddHours(-15.5) && now < flatten && flatten > open;

    public static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "TomasAI","IFM","Development","execution-stage.json");

    public EsDailyDevelopmentAccountBinding BindAccount(DevelopmentTradingPortfolioOptions options,
        FinancialBookConfiguration book, ITradeBroker broker, EsDailySingleActorExecutionProfile draft)
    {
        if (!options.Enabled || options.ExecutionAccountReference != FinancialReference || book.BookId != Book ||
            book.PortfolioId != Portfolio || book.ExecutionAccountReference != FinancialReference ||
            book.Environment != "Emulator" || book.Currency != "USD" || broker.Environment != BrokerEnvironment.Emulator ||
            broker.AccountAlias != Account || draft.GrantId != GrantId || draft.OwnerGeneration != OwnerGeneration ||
            draft.ExactContract != Contract || draft.PublishedPolicySourceEventId != PublishedEventId)
            throw new InvalidOperationException("DevelopmentAccountMismatch");
        return new(Portfolio, Book, Fund, FinancialReference, Account, GrantId, OwnerGeneration, draft.PolicyManifestHash, Contract);
    }

    // Build a detached draft only. A profile is not evidence of a committed grant.
    public EsDailySingleActorExecutionProfile Draft(EsDailyPortfolioParameterSet root, ParameterVersionRef reference)
    {
        if (SetId != reference.SetId || Version != reference.Version || Hash != reference.PayloadSha256 ||
            root.ParameterSetId != SetId || root.Version != Version || root.AccountAlias != Account ||
            root.PortfolioId != Portfolio || root.FundId != Fund || !EsDailyExecutionProfileModel.SupportedContractCap(root) || root.ContractCapitalPolicyVersion!=CapitalPolicy?.Version || root.MaximumContracts!=(MaximumContracts??1) ||
            root.Environment != TomasAI.IFM.Domain.Trade.Shared.BrokerEnvironment.Emulator || root.SingleActorExecution is { Enabled: true } ||
            Policies is not { Length: 4 } || Policies.Select(x => x.Strategy).Distinct().Count() != 4 ||
            Policies.Select(x => x.DeploymentId).Distinct().Count() != 4 || FirstSession == default)
            throw new InvalidOperationException("StageBindingMismatch");
        var draft = new EsDailySingleActorExecutionProfile
        {
            Enabled = true, GrantId = GrantId, OwnerGeneration = OwnerGeneration, MinimumGrantRevision = 1,
            ExactContract = Contract, PolicyManifestHash = EsDailyExecutionProfileModel.ManifestHash(root),
            PublishedPolicySourceEventId = PublishedEventId
        };
        if (EsDailyExecutionProfileModel.Validate(root with { SingleActorExecution = draft }).Length != 0 ||
            FirstSession > DateOnly.ParseExact(Contract[2..], "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture))
            throw new InvalidOperationException("InvalidExecutionDraft");
        return draft;
    }
}

/// <summary>Read-only development preflight. No permission preparation, session activation or broker fencing.</summary>
public sealed class EsDailyExecutionStage(EsDailySessionCoordinator coordinator, EsDailyNativeIntake intake,
    EsDailySourceReadStore sessions, IDbContextFactory databases, FinancialAuthorityPreparationStore financial,
    DevelopmentTradingPortfolioOptions options, ITradeBroker broker, TimeProvider clock, ILogger<EsDailyExecutionStage> logger, EsDailyPaperOwner? paper = null) : BackgroundService
{
    // Warm the same preflight after native startup. Revalidate the exact inputs on every operator inspection.
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        string? last = null;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            if (intake.CurrentSessionDate is not { } date || date == last || intake.Failure is not null) continue;
            var result = await ReadAsync(stoppingToken).ConfigureAwait(false);
            if (result is IStatusCodeHttpResult { StatusCode: 200 or 404 }) last = date;
        }
    }

    public async Task<IResult> ReadAsync(CancellationToken token)
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TomasAI", "IFM", "Development", "execution-stage.json");
        if (!File.Exists(path)) return Results.NotFound();
        var check = "Plan";
        try
        {
            var plan = JsonSerializer.Deserialize<EsDailyExecutionPlan>(await File.ReadAllTextAsync(path, token))
                ?? throw new InvalidDataException();
            if (broker.Environment != BrokerEnvironment.Emulator || broker.AccountAlias != plan.Account)
                throw new InvalidOperationException();
            if (paper?.SessionDate is { } running)
                return Results.Ok(new { Mode = paper.Ready ? "Running" : "Suspended",AcceptingSubmissions = paper.Ready,
                    CurrentSession = running,plan.Contract,plan.GrantId,paper.Failure });
            check = "Publication";
            var bundle = await coordinator.ReadAssignedBundleAsync(
                EsDailyParameterScopeModel.Create(plan.Account, plan.Fund, plan.Portfolio), token);
            if (bundle.Assignment is not { Enabled: true } assignment || bundle.Root is not { } root ||
                root.Reference != assignment.Reference || root.Parameters is not EsDailyPortfolioParameterValue value)
                throw new InvalidOperationException();
            var original = (await databases.ActorEventSourceDb.ReadEventLogOwnershipPairAsync(
                plan.PublishedEventId, plan.PublishedEventId, token)).Single();
            if (original.OwnerStream != $"Command.ParameterSetCommand.{plan.SetId:N}" ||
                original.Event.ToDomainEvent() is not ParameterSetVersionPublishedEvent published ||
                published.Version?.Reference != root.Reference) throw new InvalidOperationException();
            var now = clock.GetUtcNow().UtcDateTime;
            var children = EsDailyPublishedBundle.Validate(root, bundle.Children, plan.FirstSession, now);
            var draft = plan.Draft(value.Value, root.Reference);
            check = "Session";
            var guard = ((EsDailyMorningGuardParameterValue)children[^1].Parameters!).Value;
            if (!DateOnly.TryParseExact(intake.CurrentSessionDate, "yyyy-MM-dd", out var date))
                throw new InvalidOperationException();
            var id = new EsDailySessionEntityId(plan.SetId, date, plan.Contract, guard.SourceLineage);
            var current = await sessions.SessionAsync(id, token);
            if (current?.Activation is not { } activation || activation.AssignmentId != assignment.AssignmentId ||
                activation.AssignmentRevision != assignment.Revision || activation.Portfolio.SetId != plan.SetId ||
                activation.Portfolio.Version != plan.Version || activation.Portfolio.PayloadSha256 != plan.Hash ||
                activation.AccountAlias != plan.Account || activation.FundId != plan.Fund || activation.PortfolioId != plan.Portfolio)
                throw new InvalidOperationException();
            var nextPinned = date >= plan.FirstSession || await sessions.SessionAsync(
                new EsDailySessionEntityId(plan.SetId, plan.FirstSession, plan.Contract, guard.SourceLineage), token) is not null;
            check = "FinancialBook";
            var snapshot = await financial.ReadAsync(plan.Portfolio, token);
            var bindingProof = plan.BindAccount(options, snapshot.Book, broker, draft);
            var fund = snapshot.Book.Funds.Single(x => x.FundId == plan.Fund);
            var prepared = await PreparePoliciesAsync(plan,children,snapshot,databases,now,value => check = value,token);
            // Detached construction checks all four inputs. No grant is implied or installed by a probe.
            check = "PortfolioRisk";
            _ = new EsDailyPortfolioRiskEvaluator(plan.GrantId, plan.OwnerGeneration, draft.PolicyManifestHash, prepared);
            check = "Broker";
            var owner = await broker.ReadSubmissionOwnershipAsync(token);
            var account = await broker.GetAccountSnapshotAsync(token);
            if (owner.AccountAlias != plan.Account || account.AccountAlias != plan.Account || account.Currency != "USD")
                throw new InvalidOperationException();
            var reasons = new List<string>();
            if (date < plan.FirstSession) reasons.Add("BeforeFirstSession");
            if (nextPinned) reasons.Add("ExistingSessionPinned");
            if (current.SourceInputsIncomplete || intake.Failure != null || intake.RecoveryFailure != null) reasons.Add("IntakeUnavailable");
            if (snapshot.State != "Active" || !snapshot.Book.MigrationQualified || !fund.CanSpend ||
                prepared.Any(x => x.SizingAuthority.ValidUntilUtc <= now || x.SizingAuthority.AvailableCash <= 0 ||
                    x.Authority.AuthorityEpoch != snapshot.Epoch)) reasons.Add("FreshFinancialAuthorityRequired");
            if (owner.ExclusiveOwnerActive) reasons.Add("BrokerAlreadyOwned");
            if (!broker.SupportsAcknowledgedSubmissionRecovery || !account.Complete || !account.NewRiskAllowed ||
                account.Generation != owner.BrokerGeneration || account.SourceSequence != owner.CommitRevision ||
                account.Positions.Length != 0) reasons.Add("BrokerNotReady");
            check = "SessionAuthorityPreview";
            if (paper == null) throw new InvalidOperationException("ES_DAILY.PAPER_OWNER_MISSING");
            var envelope = await paper.PreviewAsync(plan,root.Reference,children,prepared.ToArray(),token);
            if (!plan.Automatic) reasons.Add("AutomaticActivationDisabled");
            else if (plan.ExpectedAssignmentRevision != assignment.Revision) throw new InvalidOperationException("ES_DAILY.ASSIGNMENT_MISMATCH");
            return Results.Ok(new { Mode = "Staged", plan.Automatic, envelope.GrossNotional,envelope.LossCharge,envelope.MarginFunding, AcceptingSubmissions = false, CurrentSession = date,
                plan.FirstSession, plan.Contract, plan.Portfolio, plan.Fund, plan.PublishedEventId, assignment.Revision,
                bindingProof.BookId, bindingProof.FinancialReference, bindingProof.BrokerAlias,
                DraftProfile = draft, VerifiedPolicies = prepared.Count, owner.ExclusiveOwnerActive,
                OpenPositions = account.Positions.Length, fund.Reference.ValidUntilUtc, Reasons = reasons, ObservedUtc = now });
        }
        catch (Exception error) when (!token.IsCancellationRequested)
        {
            logger.LogWarning(error,"ES Daily staging check {Check} failed ({Type})", check, error.GetType().Name);
            return Results.Json(new { Mode = "Blocked", AcceptingSubmissions = false, Check = check }, statusCode: 503);
        }
    }

    /// <summary>Restores only this active grant's own encumbrance for sizing inside its already reserved envelope.</summary>
    public static FinancialAuthorityPreparationSnapshot WithinStandingGrant(FinancialAuthorityPreparationSnapshot snapshot,
        EsDailyExecutionGrant grant)
    {
        if (grant.PortfolioId != snapshot.Book.PortfolioId || grant.BookId != snapshot.Book.BookId ||
            grant.AuthorityEpoch != snapshot.Epoch || grant.GrantRevision > snapshot.Revision ||
            !snapshot.AvailableCash.TryGetValue(grant.FundId,out var available) || grant.AvailableCash <= 0)
            throw new InvalidOperationException("ES_DAILY.GRANT_FINANCIAL_SCOPE_MISMATCH");
        var ownedFunding=Domain.Portfolio.CapacityReservation.Model.CapacityAdmissionModel.Funding(grant.Envelope);
        if (ownedFunding < 0) throw new InvalidOperationException("ES_DAILY.GRANT_FINANCIAL_SCOPE_MISMATCH");
        var cash=snapshot.AvailableCash.ToDictionary(x => x.Key,x => x.Value);
        cash[grant.FundId]=Math.Min(grant.AvailableCash,available+ownedFunding);
        return snapshot with { AvailableCash=cash };
    }

    public static async Task<List<EsDailyPublishedPortfolioRiskPolicy>> PreparePoliciesAsync(EsDailyExecutionPlan plan,
        IEnumerable<ParameterSetVersion> children, FinancialAuthorityPreparationSnapshot snapshot, IDbContextFactory databases,
        DateTime now, Action<string> progress, CancellationToken token)
    {
        var prepared = new List<EsDailyPublishedPortfolioRiskPolicy>();
        var fund = snapshot.Book.Funds.Single(x => x.FundId == plan.Fund);
        var db = databases.ConfigurationDb;
        foreach (var pin in plan.Policies)
        {
            progress($"Deployment/{pin.Strategy}");
            var strategy = children.Select(x => x.Parameters).OfType<EsDailyStrategyParameterValue>()
                .Single(x => x.Value.Kind == pin.Strategy).Value;
            var key = strategy.Workflow!.Deployment;
            if (!EsDailyPolicyIds.IsExecutionDeployment(strategy.Kind, key) || key.Id != pin.DeploymentId ||
                key.Version != pin.Version || !fund.Deployments.Any(x => x.Reference.DeploymentKey == key))
                throw new InvalidOperationException();
            var catalog = await db.GetStrategyCatalogAsync(key, token);
            if (catalog?.Status != CatalogLifecycleStatus.Published || catalog.Definition.Key != key ||
                !(catalog.EffectiveFromUtc <= now) || catalog.RetiredAtUtc <= now) throw new InvalidOperationException();
            progress($"Policy/{pin.Strategy}");
            var binding = catalog.Definition.PipelineParameters.Single(x => x.Kind == CatalogPipelineParameterKind.RiskManagement);
            if (binding.Id != pin.PolicyId || binding.Version != pin.PolicyVersion || binding.Hash != pin.PolicyHash)
                throw new InvalidOperationException();
            var row = await db.GetSelectionPipelinePolicyAsync(binding.Kind, binding.Id, binding.Version, token);
            if (row?.Status != CatalogLifecycleStatus.Published || !(row.EffectiveFromUtc <= now) ||
                row.Id != pin.PolicyId || row.Version != pin.PolicyVersion || row.Kind != binding.Kind ||
                row.RetiredAtUtc <= now || row.PayloadSha256 != pin.PolicyHash ||
                RiskParameterSet.Read(row.PayloadJson) is not { SchemaVersion: 2, MaximumUnits: 1 } policy ||
                policy.ParameterSetId != pin.PolicyId || policy.Version != pin.PolicyVersion ||
                policy.Root != "ES" || policy.Environment != "Emulator" || policy.Currency != "USD" ||
                policy.Hash() != pin.PolicyHash) throw new InvalidOperationException();
            progress($"FundLimits/{pin.Strategy}");
            var deployment = fund.Deployments.Single(x => x.Reference.DeploymentKey == key);
            var loss = fund.Limits.Single(x => x.ScopeKind == CapacityScopeKind.Fund &&
                x.ScopeKey == FinancialScopeKeys.Fund(plan.Fund) && x.Measure == CapacityMeasure.LossCharge &&
                x.Enabled && x.Unit == CapacityUnit.Usd);
            var cash = snapshot.AvailableCash[plan.Fund];
            var expiry = new[] { fund.Reference.ValidUntilUtc, deployment.Reference.ValidUntilUtc }.Min();
            var product=catalog.Definition.Products.Single(x => x.Symbol=="ES" && x.Currency=="USD" && x.Exchange is "CME" or "XCME");
            var sizing = new RiskSizingAuthority(plan.Portfolio, plan.Fund, key,
                FinancialScopeKeys.Underlying(product.Symbol, product.Exchange, product.Currency), cash, Math.Max(0m, cash),
                Math.Min(loss.Maximum, deployment.MaximumRiskPerTrade), [.. fund.Limits, .. deployment.Limits],
                [], now, expiry, "Emulator");
            prepared.Add(new(Enum.Parse<EsDailyExecutionPolicy>(pin.Strategy.ToString()), plan.PublishedEventId,
                row.PayloadJson, row.PayloadSha256, sizing, deployment.Reference));
        }
        return prepared;
    }
}
