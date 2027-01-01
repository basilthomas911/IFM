using TomasAI.IFM.Application.Strategy.StrategyCatalog;
using System.Text.Json;
using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Domain.Strategy.Contracts.Shared.Configuration;
using TomasAI.IFM.Domain.Strategy.Contracts.Shared.Canonical;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Portfolio.Identity;
using TomasAI.IFM.Domain.Portfolio.Shared.Commands;
using TomasAI.IFM.Domain.Portfolio.Shared.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.Shared.Identities;
using TomasAI.IFM.Domain.Portfolio.Shared.ServiceApi;
using TomasAI.IFM.Domain.Portfolio.Shared.ViewModels;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Reference.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.TradeSelection;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.MarketCondition.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.OrderComposition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Development;
/// <summary>
/// Creates one explicit paper-trading authority through the same commands and immutable configuration
/// lifecycle used by the trading runtime. Existing records are verified and never silently replaced.
/// </summary>
public sealed class DevelopmentTradingPortfolioProvisioner(DevelopmentTradingPortfolioOptions options, FinancialDevelopmentPolicy development, IConfigurationDbContext configuration, IMarketDataApi marketData, IPortfolioBusinessIdAllocator identities, IPortfolioCommandApi portfolios, IPortfolioFundCommandApi funds, IPortfolioFinancialPolicyCommandApi policies, IPortfolioQueryApi queries, IPortfolioFinancialApi financial, DevelopmentTradingPortfolioIdentityRecovery identityRecovery, IntrinsicTimeStrategyWorkflowOptions workflow, ILogger<DevelopmentTradingPortfolioProvisioner> logger, StrategyCatalogQualification? catalogQualification = null, IEsDailyDevelopmentPermissions? esDailyPermissions = null, TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy? workload = null, TimeProvider? timeProvider = null)
{
    static readonly string[] DeploymentFamilies = ["Future", "Vertical", "IronCondor"];
    static readonly string[] FutureVariants = ["LongFuture", "ShortFuture"];
    static readonly string[] VerticalVariants = ["BullCallDebit", "BearCallCredit", "BullPutCredit", "BearPutDebit"];
    DateTime BusinessUtc => (timeProvider ?? TimeProvider.System).GetUtcNow().UtcDateTime;
    bool IncludesOptions => (workload ?? TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy.Full).IncludesOptions;
    TimeFrameType[] ProvisioningHorizons => IncludesOptions ? DevelopmentTradingPortfolioOptions.Horizons : [TimeFrameType.Daily];
    bool strategyPermissionsChanged;
    const string Principal = "IFM Development startup";
    static readonly DateTime ManifestEpoch = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    public async Task<DevelopmentTradingPortfolioReport> EnsureAsync(CancellationToken token = default)
    {
        strategyPermissionsChanged = false;
        options.Validate();
        if (!development.IsDevelopmentEnvironment)
            throw new InvalidOperationException("Development paper Portfolio provisioning requires the Development host environment.");
        if (!options.Enabled)
            throw new InvalidOperationException("Development paper Portfolio provisioning is disabled.");
        var now = PostgreSqlUtc(BusinessUtc);
        var products = await ProductsAsync(token).ConfigureAwait(false);
        var catalog = BuildCatalogForWorkload(products.Future, products.Option, IncludesOptions);
        var selection = TradeSelectionDefaultProfiles.EngineeringDefaults().Where(item => ProvisioningHorizons.Contains(item.TargetHorizon)).ToArray();
        var construction = DevelopmentTradingPortfolioDefaults.ConstructionPolicies().Where(item => ProvisioningHorizons.Any(horizon => item.ParameterSetId == DevelopmentTradingPortfolioDefaults.ConstructionId(horizon))).ToArray();
        var risks = ProvisioningHorizons.Select(RiskParameterSet.Default).ToArray();
        foreach (var item in selection)
            await EnsureSelectionPolicyAsync(item, now, token).ConfigureAwait(false);
        foreach (var item in construction)
            await EnsurePipelinePolicyAsync(CatalogPipelineParameterKind.OrderComposition, item.ParameterSetId, item.Version, item.Hash(), () => configuration.InsertSelectionConstructionDraftAsync(item, "Development paper-trading construction constraints", Principal, token), StrategyParameterSetKind.OrderComposition, now, token).ConfigureAwait(false);
        foreach (var item in risks)
        {
            item.Validate();
            await EnsurePipelinePolicyAsync(CatalogPipelineParameterKind.RiskManagement, item.ParameterSetId, item.Version, item.Hash(), () => configuration.InsertRiskManagementDraftAsync(item, "Development paper-trading Risk Manager policy", Principal, token), StrategyParameterSetKind.RiskManagement, now, token).ConfigureAwait(false);
        }
        foreach (var definition in catalog.Definitions)
            await EnsureCatalogAsync(definition, now, token).ConfigureAwait(false);
        var financialOwner = await identityRecovery.ResolveAsync("Emulator", options.ExecutionAccountReference, token).ConfigureAwait(false);
        var existing = financialOwner ?? await FindPortfolioAsync(token).ConfigureAwait(false);
        var created = existing is null;
        var portfolioId = existing?.PortfolioId ?? (await identities.AllocatePortfolioIdAsync(token).ConfigureAwait(false)).Id;
        var portfolio = existing ?? await CreatePortfolioAsync(portfolioId, token).ConfigureAwait(false);
        VerifyPortfolioIdentity(portfolio);
        var policy = await EnsureFinancialPolicyAsync(portfolio, catalog.Deployments, token).ConfigureAwait(false);
        portfolio = await RequiredEventually(() => queries.GetPortfolioAsync(portfolioId, cancellationToken: token), "Read development Portfolio", token).ConfigureAwait(false);
        workflow.RequiresAssignment = true;
        var fundMap = new Dictionary<TimeFrameType, int>();
        var routes = new List<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Identity.IntrinsicTimeFundAssignment>();
        foreach (var horizon in ProvisioningHorizons)
        {
            var family = horizon switch
            {
                TimeFrameType.Daily => "Future",
                TimeFrameType.Weekly => "Vertical",
                _ => "IronCondor"
            };
            var deployment = catalog.For(horizon).Single(key => DevelopmentDeploymentCode(key) == $"Development{horizon}{family}");
            var fund = await EnsureFundAsync(portfolio, policy, horizon, [deployment], selection.Single(x => x.TargetHorizon == horizon), construction.Single(x => x.ParameterSetId == DevelopmentTradingPortfolioDefaults.ConstructionId(horizon)), token).ConfigureAwait(false);
            fundMap.Add(horizon, fund.FundId);
            routes.Add(new(portfolioId, fund.FundId, fund.Name, family, options.InstrumentRoot, horizon,
                deployment, fund.FundMandateVersion, fund.EffectiveFromUtc, fund.EffectiveUntilUtc));
            portfolio = await RequiredEventually(() => queries.GetPortfolioAsync(portfolioId, cancellationToken: token), "Refresh development Portfolio", token).ConfigureAwait(false);
        }

        if (portfolio.OperatingState == PortfolioOperatingState.Draft)
        {
            var revision = await PortfolioRevisionAsync(portfolioId, token).ConfigureAwait(false);
            await RequireSuccess(portfolios.ChangePortfolioStateAsync(new(portfolioId), revision, PortfolioOperatingState.Active, "Development paper-trading authority is complete", token), "Activate development Portfolio").ConfigureAwait(false);
        }
        else if (portfolio.OperatingState != PortfolioOperatingState.Active)
            throw new InvalidOperationException($"Development Portfolio is {portfolio.OperatingState}; automatic provisioning will not override operator state.");
        foreach (var pair in fundMap)
        {
            var fund = await RequiredEventually(() => queries.GetFundAsync(portfolioId, pair.Value, cancellationToken: token), "Read development Fund", token).ConfigureAwait(false);
            if (fund.OperatingState == FundOperatingState.Draft)
            {
                var revision = await FundRevisionAsync(portfolioId, fund.FundId, token).ConfigureAwait(false);
                await RequireSuccess(funds.ChangeFundStateAsync(new(portfolioId, fund.FundId), revision, FundOperatingState.Active, "Development paper-trading authority is complete", token), $"Activate {pair.Key} Fund").ConfigureAwait(false);
            }
            else if (fund.OperatingState != FundOperatingState.Active)
                throw new InvalidOperationException($"Development {pair.Key} Fund is {fund.OperatingState}; automatic provisioning will not override operator state.");
        }

        await EnsureFinancialBookAsync(portfolioId, fundMap.Values.ToArray(), token).ConfigureAwait(false);
        var activationReferences = new List<WorkflowActivationReference>();
        foreach (var activationHorizon in fundMap.Keys)
        {
            var selectionPolicy = selection.Single(x => x.TargetHorizon == activationHorizon);
            var activation = new TradeSelectionActivation
            {
                SchemaVersion = 2,
                ParameterSetId = DevelopmentTradingPortfolioDefaults.ActivationId(now.Year, activationHorizon),
                Version = activationHorizon == TimeFrameType.Daily ? 3 : 4,
                PortfolioId = 0,
                FundId = null,
                InstrumentRoot = options.InstrumentRoot,
                TargetHorizon = activationHorizon,
                SelectionPolicyReference = new()
                {
                    Kind = CatalogPipelineParameterKind.TradeSelection,
                    Id = selectionPolicy.ParameterSetId,
                    Version = selectionPolicy.Version,
                    PayloadSha256 = TradeSelectionPolicy.Hash(selectionPolicy)
                },
                DeploymentKeys = catalog.For(activationHorizon)
            };
            await EnsurePipelinePolicyAsync(CatalogPipelineParameterKind.IntrinsicTimeStrategyWorkflow, activation.ParameterSetId, activation.Version, activation.Hash(), () => configuration.InsertTradeSelectionActivationDraftAsync(activation, "Development paper-trading workflow activation", Principal, token), StrategyParameterSetKind.IntrinsicTimeStrategyWorkflow, now, token).ConfigureAwait(false);
            _ = await configuration.GetEffectiveTradeSelectionActivationAsync(activation.ParameterSetId, activation.Version, activation.Hash(), now, token).ConfigureAwait(false);
            activationReferences.Add(new(activationHorizon, activation.ParameterSetId, activation.Version, activation.Hash()));
        }

        workflow.PortfolioId = portfolioId;
        workflow.Activations = [..activationReferences];
        workflow.ConfigureAssignments(routes);
        if (logger.IsEnabled(global::Microsoft.Extensions.Logging.LogLevel.Information))
            global::TomasAI.IFM.Domain.Trade.TradeBoundaryDiagnosticLog.Write45(logger, nameof(DevelopmentTradingPortfolioProvisioner), nameof(EnsureAsync), portfolioId, fundMap.Count, catalog.Deployments.Length, options.DevelopmentCapital, options.Currency);
        return new(portfolioId, policy.PolicyId, fundMap, options.DevelopmentCapital, catalog.Deployments.Length, created, true);
    }

    public async Task RefreshAssignmentsAsync(DateTime now, CancellationToken token)
    {
        var configured = workflow.Assignments.ToArray();
        if (configured.Length == 0)
            return;
        var portfolio = await queries.GetPortfolioAsync(configured[0].PortfolioId, cancellationToken: token).ConfigureAwait(false);
        if (!portfolio.Success)
            throw new InvalidOperationException($"Development Portfolio cache read failed: {portfolio.ErrorMessage}");
        if (portfolio.Value is not { OperatingState: PortfolioOperatingState.Active } owner
            || owner.EffectiveFromUtc > now || owner.EffectiveUntilUtc <= now)
        {
            workflow.SetAssignments([]);
            return;
        }

        var qualified = await Task.WhenAll(configured.Select(QualifyAsync)).ConfigureAwait(false);
        workflow.SetAssignments(qualified.OfType<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Identity.IntrinsicTimeFundAssignment>());

        async Task<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Identity.IntrinsicTimeFundAssignment?> QualifyAsync(
            TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Identity.IntrinsicTimeFundAssignment route)
        {
            var fundResult = await queries.GetFundAsync(route.PortfolioId, route.FundId, cancellationToken: token).ConfigureAwait(false);
            if (!fundResult.Success)
                throw new InvalidOperationException($"Development Fund cache read failed: {fundResult.ErrorMessage}");
            if (fundResult.Value is not { OperatingState: FundOperatingState.Active } fund
                || fund.EffectiveFromUtc > now || fund.EffectiveUntilUtc <= now
                || fund.DecisionHorizon != route.Timeframe.ToString()
                || !fund.UnderlyingUniverse.Contains(route.InstrumentRoot, StringComparer.Ordinal)
                || !fund.PermittedTradeStrategyFamilies.Any(family => family.CatalogDeployment == route.Deployment))
                return null;

            var result = await queries.GetAssignmentsAsync(route.PortfolioId, route.FundId, fund.FundMandateVersion, token).ConfigureAwait(false);
            if (!result.Success || result.Value is null)
                throw new InvalidOperationException($"Development assignment cache read failed: {result.ErrorMessage}");
            var assigned = result.Value.FirstOrDefault(value => value.IsEffectiveAt(now)
                // The assignment remains tied to its fund mandate when another fund advances the parent Portfolio version.
                && value.PortfolioId == fund.PortfolioId && value.FundId == fund.FundId
                && value.FundMandateVersion == fund.FundMandateVersion && value.DecisionHorizon == fund.DecisionHorizon
                && value.UnderlyingUniverse.Contains(route.InstrumentRoot, StringComparer.Ordinal)
                && value.TradeStrategyFamily?.CatalogDeployment == route.Deployment);
            if (assigned is null)
                return null;
            var effectiveUntil = new[] { fund.EffectiveUntilUtc, owner.EffectiveUntilUtc, assigned.EffectiveUntilUtc }.OfType<DateTime>().Select(static value => (DateTime?)value).Min();
            return route with { FundName = fund.Name, MandateVersion = fund.FundMandateVersion, EffectiveUntilUtc = effectiveUntil };
        }
    }

    async Task<(CatalogProduct Future, CatalogProduct? Option)> ProductsAsync(CancellationToken token)
    {
        var futures = await marketData.GetTradeStrategySymbolsAsync(TradeStrategyFamilyType.Futures, token).ConfigureAwait(false);

        if (!futures.Success || futures.Value is null)
            throw new InvalidOperationException("Futures product catalog: " + futures.ErrorMessage);
        var future = futures.Value.Where(x => string.Equals(x.Symbol, options.InstrumentRoot, StringComparison.Ordinal) && string.Equals(x.Currency, options.Currency, StringComparison.Ordinal)).ToArray();
        if (future.Length != 1)throw new InvalidOperationException("Development provisioning requires one exact ES/USD Futures product. Refresh instrument definitions first.");
        if (!IncludesOptions)return (new(future[0].Id, future[0].Symbol, future[0].Exchange, future[0].Currency), null);
        var optionsResult = await marketData.GetTradeStrategySymbolsAsync(TradeStrategyFamilyType.FuturesOption, token).ConfigureAwait(false);
        if (!optionsResult.Success || optionsResult.Value is null)throw new InvalidOperationException("Futures-option product catalog: " + optionsResult.ErrorMessage);
        var option = optionsResult.Value.Where(x => string.Equals(x.Symbol, options.InstrumentRoot, StringComparison.Ordinal) && string.Equals(x.Currency, options.Currency, StringComparison.Ordinal)).ToArray();
        if (future.Length != 1 || option.Length != 1)
            throw new InvalidOperationException("Development provisioning requires one exact ES/USD Futures product and one exact ES/USD FuturesOption product. Refresh instrument definitions first.");
        return (new(future[0].Id, future[0].Symbol, future[0].Exchange, future[0].Currency), new(option[0].Id, option[0].Symbol, option[0].Exchange, option[0].Currency));
    }

    async Task<PortfolioReadModel?> FindPortfolioAsync(CancellationToken token)
    {
        var matches = new List<PortfolioReadModel>();
        foreach (var state in Enum.GetValues<PortfolioOperatingState>().Where(x => x != PortfolioOperatingState.Unknown))
        {
            string? page = null;
            do
            {
                var result = await queries.GetPortfoliosAsync(state, 200, page, token).ConfigureAwait(false);
                if (!result.Success || result.Value is null)
                    throw new InvalidOperationException("Development Portfolio discovery failed: " + result.ErrorMessage);
                matches.AddRange(result.Value.Items.Where(x => string.Equals(x.Name, options.PortfolioName, StringComparison.Ordinal)));
                page = result.Value.NextPageToken;
            }
            while (page is not null);
        }

        var matchingPortfolios = matches.GroupBy(x => x.PortfolioId).ToArray();
        return matchingPortfolios.Length switch
        {
            0 => null,
            1 => matchingPortfolios[0].OrderByDescending(x => x.OperatingState == PortfolioOperatingState.Active).ThenByDescending(x => x.PortfolioVersion).First(),
            _ => throw new InvalidOperationException("Multiple Portfolios use the reserved Development Portfolio name.")};
    }

    async Task<PortfolioReadModel> CreatePortfolioAsync(int id, CancellationToken token)
    {
        var value = new PortfolioReadModel
        {
            PortfolioId = id,
            PortfolioVersion = 1,
            SchemaVersion = 3,
            Name = options.PortfolioName,
            BaseCurrency = options.Currency,
            OperatingState = PortfolioOperatingState.Draft,
            EffectiveFromUtc = ManifestEpoch,
            BrokerAccountRefs = [options.ExecutionAccountReference],
            CreatedOnUtc = ManifestEpoch,
            CreatedBy = Principal
        };
        await RequireSuccess(portfolios.CreatePortfolioAsync(value, StableId("portfolio"), token), "Create development Portfolio").ConfigureAwait(false);
        return await RequiredEventually(() => queries.GetPortfolioAsync(id, cancellationToken: token), "Read created development Portfolio", token).ConfigureAwait(false);
    }

    void VerifyPortfolioIdentity(PortfolioReadModel portfolio)
    {
        if (!string.Equals(portfolio.Name, options.PortfolioName, StringComparison.Ordinal) || !string.Equals(portfolio.BaseCurrency, options.Currency, StringComparison.Ordinal) || !portfolio.BrokerAccountRefs.Contains(options.ExecutionAccountReference, StringComparer.Ordinal))
            throw new InvalidOperationException("The reserved Development Portfolio identity conflicts with existing content.");
    }

    async Task<PortfolioFinancialPolicyReadModel> EnsureFinancialPolicyAsync(PortfolioReadModel portfolio, CatalogKey[] deployments, CancellationToken token)
    {
        var baselineDeployments=deployments;
        var additionalDeployments=esDailyPermissions is null?[]:await esDailyPermissions.GetAsync(portfolio.PortfolioId,token).ConfigureAwait(false);
        if(esDailyPermissions is not null)
            deployments=deployments.Concat(additionalDeployments).Distinct().ToArray();
        var existing = await queries.GetPoliciesAsync(portfolio.PortfolioId, 200, token).ConfigureAwait(false);
        if (!existing.Success || existing.Value is null)
            throw new InvalidOperationException("Development policy discovery failed: " + existing.ErrorMessage);
        var matches = existing.Value.Items.Where(x => string.Equals(x.Name, "IFM Development Paper Limits", StringComparison.Ordinal)).ToArray();
        if (matches.Select(x => x.PolicyId).Distinct().Count() > 1)
            throw new InvalidOperationException("Multiple financial policy identities use the reserved Development policy name.");
        PortfolioFinancialPolicyReadModel policy;
        if (matches.Length == 0)
        {
            var policyId = await identities.AllocatePolicyIdAsync(token).ConfigureAwait(false);
            policy = Policy(portfolio.PortfolioId, policyId, deployments);
            await RequireSuccess(policies.CreatePolicyAsync(policy, StableId("financial-policy"), token), "Create Development financial policy").ConfigureAwait(false);
        }
        else
        {
            policy = matches.OrderByDescending(x => x.PolicyVersion).First();
            if (!IncludesOptions && policy.TradeFamilyLimits.Any(row => row.CatalogDeployment is null || !deployments.Contains(row.CatalogDeployment)))
                throw new InvalidOperationException("DAILY_FUTURES.EXISTING_FINANCIAL_POLICY_REQUIRES_SEPARATE_RECOVERY");
            var expected = Policy(portfolio.PortfolioId, policy.PolicyId, deployments)with
            {
                PolicyVersion = policy.PolicyVersion,
                OperatingState = policy.OperatingState,
                AggregateRevision = policy.AggregateRevision
            };
            var approvedExtension=additionalDeployments.Length>0
                && policy.TradeFamilyLimits.All(row=>row.CatalogDeployment is not null)
                && EsDailyPermissionUpgrade.IsAllowed(policy.TradeFamilyLimits.Select(row=>row.CatalogDeployment!).ToArray(),baselineDeployments,additionalDeployments);
            if(approvedExtension)
            {
                var daily=policy.TradeFamilyLimits.Single(row=>row.CatalogDeployment==new CatalogKey(StrategyCatalogKind.Deployment,
                    StrategyCatalogExamples.StableId("DevelopmentDailyFuture"),DevelopmentTradingPortfolioDefaults.DeploymentVersion(TimeFrameType.Daily)));
                // Grant the exact additional identities; preserve every existing
                // monetary limit and copy the existing Daily limit to new families.
                expected=expected with { TradeFamilyLimits=deployments.Select(key=>policy.TradeFamilyLimits.SingleOrDefault(row=>row.CatalogDeployment==key)
                    ?? EsDailyPermissionUpgrade.PreserveLimit(policy.TradeFamilyLimits.SingleOrDefault(row=>row.CatalogDeployment is {} old&&old.Kind==key.Kind&&old.Id==key.Id)??daily,key)).ToArray() };
            }
            if (!string.Equals(policy.CanonicalSha256(), expected.CanonicalSha256(), StringComparison.Ordinal))
            {
                // The approved manifest changes strategy permissions, never capital or monetary limits.
                var prior = expected with
                {
                    TradeFamilyLimits = policy.TradeFamilyLimits
                };
                if (!string.Equals(policy.CanonicalSha256(), prior.CanonicalSha256(), StringComparison.Ordinal) || !approvedExtension && !LegacyDeployments(policy.TradeFamilyLimits.Select(x => x.CatalogDeployment), DevelopmentTradingPortfolioOptions.Horizons))
                    throw new InvalidOperationException("Existing Development financial policy has unrelated changes; cannot migrate automatically.");
                strategyPermissionsChanged = true;
                var replacement = expected with
                {
                    PolicyVersion = policy.PolicyVersion + 1,
                    OperatingState = PortfolioFinancialPolicyState.Draft
                };
                await RequireSuccess(policies.AddPolicyVersionAsync(replacement, policy.AggregateRevision, token), "Migrate Development strategy permissions").ConfigureAwait(false);
                policy = await RequiredEventually(async () =>
                {
                    var result = await queries.GetPolicyAsync(policy.PolicyId, cancellationToken: token).ConfigureAwait(false);
                    return result.Value?.PolicyVersion == replacement.PolicyVersion ? result : new ServiceResult<PortfolioFinancialPolicyReadModel>(false, 0, "Projection pending", null);
                }, "Read migrated Development policy", token).ConfigureAwait(false);
            }
        }

        if (portfolio.ActivePolicyId == 0 || portfolio.ActivePolicyId == policy.PolicyId && portfolio.ActivePolicyVersion < policy.PolicyVersion)
        {
            var policyRevision = (await RequiredEventually(() => queries.GetPolicyAsync(policy.PolicyId, cancellationToken: token), "Read Development policy revision", token).ConfigureAwait(false)).AggregateRevision;
            var portfolioRevision = await PortfolioRevisionAsync(portfolio.PortfolioId, token).ConfigureAwait(false);
            await RequireSuccess(policies.ActivateAndAssignAsync(new(portfolio.PortfolioId, policy.PolicyId), policy.PolicyVersion, policyRevision, portfolioRevision, token), "Activate Development financial policy").ConfigureAwait(false);
            policy = await RequiredEventually(() => queries.GetActivePolicyAsync(portfolio.PortfolioId, token), "Read active Development policy", token).ConfigureAwait(false);
        }
        else if (portfolio.ActivePolicyId != policy.PolicyId || portfolio.ActivePolicyVersion != policy.PolicyVersion)
            throw new InvalidOperationException("Development Portfolio already references a different financial policy.");
        return policy;
    }

    PortfolioFinancialPolicyReadModel Policy(int portfolioId, int policyId, CatalogKey[] deployments) => new()
    {
        PortfolioId = portfolioId,
        PolicyId = policyId,
        PolicyVersion = 1,
        SchemaVersion = 3,
        Name = "IFM Development Paper Limits",
        OperatingState = PortfolioFinancialPolicyState.Draft,
        BaseCurrency = options.Currency,
        CapitalBase = options.DevelopmentCapital,
        ProtectedReserve = options.ProtectedReserve,
        MaximumDeployableCapital = options.DevelopmentCapital - options.ProtectedReserve,
        MaximumRiskPerTrade = options.MaximumRiskPerTrade,
        MaximumAggregateRisk = options.MaximumAggregateRisk,
        MaximumMargin = options.MaximumMargin,
        MaximumGrossNotional = options.MaximumGrossNotional,
        MaximumOpenPositions = options.MaximumOpenPositions,
        MaximumDrawdownAmount = options.MaximumDrawdown,
        TradeFamilyLimits = deployments.Select(x => new TradeFamilyRiskLimitReadModel { CatalogDeployment = x, Enabled = true, MaximumRiskPerTrade = options.MaximumRiskPerTrade, MaximumAggregateRisk = options.MaximumAggregateRisk, MaximumMargin = options.MaximumMargin, MaximumGrossNotional = options.MaximumGrossNotional, MaximumOpenPositions = options.MaximumOpenPositions }).ToArray(),
        EffectiveFromUtc = ManifestEpoch,
        CreatedOnUtc = ManifestEpoch,
        CreatedBy = Principal
    };
    async Task<FundMandateReadModel> EnsureFundAsync(PortfolioReadModel portfolio, PortfolioFinancialPolicyReadModel policy, TimeFrameType horizon, CatalogKey[] deployments, TradeSelectionParameterSet selection, SelectionConstructionPolicy construction, CancellationToken token)
    {
        var baselineDeployments=deployments;
        var additionalDeployments=horizon==TimeFrameType.Daily&&esDailyPermissions is not null
            ?await esDailyPermissions.GetAsync(portfolio.PortfolioId,token).ConfigureAwait(false):[];
        deployments=deployments.Concat(additionalDeployments).Distinct().ToArray();
        var year = BusinessUtc.Year;
        var code = $"DEV-{year}-{horizon.ToString().ToUpperInvariant()}";
        var page = await queries.GetFundsAsync(portfolio.PortfolioId, null, 200, cancellationToken: token).ConfigureAwait(false);
        if (!page.Success || page.Value is null)
            throw new InvalidOperationException("Development Fund discovery failed: " + page.ErrorMessage);
        var matches = page.Value.Items.Where(x => string.Equals(x.FundCode, code, StringComparison.Ordinal)).ToArray();
        if (matches.Select(x => x.FundId).Distinct().Count() > 1)
            throw new InvalidOperationException($"Multiple Fund identities use reserved code {code}.");
        FundMandateReadModel fund;
        var portfolioRevision = await PortfolioRevisionAsync(portfolio.PortfolioId, token).ConfigureAwait(false);
        if (matches.Length == 0)
        {
            var fundId = await identities.AllocateFundIdAsync(token).ConfigureAwait(false);
            fund = Fund(portfolio.PortfolioId, fundId, code, horizon, deployments);
            await RequireSuccess(funds.CreateFundMandateAsync(fund, StableId("fund/" + code), token), $"Create {horizon} Development Fund").ConfigureAwait(false);
            await RequireSuccess(portfolios.AddFundAsync(new(portfolio.PortfolioId, fundId), portfolioRevision, token), $"Add {horizon} Fund to Portfolio").ConfigureAwait(false);
            portfolioRevision++;
        }
        else
            fund = matches.OrderByDescending(x => x.FundMandateVersion).First();
        if (!fund.PermittedTradeStrategyFamilies.Select(x => x.CatalogDeployment).SequenceEqual(deployments.Cast<CatalogKey?>()) || !fund.EligibleAssetTypes.SequenceEqual(horizon == TimeFrameType.Daily ? new[] { "Futures" } : new[] { "FuturesOption" }))
        {
            var currentManifest = (horizon == TimeFrameType.Daily ? new[] { "Future" } : new[] { "Vertical", "IronCondor" })
                .Select(family => new CatalogKey(StrategyCatalogKind.Deployment, StrategyCatalogExamples.StableId($"Development{horizon}{family}"),
                    DevelopmentTradingPortfolioDefaults.DeploymentVersion(horizon)))
                .ToHashSet();
            if (!LegacyDeployments(fund.PermittedTradeStrategyFamilies.Select(x => x.CatalogDeployment), [horizon])
                && !currentManifest.SetEquals(fund.PermittedTradeStrategyFamilies.Select(x => x.CatalogDeployment).OfType<CatalogKey>())
                && !(additionalDeployments.Length>0&&fund.PermittedTradeStrategyFamilies.All(x=>x.CatalogDeployment is not null)
                    &&EsDailyPermissionUpgrade.IsAllowed(fund.PermittedTradeStrategyFamilies.Select(x=>x.CatalogDeployment!).ToArray(),baselineDeployments,additionalDeployments)))
                throw new InvalidOperationException($"Existing {horizon} Development Fund contains unrelated permissions; cannot migrate automatically.");
            strategyPermissionsChanged = true;
            var approved = Fund(portfolio.PortfolioId, fund.FundId, code, horizon, deployments);
            var replacement = fund with
            {
                FundMandateVersion = fund.FundMandateVersion + 1,
                PermittedTradeStrategyFamilies = approved.PermittedTradeStrategyFamilies,
                PermittedTradeFamilies = approved.PermittedTradeFamilies,
                EligibleAssetTypes = approved.EligibleAssetTypes
            };
            await RequireSuccess(funds.AddFundMandateVersionAsync(replacement, await (FundRevisionAsync(portfolio.PortfolioId, fund.FundId, token)).ConfigureAwait(false), token), $"Migrate {horizon} strategy permissions").ConfigureAwait(false);
            fund = await RequiredEventually(async () =>
            {
                var result = await queries.GetFundAsync(portfolio.PortfolioId, fund.FundId, cancellationToken: token).ConfigureAwait(false);
                return result.Value?.FundMandateVersion == replacement.FundMandateVersion ? result : new ServiceResult<FundMandateReadModel>(false, 0, "Projection pending", null);
            }, "Read migrated Development Fund", token).ConfigureAwait(false);
        }

        var assignments = await queries.GetAssignmentsAsync(portfolio.PortfolioId, fund.FundId, fund.FundMandateVersion, token).ConfigureAwait(false);
        if (!assignments.Success || assignments.Value is null)
            throw new InvalidOperationException("Development assignment discovery failed: " + assignments.ErrorMessage);
        var fundRevision = await FundRevisionAsync(portfolio.PortfolioId, fund.FundId, token).ConfigureAwait(false);
        foreach (var deployment in deployments)
        {
            if (assignments.Value.Any(x => x.TradeStrategyFamily?.CatalogDeployment == deployment))
                continue;
            var stored = await configuration.GetStrategyCatalogAsync(deployment, token).ConfigureAwait(false) ?? throw new InvalidOperationException("Development deployment disappeared during provisioning.");
            var asset = stored.Definition.Code.Contains("Future", StringComparison.Ordinal) ? "Futures" : "FuturesOption";
            var deploymentSelection=stored.Definition.PipelineParameters.Single(value=>value.Kind==CatalogPipelineParameterKind.TradeSelection);
            var deploymentComposition=stored.Definition.PipelineParameters.Single(value=>value.Kind==CatalogPipelineParameterKind.OrderComposition);
            var assignment = new FundTradeTemplateAssignmentReadModel
            {
                PortfolioId = portfolio.PortfolioId,
                PortfolioVersion = portfolio.PortfolioVersion,
                FundId = fund.FundId,
                FundMandateVersion = fund.FundMandateVersion,
                AssignmentVersion = fundRevision + 1,
                TradeTemplateId = deployment.Id,
                TradeTemplateVersion = deployment.Version,
                Enabled = true,
                DecisionHorizon = horizon.ToString(),
                UnderlyingUniverse = [options.InstrumentRoot],
                AssetType = asset,
                TradeFamily = stored.Definition.Code,
                Priority = ((stored.Definition.Code.Contains("Future", StringComparison.Ordinal)) switch
                {
                    true => 10,
                    _ => stored.Definition.Code.Contains("Vertical", StringComparison.Ordinal) ? 20 : 30
                }),
                EffectiveFromUtc = ManifestEpoch,
                TradeSelectionHintProfileId = deploymentSelection.Id,
                TradeSelectionHintProfileVersion = deploymentSelection.Version,
                OrderCompositionProfileId = deploymentComposition.Id,
                OrderCompositionProfileVersion = deploymentComposition.Version,
                CreatedOnUtc = ManifestEpoch,
                CreatedBy = Principal,
                SchemaVersion = 3,
                TradeStrategyFamily = new(0, 0)
                {
                    CatalogDeployment = deployment
                }
            };
            await RequireSuccess(funds.AssignTradeTemplateAsync(assignment, fundRevision, token), $"Assign {stored.Definition.Code}").ConfigureAwait(false);
            fundRevision++;
        }

        var allocationRead = await queries.GetFundAllocationAsync(portfolio.PortfolioId, fund.FundId, token).ConfigureAwait(false);
        if (allocationRead.Value is { } allocation && (allocation.FundMandateVersion != fund.FundMandateVersion || allocation.SourcePolicyVersion != policy.PolicyVersion))
        {
            strategyPermissionsChanged = true;
            await RequireSuccess(portfolios.DelegateAllocationAsync(allocation with { PortfolioVersion = portfolio.PortfolioVersion, FundMandateVersion = fund.FundMandateVersion, AllocationVersion = allocation.AllocationVersion + 1, SourcePolicyVersion = policy.PolicyVersion }, portfolioRevision, token), "Migrate allocation references without changing capital").ConfigureAwait(false);
            portfolioRevision++;
        }

        if (!allocationRead.Success)
        {
            await RequireSuccess(portfolios.DelegateAllocationAsync(new() { PortfolioId = portfolio.PortfolioId, PortfolioVersion = portfolio.PortfolioVersion, FundId = fund.FundId, FundMandateVersion = fund.FundMandateVersion, AllocationVersion = 1, TargetWeight = 1m / 3m, MinimumWeight = 0, MaximumWeight = 1, AllocatedCapital = FundCapital(horizon), Currency = options.Currency, SourcePolicyId = policy.PolicyId, SourcePolicyVersion = policy.PolicyVersion, EffectiveFromUtc = ManifestEpoch, CreatedOnUtc = ManifestEpoch, CreatedBy = Principal }, portfolioRevision, token), $"Delegate {horizon} allocation").ConfigureAwait(false);
            portfolioRevision++;
        }

        var envelopeRead = await queries.GetFundRiskEnvelopeAsync(portfolio.PortfolioId, fund.FundId, BusinessUtc, token).ConfigureAwait(false);
        if (envelopeRead.Value is { } envelope && (envelope.FundMandateVersion != fund.FundMandateVersion || envelope.SourcePolicyVersion != policy.PolicyVersion))
        {
            strategyPermissionsChanged = true;
            await RequireSuccess(portfolios.DelegateRiskEnvelopeAsync(envelope with { PortfolioVersion = portfolio.PortfolioVersion, FundMandateVersion = fund.FundMandateVersion, EnvelopeVersion = envelope.EnvelopeVersion + 1, SourcePolicyVersion = policy.PolicyVersion }, portfolioRevision, token), "Migrate risk-envelope references without changing risk limits").ConfigureAwait(false);
            portfolioRevision++;
        }

        if (!envelopeRead.Success)
        {
            var allocated = FundCapital(horizon);
            await RequireSuccess(portfolios.DelegateRiskEnvelopeAsync(new() { PortfolioId = portfolio.PortfolioId, PortfolioVersion = portfolio.PortfolioVersion, FundId = fund.FundId, FundMandateVersion = fund.FundMandateVersion, EnvelopeId = StableId("envelope/" + code), EnvelopeVersion = 1, CapacityState = FundCapacityState.Available, Currency = options.Currency, AllocatedCapital = allocated, AvailableCapital = allocated, MaximumRiskPerTrade = Math.Min(options.MaximumRiskPerTrade, allocated), MaximumAggregateRisk = Math.Min(options.MaximumAggregateRisk, allocated), MaximumMargin = Math.Min(options.MaximumMargin, allocated), MaximumGrossNotional = options.MaximumGrossNotional / 3m, MaximumContracts = options.MaximumContracts, MaximumOpenPositions = options.MaximumOpenPositions, MaximumDrawdown = Math.Min(options.MaximumDrawdown, allocated), RemainingLossBudget = Math.Min(options.MaximumDrawdown, allocated), EffectiveFromUtc = ManifestEpoch, ExpiresAtUtc = new(BusinessUtc.Year + 2, 1, 1, 0, 0, 0, DateTimeKind.Utc), SourcePolicyId = policy.PolicyId, SourcePolicyVersion = policy.PolicyVersion, CreatedOnUtc = ManifestEpoch, CreatedBy = Principal }, portfolioRevision, token), $"Delegate {horizon} risk envelope").ConfigureAwait(false);
            portfolioRevision++;
        }

        _ = await PortfolioRevisionAsync(portfolio.PortfolioId, token, portfolioRevision).ConfigureAwait(false);
        _ = await FundRevisionAsync(portfolio.PortfolioId, fund.FundId, token, fundRevision).ConfigureAwait(false);
        return await RequiredEventually(() => queries.GetFundAsync(portfolio.PortfolioId, fund.FundId, cancellationToken: token), $"Read {horizon} Development Fund", token).ConfigureAwait(false);
    }

    FundMandateReadModel Fund(int portfolioId, int fundId, string code, TimeFrameType horizon, CatalogKey[] deployments) => new()
    {
        PortfolioId = portfolioId,
        FundId = fundId,
        FundCode = code,
        Name = $"ES {horizon} Development Fund",
        FundMandateVersion = 1,
        SchemaVersion = 3,
        TradingYear = BusinessUtc.Year,
        OperatingState = FundOperatingState.Draft,
        EffectiveFromUtc = new(BusinessUtc.Year, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        EffectiveUntilUtc = new(BusinessUtc.Year + 1, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        DecisionHorizon = horizon.ToString(),
        Objective = "Exercise the production decision, composition, capacity and risk path with paper capital.",
        UnderlyingUniverse = [options.InstrumentRoot],
        EligibleAssetTypes = horizon == TimeFrameType.Daily ? ["Futures"] : ["FuturesOption"],
        PermittedDirections = Enum.GetNames<MarketConditionDirection>().Where(x => !string.Equals(x, nameof(MarketConditionDirection.Undefined), StringComparison.Ordinal)).ToArray(),
        PermittedConditions = Enum.GetNames<MarketConditionType>().Where(x => !string.Equals(x, nameof(MarketConditionType.Undefined), StringComparison.Ordinal)).ToArray(),
        PermittedTradeFamilies = deployments.Select(DevelopmentDeploymentCode).ToArray(),
        PermittedTradeStrategyFamilies = deployments.Select(x => new TradeStrategyFamilyReference(0, 0) { CatalogDeployment = x }).ToArray(),
        CreatedOnUtc = ManifestEpoch,
        CreatedBy = Principal
    };
    async Task EnsureFinancialBookAsync(int portfolioId, int[] fundIds, CancellationToken token)
    {
        var scope = new FinancialReadScope
        {
            PortfolioId = portfolioId,
            Access = new(Principal, ["PortfolioAdministrator"])
        };
        var resumeImporting = false;
        FinancialLedgerConfiguration? importingConfiguration = null;
        var existing = await financial.GetFinancialLedgerConfigurationAsync(scope, new(), token).ConfigureAwait(false);
        if (existing.Success && existing.Value?.Status == FinancialReadStatus.Found)
        {
            var value = existing.Value.Value!;
            if (!string.Equals(value.Environment, "Emulator", StringComparison.Ordinal))
                throw new InvalidOperationException($"Development ledger exists in {value.Environment}; operator recovery is required.");
            if (string.Equals(value.OperatingState, "NeedsRefresh", StringComparison.Ordinal) || strategyPermissionsChanged && string.Equals(value.OperatingState, "Active", StringComparison.Ordinal))
            {
                var refreshAuthority = await financial.PrepareFinancialAuthorityAsync(scope, new(true), token).ConfigureAwait(false);
                var refreshAuthorityDraft = refreshAuthority.Value?.Value?.Draft ?? throw new InvalidOperationException("Development financial authority refresh preparation failed: " + refreshAuthority.ErrorMessage);
                await ConfigureAsync(portfolioId, refreshAuthority.Value!.FinancialRevision, refreshAuthorityDraft with { Reason = "Refresh current Development Fund spending" }, token, StableId("development-authority/" + refreshAuthority.Value.FinancialRevision)).ConfigureAwait(false);
                existing = await financial.GetFinancialLedgerConfigurationAsync(scope, new(), token).ConfigureAwait(false);
                value = existing.Value?.Value ?? throw new InvalidOperationException("Development ledger disappeared after authority refresh.");
            }

            if (string.Equals(value.OperatingState, "Importing", StringComparison.Ordinal))
            {
                resumeImporting = true;
                importingConfiguration = value;
            }
            else
            {
                if (!string.Equals(value.OperatingState, "Active", StringComparison.Ordinal))
                    throw new InvalidOperationException($"Development ledger exists but is {value.Environment}/{value.OperatingState}; operator recovery is required.");
                var balance = await financial.GetAccountBalancesAsync(scope, new(), token).ConfigureAwait(false);
                if (!balance.Success || balance.Value?.Value is not { MigrationQualified: true })
                    throw new InvalidOperationException("Development ledger is missing qualified, separately posted capital.");
                for (var index = 0; index < fundIds.Length; index++)
                {
                    var posting = await financial.GetPostingReceiptAsync(scope, new(StableId("development-capital/" + index)), token).ConfigureAwait(false);
                    if (!posting.Success || posting.Value is not { Status: FinancialReadStatus.Found, Value.Posting.Receipt.FundId: var fundId } || fundId != fundIds[index])
                        throw new InvalidOperationException($"Development Fund {fundIds[index]} is missing its separately entered capital receipt.");
                }

                return;
            }
        }

        LedgerConfigurationRequest draft;
        if (resumeImporting)
        {
            var importedLedgerConfiguration = importingConfiguration ?? throw new InvalidOperationException("Development importing ledger configuration is unavailable.");
            draft = new()
            {
                BookId = importedLedgerConfiguration.BookId,
                Book = importedLedgerConfiguration.DevelopmentQualificationBook ?? throw new InvalidOperationException("Development importing ledger is missing its qualification book."),
                Accounts = importedLedgerConfiguration.Accounts.Select(account => account.Definition).ToArray(),
                Rules = importedLedgerConfiguration.Rules.Select(rule => rule.Definition).ToArray()
            };
        }
        else
        {
            var prepared = await financial.PrepareFinancialBookAsync(scope, new(options.ExecutionAccountReference, new(2026, 1, 1), new(2099, 12, 31)), token).ConfigureAwait(false);
            draft = prepared.Value?.Value?.Draft ?? throw new InvalidOperationException("Development ledger preparation failed: " + prepared.ErrorMessage);
            await ConfigureAsync(portfolioId, 0, draft with { Reason = "Create Development paper-trading book" }, token).ConfigureAwait(false);
        }

        var rule = draft.Rules.Single(x => x.Kind == LedgerTransactionKind.DepositConfirmed);
        var requested = ManifestEpoch;
        for (var index = 0; index < fundIds.Length; index++)
        {
            var operation = StableId("development-capital/" + index);
            var amount = index == fundIds.Length - 1 ? options.DevelopmentCapital - Enumerable.Range(0, index).Sum(FundCapitalByIndex) : FundCapitalByIndex(index);
            var post = new PostFundTransactionCommand
            {
                CommandId = operation,
                OperationId = operation,
                PortfolioId = portfolioId,
                EntityId = new(portfolioId),
                Subject = new(ActorType.Command, PostFundTransactionCommand.Actor, PostFundTransactionCommand.Verb, portfolioId.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                CorrelationId = operation,
                CausationId = operation,
                RequestedAtUtc = requested,
                ExpiresAtUtc = new(2099, 12, 31, 0, 0, 0, DateTimeKind.Utc),
                ExpectedFinancialRevision = index + 1,
                Access = new(Principal, ["PortfolioAdministrator"]),
                Body = new()
                {
                    BookId = draft.BookId,
                    FundId = fundIds[index],
                    Amount = amount,
                    Currency = options.Currency,
                    TransactionKind = LedgerTransactionKind.DepositConfirmed,
                    AccountingDate = DateOnly.FromDateTime(ManifestEpoch),
                    ValueDate = DateOnly.FromDateTime(ManifestEpoch),
                    Description = "Separately entered Development paper capital",
                    PostingRule = new()
                    {
                        RuleId = rule.RuleId,
                        Version = rule.Version,
                        ContentHash = rule.ContentHash
                    },
                    Source = new()
                    {
                        System = "DevelopmentPortfolioProvisioner",
                        SourceEntityId = options.PortfolioName,
                        SourceEventId = operation,
                        SourceContentHash = new('D', 64),
                        OccurredAtUtc = requested
                    },
                    MovementEvidence = new()
                    {
                        Status = MovementStatus.Confirmed,
                        SourceReference = "Configured paper capital; no live cash movement"
                    }
                }
            };
            post = global::TomasAI.IFM.Shared.EventModelActor.MessageOrigins.Copy(post, post with
            {
                InputSha256 = FinancialCanonicalHash.Request(post)
            });
            await RequireFinancial(await financial.PostAsync(post, token).ConfigureAwait(false), "Post Development capital").ConfigureAwait(false);
        }

        var reconcileId = StableId("development-reconciliation/" + portfolioId);
        var capitalCut = $"development-capital:{StableId("development-capital/0")}:{StableId("development-capital/1")}:{StableId("development-capital/2")}";
        if (importingConfiguration?.LatestReconciliation?.ReconciliationId != reconcileId)
        {
            await ConfigureAsync(portfolioId, fundIds.Length + 1, new() { Action = LedgerConfigurationAction.Reconcile, BookId = draft.BookId, SourceCut = capitalCut, Reason = "Reconcile separately entered Development capital" }, token, reconcileId).ConfigureAwait(false);
        }

        await ConfigureAsync(portfolioId, fundIds.Length + 2, new() { Action = LedgerConfigurationAction.QualifyDevelopmentBook, BookId = draft.BookId, Book = draft.Book, ReconciliationId = reconcileId, SourceCut = capitalCut, Reason = "Qualify fresh Development paper book" }, token, StableId("development-qualification")).ConfigureAwait(false);
        var authority = await financial.PrepareFinancialAuthorityAsync(scope, new(true), token).ConfigureAwait(false);
        var authorityDraft = authority.Value?.Value?.Draft ?? throw new InvalidOperationException("Development financial authority preparation failed: " + authority.ErrorMessage);
        await ConfigureAsync(portfolioId, authority.Value!.FinancialRevision, authorityDraft with { Reason = "Enable current Development Fund spending" }, token, StableId("development-authority")).ConfigureAwait(false);
        ServiceResult<FinancialRead<FinancialLedgerConfiguration>>? verified = null;
        var deadline = DateTime.UtcNow.AddSeconds(10);
        do
        {
            verified = await financial.GetFinancialLedgerConfigurationAsync(scope, new(), token).ConfigureAwait(false);
            if (verified.Success && verified.Value is { Status: FinancialReadStatus.Found, Value.OperatingState: "Active" })
                return;
            await Task.Delay(50, token).ConfigureAwait(false);
        }
        while (DateTime.UtcNow < deadline);
        throw new InvalidOperationException($"Development financial book did not reach Active (read success {verified?.Success}, " + $"status {verified?.Value?.Status}, state {verified?.Value?.Value?.OperatingState}, error {verified?.ErrorMessage}).");
    }

    public Task ConfigureSessionAsync(int portfolioId,FinancialRead<FinancialAuthorityDraft> prepared,CancellationToken token)
    {
        var body = prepared.Value?.Draft;
        if (!options.Enabled || body?.Action != LedgerConfigurationAction.RefreshAuthority ||
            body.Book?.Environment != "Emulator" || body.Book.PortfolioId != portfolioId ||
            body.Book.ExecutionAccountReference != options.ExecutionAccountReference)
            throw new InvalidOperationException("Development ES book mismatch.");
        return ConfigureAsync(portfolioId,prepared.FinancialRevision,body with { Reason = "ES Daily session authority" },
            token,StableId("development-es-session/" + prepared.FinancialRevision));
    }

    async Task ConfigureAsync(int portfolioId, long revision, LedgerConfigurationRequest body, CancellationToken token, Guid? id = null)
    {
        var operation = id ?? StableId("ledger-create");
        var command = new ConfigureLedgerCommand
        {
            CommandId = operation,
            OperationId = operation,
            PortfolioId = portfolioId,
            EntityId = new(portfolioId),
            Subject = new(ActorType.Command, ConfigureLedgerCommand.Actor, ConfigureLedgerCommand.Verb, portfolioId.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            CorrelationId = operation,
            CausationId = operation,
            RequestedAtUtc = ManifestEpoch,
            ExpiresAtUtc = new(2099, 12, 31, 0, 0, 0, DateTimeKind.Utc),
            ExpectedFinancialRevision = revision,
            Access = new(Principal, ["PortfolioAdministrator", "LedgerConfigure", "LedgerImport"]),
            Body = body
        };
        command = global::TomasAI.IFM.Shared.EventModelActor.MessageOrigins.Copy(command, command with
        {
            InputSha256 = FinancialCanonicalHash.Request(command)
        });
        await RequireFinancial(await financial.ConfigureAsync(command, token).ConfigureAwait(false), body.Action.ToString()).ConfigureAwait(false);
    }

    async Task EnsureSelectionPolicyAsync(TradeSelectionParameterSet policy, DateTime now, CancellationToken token)
    {
        var current = await configuration.GetTradeSelectionVersionAsync(policy.ParameterSetId, policy.Version, token).ConfigureAwait(false);
        var hash = TradeSelectionPolicy.Hash(policy);
        if (current is null)
            await configuration.InsertTradeSelectionDraftAsync(policy, "Development paper-trading selector policy", Principal, token).ConfigureAwait(false);
        else if (!string.Equals(current.PayloadSha256, hash, StringComparison.Ordinal))
            throw new InvalidOperationException($"Development selector {policy.TargetHorizon} hash conflict.");
        if (current?.Status != ConfigurationParameterSetStatus.Published)
            await configuration.PublishAsync(StrategyParameterSetKind.TradeSelection, policy.ParameterSetId, policy.Version, now.AddSeconds(-1), token).ConfigureAwait(false);
        _ = await configuration.GetEffectiveTradeSelectionVersionAsync(policy.ParameterSetId, policy.Version, hash, now, token).ConfigureAwait(false);
    }

    async Task EnsurePipelinePolicyAsync(CatalogPipelineParameterKind kind, Guid id, int version, string hash, Func<Task> insert, StrategyParameterSetKind publishKind, DateTime now, CancellationToken token)
    {
        var current = await configuration.GetSelectionPipelinePolicyAsync(kind, id, version, token).ConfigureAwait(false);
        if (current is null)
            await insert().ConfigureAwait(false);
        else if (!string.Equals(current.PayloadSha256, hash, StringComparison.Ordinal))
            throw new InvalidOperationException($"Development {kind} {id}/v{version} conflicts with the immutable manifest " + $"(stored {current.PayloadSha256}, expected {hash}).");
        if (current?.Status != CatalogLifecycleStatus.Published)
            await configuration.PublishAsync(publishKind, id, version, now.AddSeconds(-1), token).ConfigureAwait(false);
        var verified = await configuration.GetSelectionPipelinePolicyAsync(kind, id, version, token).ConfigureAwait(false);
        if (verified is not { Status: CatalogLifecycleStatus.Published } || !string.Equals(verified.PayloadSha256, hash, StringComparison.Ordinal))
            throw new InvalidOperationException($"Development {kind} failed publication verification.");
    }

    async Task EnsureCatalogAsync(StrategyCatalogDefinition definition, DateTime now, CancellationToken token)
    {
        var expected = StrategyCatalogValidation.ContentHash(definition);
        var current = await configuration.GetStrategyCatalogAsync(definition.Key, token).ConfigureAwait(false);
        if (current is null)
        {
            if (definition.Key.Version > 1 && await configuration.GetStrategyCatalogAsync(definition.Key with { Version = definition.Key.Version - 1 }, token).ConfigureAwait(false)is null)
                await EnsureCatalogAsync(definition with { Key = definition.Key with { Version = definition.Key.Version - 1 } }, now, token).ConfigureAwait(false);
            var inserted = await configuration.InsertStrategyCatalogDraftAsync(definition, definition.Key.Version - 1, Principal, token).ConfigureAwait(false);
            if (!string.Equals(inserted, expected, StringComparison.Ordinal))
                throw new InvalidOperationException("Development catalog insert returned an unexpected hash.");
            current = await configuration.GetStrategyCatalogAsync(definition.Key, token).ConfigureAwait(false);
        }

        if (!string.Equals(current?.ContentHash, expected, StringComparison.Ordinal))
            throw new InvalidOperationException($"Development catalog {definition.Code} conflicts with existing immutable content.");
        if (current.Status == CatalogLifecycleStatus.Draft)
            await (catalogQualification ?? new StrategyCatalogQualification()).PublishAsync(configuration, definition.Key, expected, now.AddSeconds(-1), Principal, token).ConfigureAwait(false);
        else if (current.Status != CatalogLifecycleStatus.Published)
            throw new InvalidOperationException($"Development catalog {definition.Code} is retired.");
    }

    async Task<long> PortfolioRevisionAsync(int id, CancellationToken token, long minimum = 0) => (await RequiredEventually(() => queries.GetPortfolioRevisionAsync(id, token), "Read Portfolio revision", token, value => value.Revision >= minimum).ConfigureAwait(false)).Revision;
    async Task<long> FundRevisionAsync(int portfolioId, int fundId, CancellationToken token, long minimum = 0) => (await RequiredEventually(() => queries.GetFundRevisionAsync(portfolioId, fundId, token), "Read Fund revision", token, value => value.Revision >= minimum).ConfigureAwait(false)).Revision;
    static async Task<T> RequiredEventually<T>(Func<Task<ServiceResult<T>>> read, string operation, CancellationToken token, Func<T, bool>? accept = null)
        where T : class
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        var delay = TimeSpan.FromMilliseconds(50);
        ServiceResult<T>? last = null;
        do
        {
            token.ThrowIfCancellationRequested();
            last = await read().ConfigureAwait(false);
            if (last.Success && last.Value is not null && (accept is null || accept(last.Value)))
                return last.Value;
            await Task.Delay(delay, token).ConfigureAwait(false);
            delay = TimeSpan.FromMilliseconds(Math.Min(delay.TotalMilliseconds * 2, 500));
        }
        while (DateTime.UtcNow < deadline);
        throw new InvalidOperationException(operation + ": " + (last?.ErrorMessage ?? "projection did not become readable"));
    }

    static async Task RequireSuccess(Task<ServiceResult<Guid>> pending, string operation)
    {
        var result = await pending.ConfigureAwait(false);
        if (!result.Success)
            throw new InvalidOperationException(operation + ": " + result.ErrorMessage);
    }

    static Task RequireFinancial(ServiceResult<GuidResult> result, string operation)
    {
        if (!result.Success)
            throw new InvalidOperationException(operation + ": " + result.ErrorMessage);
        return Task.CompletedTask;
    }

    Guid StableId(string value) => DevelopmentTradingPortfolioDefaults.StableId(options.PortfolioName + "/" + value);
    static DateTime PostgreSqlUtc(DateTime value)
    {
        var utc = value.Kind == DateTimeKind.Utc ? value : value.ToUniversalTime();
        return new DateTime(utc.Ticks - utc.Ticks % TimeSpan.TicksPerMicrosecond, DateTimeKind.Utc);
    }

    decimal FundCapital(TimeFrameType horizon) => FundCapitalByIndex(Array.IndexOf(DevelopmentTradingPortfolioOptions.Horizons, horizon));
    decimal FundCapitalByIndex(int index) => DevelopmentTradingPortfolioDefaults.CapitalAllocations(options.DevelopmentCapital)[index];
    /// <summary>Recognizes only exact prior reserved manifests before migrating strategy permission references.</summary>
    static bool LegacyDeployments(IEnumerable<CatalogKey?> actual, IEnumerable<TimeFrameType> horizons)
    {
        var keys = actual.ToArray();
        var frames = horizons.ToArray();
        var original = frames.SelectMany(h => DeploymentFamilies.Select(f => new CatalogKey(StrategyCatalogKind.Deployment, StrategyCatalogExamples.StableId($"Development{h}{f}"), 1))).ToArray();
        var previous = frames.SelectMany(h => (h == TimeFrameType.Daily ? new[] { "Future" } : new[] { "Vertical", "IronCondor" })
            .Select(f => new CatalogKey(StrategyCatalogKind.Deployment, StrategyCatalogExamples.StableId($"Development{h}{f}"), 2))).ToArray();
        return keys.Distinct().Count() == keys.Length
            && (keys.Length == original.Length && original.All(x => keys.Contains(x))
                || keys.Length == previous.Length && previous.All(x => keys.Contains(x)));
    }

    static string DevelopmentDeploymentCode(CatalogKey key)
    {
        foreach(var kind in Enum.GetValues<TomasAI.IFM.Domain.Reference.Shared.ParameterSets.EsDailyStrategyKind>())
            if(TomasAI.IFM.Domain.Reference.Shared.ParameterSets.EsDailyPolicyIds.IsExecutionDeployment(kind,key))
                return TomasAI.IFM.Domain.Reference.Shared.ParameterSets.EsDailyPolicyIds.ExecutionCode(kind);
        foreach (var horizon in DevelopmentTradingPortfolioOptions.Horizons)
            foreach (var family in new[]
            {
                "Future",
                "Vertical",
                "IronCondor"
            }

            )
            {
                var code = $"Development{horizon}{family}";
                if (key == new CatalogKey(StrategyCatalogKind.Deployment, StrategyCatalogExamples.StableId(code), DevelopmentTradingPortfolioDefaults.DeploymentVersion(horizon)))
                    return code;
            }

        throw new InvalidOperationException("Unknown Development deployment key.");
    }

    static DevelopmentCatalog BuildCatalog(CatalogProduct futureProduct, CatalogProduct optionProduct)
        => BuildCatalogForWorkload(futureProduct, optionProduct, true);
    static DevelopmentCatalog BuildCatalogForWorkload(CatalogProduct futureProduct, CatalogProduct? optionProduct, bool includesOptions)
    {
        if (includesOptions && optionProduct is null)throw new InvalidOperationException("Options workload requires its original product metadata.");
        var examples = StrategyCatalogExamples.Create();
        var family = StrategyCatalogExamples.New(StrategyCatalogKind.Family, "DevelopmentPaperFamily", "Development paper trading");
        var structures = new Dictionary<string, StrategyCatalogDefinition>(StringComparer.Ordinal);
        // Shared immutable catalog dependencies retain normal IDs/content; deployment authority selects the workload.
        foreach (var source in examples.Where(x => x.Key.Kind == StrategyCatalogKind.Structure))
        {
            var item = StrategyCatalogExamples.New(StrategyCatalogKind.Structure, "Development" + source.Code, "Development " + source.Name)with
            {
                Legs = source.Legs,
                ExpiryGroups = source.ExpiryGroups,
                Capabilities = source.Capabilities
            };
            structures.Add(source.Code, item);
        }

        var strategy = StrategyCatalogExamples.New(StrategyCatalogKind.Strategy, "DevelopmentRegimeAligned", "Development regime-aligned strategy")with
        {
            Families = [family.Key],
            Structures = structures.Values.Select(x => x.Key).ToArray(),
            Capabilities = [new("evaluator", "RegimeAligned", 1), new("data", "AcceptedMarketAssessment", 1)]
        };
        var variants = new Dictionary<string, StrategyCatalogDefinition>(StringComparer.Ordinal);
        foreach (var source in examples.Where(x => x.Key.Kind == StrategyCatalogKind.Variant))
        {
            var structureCode = examples.Single(x => x.Key == source.Parent).Code;
            var isFuture = string.Equals(structureCode, "Future", StringComparison.Ordinal);
            var item = StrategyCatalogExamples.New(StrategyCatalogKind.Variant, "Development" + source.Code, "Development " + source.Name)with
            {
                Key = new(StrategyCatalogKind.Variant, StrategyCatalogExamples.StableId("Development" + source.Code), 2),
                Parent = structures[structureCode].Key,
                Side = source.Side,
                Bias = source.Bias,
                PremiumMode = source.PremiumMode,
                Capabilities = source.Capabilities,
                VariantLegs = source.VariantLegs,
                Settings = JsonSerializer.SerializeToElement(new { TargetNetDelta = ((isFuture) switch
                {
                    true => (string.Equals(source.Side, "Long", StringComparison.Ordinal) ? 1m : -1m),
                    _ => ((string.Equals(source.Bias, "Balanced", StringComparison.Ordinal)) switch
                    {
                        true => 0m,
                        _ => string.Equals(source.Bias, "Bullish", StringComparison.Ordinal) ? .10m : -.10m
                    })}), BalanceTolerance = .05m, SymmetricWings = true, MinimumWingWidth = isFuture ? 0m : 50m, MaximumWingWidth = isFuture ? 0m : 50m, DeltaUnits = "UnderlyingEquivalent" })
            };
            variants.Add(source.Code, item);
        }

        var schema = StrategyCatalogExamples.New(StrategyCatalogKind.ParameterSchema, "DevelopmentCompositionRulesSchema", "Development composition rules schema")with
        {
            Settings = CompositionRulesSchema.Settings(),
            Capabilities = [new("validator", CompositionRulesContract.Role, 1)]
        };
        var definitions = new List<StrategyCatalogDefinition>
        {
            family
        };
        definitions.AddRange(structures.Values);
        definitions.Add(strategy);
        definitions.AddRange(variants.Values);
        definitions.Add(schema);
        var deployments = new List<CatalogKey>();
        var byHorizon = new Dictionary<TimeFrameType, CatalogKey[]>();
        foreach (var horizon in includesOptions ? DevelopmentTradingPortfolioOptions.Horizons : new[] { TimeFrameType.Daily })
        {
            var selection = TradeSelectionDefaultProfiles.EngineeringDefaults().Single(x => x.TargetHorizon == horizon);
            var construction = DevelopmentTradingPortfolioDefaults.ConstructionPolicies().Single(x => x.ParameterSetId == DevelopmentTradingPortfolioDefaults.ConstructionId(horizon));
            var risk = RiskParameterSet.Default(horizon);
            var horizonKeys = new List<CatalogKey>();
            foreach (var group in new[]
            {
                (Code: "Future", Variants: FutureVariants, Product: futureProduct),
                (Code: "Vertical", Variants: VerticalVariants, Product: optionProduct),
                (Code: "IronCondor", Variants: variants.Keys.Where(x => x.Contains("IronCondor", StringComparison.Ordinal)).ToArray(), Product: optionProduct)
            }.Where(group => horizon == TimeFrameType.Daily ? string.Equals(group.Code, "Future", StringComparison.Ordinal) : !string.Equals(group.Code, "Future", StringComparison.Ordinal)))
            {
                var selected = group.Variants.Select(x => variants[x]).ToArray();
                var rules = CompositionDefaultProfiles.Create(selected, horizon, new Black76ComposerPricer().Version);
                if (!string.Equals(group.Code, "Future", StringComparison.Ordinal))
                {
                    var profiles = DevelopmentTradingPortfolioDefaults.OptionCacheProfiles();
                    rules = rules with
                    {
                        VariantRules = rules.VariantRules.Select(rule =>
                        {
                            var variant = selected.Single(v => v.Key == rule.VariantKey);
                            var profile = profiles.Single(p => p.StrategyDefinitionId == rule.StructureKey.Id);
                            var row = profile.BiasRows.Single(r => string.Equals(r.MarketBias.ToString(), (string.Equals(variant.Bias, "Balanced", StringComparison.Ordinal) ? "Neutral" : variant.Bias), StringComparison.Ordinal));
                            return rule with
                            {
                                AllowedWidths = [50],
                                BaseParameters = rule.BaseParameters with
                                {
                                    MinimumDaysToExpiry = row.MinimumDte,
                                    MaximumDaysToExpiry = row.MaximumDte,
                                    TargetDaysToExpiry = row.PreferredDte,
                                    TargetPutDelta = row.PutDelta.Target,
                                    TargetCallDelta = row.CallDelta.Target,
                                    TargetLegDelta = structures["PutVertical"].Key == rule.StructureKey ? row.PutDelta.Target : row.CallDelta.Target,
                                    LegDeltaTolerance = .03m,
                                    TargetNetDelta = row.TargetNetDelta,
                                    BalanceTolerance = row.NetDeltaTolerance
                                }
                            };
                        }).ToImmutableArray()
                    };
                    CompositionRulesContract.Validate(rules);
                }

                var parameter = StrategyCatalogExamples.New(StrategyCatalogKind.ParameterSet, $"Development{horizon}{group.Code}CompositionRules", $"Development {horizon} {group.Code} composition rules")with
                {
                    Key = new(StrategyCatalogKind.ParameterSet, StrategyCatalogExamples.StableId($"Development{horizon}{group.Code}CompositionRules"), 2),
                    Parent = schema.Key,
                    Settings = JsonSerializer.SerializeToElement(rules)
                };
                definitions.Add(parameter);
                var deployment = StrategyCatalogExamples.New(StrategyCatalogKind.Deployment, $"Development{horizon}{group.Code}", $"Development {horizon} {group.Code}")with
                {
                    Key = new(StrategyCatalogKind.Deployment, StrategyCatalogExamples.StableId($"Development{horizon}{group.Code}"), DevelopmentTradingPortfolioDefaults.DeploymentVersion(horizon)),
                    Parent = strategy.Key,
                    Horizon = horizon,
                    Variants = selected.Select(x => x.Key).ToArray(),
                    Products = [group.Product!],
                    Capabilities = [new("validator", "StructureVariant", 1)],
                    PipelineParameters = [new("selection-policy", CatalogPipelineParameterKind.TradeSelection, selection.ParameterSetId, 1, TradeSelectionPolicy.Hash(selection)), new("composition-policy", CatalogPipelineParameterKind.OrderComposition, construction.ParameterSetId, construction.Version, construction.Hash()), new("risk-policy", CatalogPipelineParameterKind.RiskManagement, risk.ParameterSetId, 1, risk.Hash())],
                    Parameters = [new(CompositionRulesContract.Role, parameter.Key)]
                };
                definitions.Add(deployment);
                deployments.Add(deployment.Key);
                horizonKeys.Add(deployment.Key);
            }

            byHorizon.Add(horizon, [..horizonKeys]);
        }

        return new([..definitions], [..deployments], byHorizon);
    }

    sealed record DevelopmentCatalog(StrategyCatalogDefinition[] Definitions, CatalogKey[] Deployments, IReadOnlyDictionary<TimeFrameType, CatalogKey[]> ByHorizon)
    {
        public CatalogKey[] For(TimeFrameType horizon) => ByHorizon[horizon];
    }
}
