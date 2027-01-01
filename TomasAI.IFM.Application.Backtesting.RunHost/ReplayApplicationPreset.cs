using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.CaseData;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Backend-owned immutable settings selected by content hash. Constructor
/// parameters are required by the worker JSON reader, including explicit zeros.
/// The accepted Start supplies capital separately; no financial grant is embedded
/// here, avoiding a self-referential preset/request hash.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReplayApplicationPreset(int Version, ReplayLocalFile HistoricalManifest,
    ReplayPortfolioFinancialBaselineRecipe FinancialRecipe, string FinancialRecipeSha256, EsDailyStopRiskPolicy StopRiskPolicy,
    string FuturesCashPolicy, decimal IntradayFuturesMarginPerContractUsd,
    decimal CommissionPerContractSideUsd, int SlippageTicks, TimeSpan BrokerResponseLatency,
    TimeSpan MaximumQuoteAge, TimeSpan PhysicalLifetime, TimeSpan PhysicalStallBudget, TimeSpan SourceReadBudget, ReplayQuoteProjectionSettings? QuoteProjection = null,
    string? QualificationCase = null,ReplayLocalFile? PreparedHistoryFixture = null,HarnessCase? CaseData = null,
    ReplayLocalFile? ParameterImport = null, ReplayLocalFile? RegimeProfiles = null, ReplayLocalFile? AssessmentProfiles = null,
    ReplayLocalFile? CapabilityProfile = null,string? WorkloadProfile = null,HarnessResourceLimits? Resources=null,
    DateTimeOffset? IndicatorSeedAsOfUtc=null,string? IndicatorSeedAvailabilityContract=null);
