using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.Application.Shared;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

public sealed record ReplayApplicationSession(IServiceProvider Services, ReplayEsMarketDataOwner Market,
    EmulatorLedger Ledger, IEmulatorLedgerStore EmulatorStore, ReplayTimeProvider Clock, ReplayCausalBarrier Barrier, ReplayCausalWorkRegistry Work,
    ApplicationStartupStatus Startup, string ApiBaseUrl);

/// <summary>Concrete run lifecycle supplies frozen explicit execution inputs.
/// It controls admission only after genuine startup and financial preparation;
/// no technical probe defaults are accepted by the public worker entry.</summary>
public interface IReplayApplicationRun
{
    ReplayEsDataset? InitialDataset => null;
    bool SingleActorQualification => false;
    string WorkloadProfile => TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy.FullProfile;
    int StartupCausalReceiptLimit => 10_000;
    DateTimeOffset? IndicatorSeedAsOfUtc=>null;
    string? IndicatorSeedAvailabilityContract=>null;
    decimal InitialCapitalUsd { get; }
    string AccountAlias { get; }
    int PortfolioId { get; }
    int FundId { get; }
    EsDailyStopRiskPolicy StopRiskPolicy { get; }
    decimal CommissionPerContractSideUsd { get; }
    int SlippageTicks { get; }
    TimeSpan BrokerResponseLatency { get; }
    string FuturesCashPolicy { get; }
    decimal IntradayFuturesMarginPerContractUsd { get; }
    ReplayQuoteProjectionSettings? QuoteProjection => null;
    TimeSpan MaximumQuoteAge { get; }
    TimeSpan PhysicalLifetime { get; }
    CancellationToken StartupCancellation { get; }
    void VerifyControllerOwnership(string workspace);
    void ConfigureServices(IServiceCollection services, ReplayTimeProvider clock, ReplayCausalBarrier barrier);
    void ConfigureEffectiveWorkload(IServiceCollection services, Microsoft.Extensions.Configuration.IConfiguration configuration) { }
    void ConfigureEndpoints(WebApplication application);
    Task PrepareSourcesAsync(IServiceProvider services, ReplayTimeProvider clock, CancellationToken physicalCancellation);
    Task PrepareCapitalAsync(ReplayApplicationSession session, CancellationToken physicalCancellation);
    Task ReplayAndReconcileAsync(ReplayApplicationSession session, CancellationToken physicalCancellation);
}
