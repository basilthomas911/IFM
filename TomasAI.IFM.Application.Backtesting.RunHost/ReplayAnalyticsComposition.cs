using Microsoft.Extensions.DependencyInjection.Extensions;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>The data-driven path uses ordinary analytics selection; historical technical probes retain their explicit restricted scope.</summary>
public static class ReplayAnalyticsComposition
{
    /// <summary>A minimum registration gate, not certification of the entire enabled workload graph.</summary>
    public static string[] RequiredTimerOwners(bool ordinaryAnalytics,TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy? workload=null) => ApplicationAnalyticsScope.RequiredLogicalTimerOwners
        .Concat(ordinaryAnalytics ? new[] {"MarketDataClientReceiver/Reconcile","SessionAnalyticsStartupService",
            "EmaRegimeWarmupService/Daily","EmaRegimeWarmupService/Weekly","EmaRegimeWarmupService/Monthly",
            "IronCondorAutomaticExitWorker","PositionEndOfDayRecoveryWorker","TradeFeedRecoveryStartupService",
            "FuturesRolloverPreparationHostedService","UsTreasuryRefreshHostedService",
            "FuturesMarketSessionAuthorityHostedService","HistoricalDailyAnalyticsInitializationService","RawFuturesEodCoalescer",
            "LivePipelineMonitor","MarketDataBackendHealthObserver"} : [])
        .Where(owner=>(workload??TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy.Full).RunsService(owner)).ToArray();

    public static IReadOnlyDictionary<string,string> InactiveServices(bool ordinaryAnalytics) => ordinaryAnalytics
        ? new Dictionary<string,string>(StringComparer.Ordinal)
        : ApplicationAnalyticsScope.InactiveServices.ToDictionary(pair=>pair.Key.Name,pair=>pair.Value);

    public static void Apply(IServiceCollection services, ReplayTimeProvider clock, bool ordinaryAnalytics)
    {
        services.RemoveAll<ApplicationAnalyticsScope>();
        services.RemoveAll<RequiredFuturesContractSet>();
        if (!ordinaryAnalytics) services.AddSingleton(ApplicationAnalyticsScope.ForEsDailyReplay(clock));
        services.AddSingleton(ordinaryAnalytics ? RequiredFuturesContractSet.EsAndVx : RequiredFuturesContractSet.ReplayEsDaily);
    }
}
