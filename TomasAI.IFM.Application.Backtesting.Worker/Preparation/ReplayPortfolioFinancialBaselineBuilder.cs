using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Preparation;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.ViewModels;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;

/// <summary>Builds reviewable normal definitions from explicitly supplied
/// capital, risk limits, identities and published ES/Daily deployments. It
/// performs no writes and establishes no runtime spending authority.</summary>
public static class ReplayPortfolioFinancialBaselineBuilder
{
    public static ReplayPortfolioFinancialBaseline Create(Guid baselineIdentity, int portfolioId, int fundId, int policyId, int bookId,
        string accountAlias, decimal initialCapitalUsd, ReplayFinancialRiskLimits limits, ReplayFinancialChartIds chartIds,
        DateOnly periodStart, DateOnly periodEnd, DateTime effectiveFromUtc, DateTime expiresAtUtc,
        IReadOnlyList<StoredStrategyCatalogDefinition> deployments,
        string futuresCashPolicy = FuturesCashAccountingPolicy.LegacyPrincipal, bool includeMorningBear = false)
        => Create(baselineIdentity,portfolioId,fundId,policyId,bookId,accountAlias,initialCapitalUsd,limits,chartIds,
            periodStart,periodEnd,effectiveFromUtc,expiresAtUtc,deployments,futuresCashPolicy,includeMorningBear,null);

    public static ReplayPortfolioFinancialBaseline Create(Guid baselineIdentity, int portfolioId, int fundId, int policyId, int bookId,
        string accountAlias, decimal initialCapitalUsd, ReplayFinancialRiskLimits limits, ReplayFinancialChartIds chartIds,
        DateOnly periodStart, DateOnly periodEnd, DateTime effectiveFromUtc, DateTime expiresAtUtc,
        IReadOnlyList<StoredStrategyCatalogDefinition> deployments, string futuresCashPolicy, bool includeMorningBear,
        string? capitalPolicyVersion)
    {
        ArgumentNullException.ThrowIfNull(limits); ArgumentNullException.ThrowIfNull(chartIds); ArgumentNullException.ThrowIfNull(deployments);
        var kinds = includeMorningBear ? Enum.GetValues<EsDailyStrategyKind>() : EsDailyPolicyIds.LegacyKinds.ToArray();
        var actualKeys = deployments.Select(value => value.Definition.Key).ToArray();
        var chartValues = new[] { chartIds.Cash, chartIds.Equity, chartIds.Expense, chartIds.Asset, chartIds.UnrealizedPnl, chartIds.RealizedPnl };
        if (baselineIdentity == Guid.Empty || portfolioId <= 0 || fundId <= 0 || policyId <= 0 || bookId <= 0
            || string.IsNullOrWhiteSpace(accountAlias) || initialCapitalUsd <= 0 || chartValues.Any(value => value <= 0) || chartValues.Distinct().Count() != 6
            || periodStart == default || periodEnd < periodStart || effectiveFromUtc.Kind != DateTimeKind.Utc || expiresAtUtc.Kind != DateTimeKind.Utc || expiresAtUtc <= effectiveFromUtc
            || !HasExactKnownDeploymentKeys(kinds, actualKeys)
            || deployments.Any(value => value.Status != CatalogLifecycleStatus.Published || value.Definition.Horizon != TimeFrameType.Daily
                || value.EffectiveFromUtc is null || value.EffectiveFromUtc > effectiveFromUtc || value.RetiredAtUtc is not null
                || value.Definition.Products.Any(product => product.Symbol != "ES" || product.Currency != "USD" || product.Exchange is not ("CME" or "XCME")))
            || (capitalPolicyVersion is null ? limits.MaximumContracts != 1
                : capitalPolicyVersion != EsDailyCapitalPolicy.StoneXVersion || limits.MaximumContracts is < 1 or > 15
                    || futuresCashPolicy != FuturesCashAccountingPolicy.IntradayEsVariationMargin || !includeMorningBear)
            || limits.MaximumOpenPositions != 1)
            throw new InvalidDataException("BACKTEST.FINANCIAL.EXPLICIT_ES_DAILY_BASELINE_REQUIRED");
        if (futuresCashPolicy is not (FuturesCashAccountingPolicy.LegacyPrincipal or FuturesCashAccountingPolicy.IntradayEsVariationMargin))
            throw new InvalidDataException("BACKTEST.FINANCIAL.UNSUPPORTED_FUTURES_CASH_POLICY");
        var definitions = kinds.Select(kind => deployments.Single(value => EsDailyPolicyIds.IsExecutionDeployment(kind, value.Definition.Key)).Definition).ToArray();
        const string principal = "Frozen Backtesting baseline";
        var deployable = initialCapitalUsd - limits.ProtectedReserveUsd;
        Guid Id(string role) => new(SHA256.HashData(Encoding.UTF8.GetBytes($"BacktestingFinancialBaseline.v1/{baselineIdentity:N}/{role}")).AsSpan(0, 16));
        var portfolio = new PortfolioReadModel { PortfolioId = portfolioId, PortfolioVersion = 1, SchemaVersion = 3,
            Name = "Isolated ES/Daily Backtesting", BaseCurrency = "USD", OperatingState = PortfolioOperatingState.Draft,
            EffectiveFromUtc = effectiveFromUtc, EffectiveUntilUtc = expiresAtUtc,
            BrokerAccountRefs = [accountAlias], CreatedOnUtc = effectiveFromUtc, CreatedBy = principal };
        var policy = new PortfolioFinancialPolicyReadModel { PortfolioId = portfolioId, PolicyId = policyId, PolicyVersion = 1, SchemaVersion = 3,
            Name = "Frozen ES/Daily Backtesting limits", OperatingState = PortfolioFinancialPolicyState.Draft, BaseCurrency = "USD",
            CapitalBase = initialCapitalUsd, ProtectedReserve = limits.ProtectedReserveUsd, MaximumDeployableCapital = deployable,
            MaximumRiskPerTrade = limits.MaximumRiskPerTradeUsd, MaximumAggregateRisk = limits.MaximumAggregateRiskUsd,
            MaximumMargin = limits.MaximumMarginUsd, MaximumGrossNotional = limits.MaximumGrossNotionalUsd,
            MaximumOpenPositions = limits.MaximumOpenPositions, MaximumDrawdownAmount = limits.MaximumDrawdownUsd,
            TradeFamilyLimits = definitions.Select(definition => new TradeFamilyRiskLimitReadModel { CatalogDeployment = definition.Key, Enabled = true,
                MaximumRiskPerTrade = limits.MaximumRiskPerTradeUsd, MaximumAggregateRisk = limits.MaximumAggregateRiskUsd,
                MaximumMargin = limits.MaximumMarginUsd, MaximumGrossNotional = limits.MaximumGrossNotionalUsd,
                MaximumOpenPositions = limits.MaximumOpenPositions }).ToArray(),
            EffectiveFromUtc = effectiveFromUtc, EffectiveUntilUtc = expiresAtUtc, CreatedOnUtc = effectiveFromUtc, CreatedBy = principal };
        var fund = new FundMandateReadModel { PortfolioId = portfolioId, FundId = fundId, FundCode = "BACKTEST-ES-DAILY",
            Name = "ES Daily Backtesting", FundMandateVersion = 1, SchemaVersion = 4, TradingYear = periodStart.Year,
            OperatingState = FundOperatingState.Draft, EffectiveFromUtc = effectiveFromUtc, EffectiveUntilUtc = expiresAtUtc,
            DecisionHorizon = "Daily", Objective = includeMorningBear
                ? "Execute the frozen four-strategy ES/Daily backtest through normal owners."
                : "Execute the frozen three-strategy ES/Daily backtest through normal owners.",
            UnderlyingUniverse = ["ES"], BaseContracts = [new() { Symbol = "ES", ForwardCycles = 0 }], EligibleAssetTypes = ["Futures"],
            PermittedDirections = ["Bullish", "Bearish", "Neutral"],
            PermittedConditions = ["Directional", "RangeBound", "Transition", "VolatilityExpansion", "VolatilityContraction", "Dislocated", "NoOpportunity"],
            PermittedTradeFamilies = definitions.Select(value => value.Code).ToArray(),
            PermittedTradeStrategyFamilies = definitions.Select(value => new TradeStrategyFamilyReference(0, 0) { CatalogDeployment = value.Key }).ToArray(),
            CreatedOnUtc = effectiveFromUtc, CreatedBy = principal };
        var allocation = new FundAllocationReadModel { PortfolioId = portfolioId, PortfolioVersion = 1, FundId = fundId,
            FundMandateVersion = 1, AllocationVersion = 1, TargetWeight = 1, MinimumWeight = 0, MaximumWeight = 1,
            AllocatedCapital = deployable, Currency = "USD", EffectiveFromUtc = effectiveFromUtc, EffectiveUntilUtc = expiresAtUtc,
            SourcePolicyId = policyId, SourcePolicyVersion = 1, CreatedOnUtc = effectiveFromUtc, CreatedBy = principal };
        var envelope = new FundRiskEnvelopeReadModel { PortfolioId = portfolioId, PortfolioVersion = 1, FundId = fundId, FundMandateVersion = 1,
            EnvelopeId = Id("envelope"), EnvelopeVersion = 1, CapacityState = FundCapacityState.Available, Currency = "USD",
            AllocatedCapital = deployable, AvailableCapital = deployable, MaximumRiskPerTrade = limits.MaximumRiskPerTradeUsd,
            MaximumAggregateRisk = limits.MaximumAggregateRiskUsd, MaximumMargin = limits.MaximumMarginUsd,
            MaximumGrossNotional = limits.MaximumGrossNotionalUsd, MaximumContracts = limits.MaximumContracts,
            MaximumOpenPositions = limits.MaximumOpenPositions, MaximumDrawdown = limits.MaximumDrawdownUsd,
            RemainingLossBudget = limits.MaximumDrawdownUsd, EffectiveFromUtc = effectiveFromUtc, ExpiresAtUtc = expiresAtUtc,
            SourcePolicyId = policyId, SourcePolicyVersion = 1, CreatedOnUtc = effectiveFromUtc, CreatedBy = principal };
        var assignments = definitions.Select((definition, index) => new FundTradeTemplateAssignmentReadModel { PortfolioId = portfolioId,
            PortfolioVersion = 1, FundId = fundId, FundMandateVersion = 1, AssignmentVersion = index + 2,
            TradeTemplateId = definition.Key.Id, TradeTemplateVersion = definition.Key.Version, Enabled = true,
            DecisionHorizon = "Daily", UnderlyingUniverse = ["ES"], AssetType = "Futures", TradeFamily = definition.Code, Priority = index,
            EffectiveFromUtc = effectiveFromUtc, EffectiveUntilUtc = expiresAtUtc,
            TradeSelectionHintProfileId = definition.PipelineParameters.Single(value => value.Kind == CatalogPipelineParameterKind.TradeSelection).Id,
            TradeSelectionHintProfileVersion = definition.PipelineParameters.Single(value => value.Kind == CatalogPipelineParameterKind.TradeSelection).Version,
            OrderCompositionProfileId = definition.PipelineParameters.Single(value => value.Kind == CatalogPipelineParameterKind.OrderComposition).Id,
            OrderCompositionProfileVersion = definition.PipelineParameters.Single(value => value.Kind == CatalogPipelineParameterKind.OrderComposition).Version,
            SchemaVersion = 3, TradeStrategyFamily = new(0, 0) { CatalogDeployment = definition.Key }, CreatedOnUtc = effectiveFromUtc, CreatedBy = principal }).ToArray();
        var categories = new[] { "Cash", "Equity", "Expense", "Asset", "UnrealizedPnl", "RealizedPnl" };
        var chart = chartValues.Select((id, index) => new LedgerAccountDefinition(id, 1, categories[index],
            index is 0 or 2 or 3 ? PostingSide.Debit : PostingSide.Credit, true, "")).Select(value => value with
            { ContentHash = FinancialCanonicalHash.Compute(value) }).ToList();
        var rules = FinancialBookPreparation.CreateDefaultPostingRules(chart).Select(value => value with
            { RuleId = Id("posting-rule/" + value.Kind),
                Debit = futuresCashPolicy == FuturesCashAccountingPolicy.IntradayEsVariationMargin && value.Kind == LedgerTransactionKind.RealizedPnl
                    ? new(chartIds.Cash, 1) : value.Debit, ContentHash = "" }).Select(value => value with { ContentHash = FinancialCanonicalHash.Compute(value) }).ToArray();
        var ledger = new LedgerConfigurationRequest { Action = LedgerConfigurationAction.CreateBook, BookId = bookId,
            Book = new() { PortfolioId = portfolioId, BookId = bookId, AccountingEntityId = Id("accounting-entity"), Currency = "USD", Environment = "Emulator",
                ExecutionAccountReference = accountAlias, AuthorityEpoch = includeMorningBear ? 1 : 0,
                SourceWatermark = "BacktestingBaseline:" + baselineIdentity.ToString("N"),
                Funds = [new() { FundId = fundId, CanSpend = false }] },
            Accounts = chart.ToArray(), Rules = rules, PeriodId = Id("initial-period"), PeriodStart = periodStart, PeriodEnd = periodEnd,
            Reason = "Create frozen ES/Daily Backtesting book" };
        return new(portfolio, policy, fund, allocation, envelope, assignments, ledger);
    }

    // Normal ES/Daily catalog explicitly supports V1/V2. Preserve the supplied
    // exact keys, but never mix versions, duplicate a strategy or admit another ID.
    internal static bool HasExactKnownDeploymentKeys(EsDailyStrategyKind[] kinds, CatalogKey[] keys)
        => keys.Length == kinds.Length && keys.Distinct().Count() == kinds.Length
            && keys.Select(key => key.Version).Distinct().Count() == 1
            && kinds.All(kind => keys.Count(key => EsDailyPolicyIds.IsExecutionDeployment(kind, key)) == 1);
}
