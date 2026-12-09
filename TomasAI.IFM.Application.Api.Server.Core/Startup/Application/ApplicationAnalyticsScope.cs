using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Shared.Time;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Application.Api.Server.Core.HostedServices;
using TomasAI.IFM.Application.Api.Server.Core.Actors.Recovery;
using TomasAI.IFM.Domain.Trade.Futures.Position.Realtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Runtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesTradeSessionBarSignal.Realtime.Actor;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.Application;

/// <summary>Explicit workload selection for the ES/Daily replay worker. Omission
/// retains the complete Development workload; it is not a health-warning filter.</summary>
public sealed class ApplicationAnalyticsScope
{
    readonly TimeProvider clock;
    ApplicationAnalyticsScope(TimeProvider clock) => this.clock = clock;
    public IReadOnlyList<TimeFrameType> Horizons { get; } = Array.AsReadOnly(new[] { TimeFrameType.Daily });
    public IReadOnlyList<TimeFrameType> StoredFrames { get; } = Array.AsReadOnly(new[]
        { TimeFrameType.FiveMinutes, TimeFrameType.FifteenMinutes, TimeFrameType.OneHour, TimeFrameType.FourHours });
    public bool IncludesDailyBars => false;
    public bool IncludesVx => false;
    public TimeFrameType RegimeFrame => TimeFrameType.FiveMinutes;
    // The three ES/Daily policies use their published ES/Daily bundle and
    // frozen EMA-at-DC inputs, not the legacy RegimeDiscovery workflow bundle.
    public bool UsesRegimeDiscoveryPipeline => false;
    static readonly HashSet<string> InitializationServices = new(StringComparer.Ordinal)
    {
        "ReplayMarketDataStartupService",
        "MarketOutlookUpdateProcessor", "LatestMarketOutlookSnapshotPublisher", "MarketOutlookConsolePublisher"
    };
    // One typed roster owns both service selection and the actual logical
    // registration readiness gate. Every selected timer must register; an
    // inactive feature must not acquire a fake schedule to satisfy readiness.
    public static IReadOnlyList<Type> RequiredLogicalTimerServices { get; } = Array.AsReadOnly(new[]
    {
        typeof(IndicatorHealthMonitor), typeof(TradeRealtimeCacheExpiryService),
        typeof(PortfolioDecisionStatePreparationService), typeof(WorkflowRuntimeRecoveryService),
        typeof(IntrinsicTimeSignalQueueRecoveryService), typeof(DailyFuturesFlattenService),
        typeof(StrategyExecutionHandoffRecoveryService),
        typeof(WorkflowPublicationRecoveryService)
    });
    public static IReadOnlyList<Type> RequiredLogicalTimerActors { get; } =
        Array.AsReadOnly(new[] { typeof(FuturesTradeSessionBarSignalRealtimeActor),
            typeof(TomasAI.IFM.Domain.MarketData.Analytics.FuturesTdiSignal.Realtime.Actor.FuturesTdiSignalRealtimeActor) });
    public static IReadOnlyList<string> RequiredLogicalTimerOwners { get; } =
        Array.AsReadOnly(RequiredLogicalTimerServices.Concat(RequiredLogicalTimerActors).Select(type => type.Name).ToArray());
    static readonly HashSet<string> BusinessServices = new(RequiredLogicalTimerServices.Select(type => type.Name).Concat(new[]
        { "EsDailyNativeIntake", "MarketDataBackendHealthObserver" }), StringComparer.Ordinal);
    public static IReadOnlyDictionary<Type, string> InactiveServices { get; } =
        new System.Collections.ObjectModel.ReadOnlyDictionary<Type, string>(new Dictionary<Type, string>
        {
            [typeof(RealtimePublicationRecoveryService)] = "File replay has no unpausable live Stage3 source. File/transport failures fail their causal frame; live dataset resets are not enabled.",
            [typeof(WorkflowInputPreparationService)] = "The pinned ES/Daily session owns frozen preparation and published policy inputs. Legacy Daily/Weekly/Monthly RD workflow input preparation is not selected."
        });
    public static string? InactiveServiceReason(Type type) => InactiveServices.GetValueOrDefault(type);
    public bool Initializes(Type type) => InitializationServices.Contains(type.Name);
    public bool Runs(Type type) => Initializes(type) || BusinessServices.Contains(type.Name);
    public IReadOnlyCollection<string> PreparationReadActors { get; } = Array.AsReadOnly(new[] { GetEsDailySessionQuery.Actor });
    public IReadOnlyDictionary<string, IReadOnlyCollection<string>> PreparationCommands { get; } =
        new System.Collections.ObjectModel.ReadOnlyDictionary<string, IReadOnlyCollection<string>>(
            new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.Ordinal)
            {
                [AcceptEsDailyHistorySessionCommand.Actor] = Array.AsReadOnly(new[]
                    { AcceptEsDailyHistorySessionCommand.Verb, CalculateEsDailyGuardCommand.Verb }),
                [ActivateEsDailySessionCommand.Actor] = Array.AsReadOnly(new[]
                    { ImportEsDailyArchiveSessionCommand.Verb, ActivateEsDailySessionCommand.Verb }),
                [BeginEsDailyDeploymentCommand.Actor] = Array.AsReadOnly(new[]
                    { BeginEsDailyDeploymentCommand.Verb, AdvanceEsDailyDeploymentCommand.Verb, ResumeEsDailyDeploymentCommand.Verb })
            });

    public static ApplicationAnalyticsScope ForEsDailyReplay(TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        if (clock is not IMessageFrameClockIdentity { RunId: not null, Generation: not null } identity
            || !identity.ClockDomainId.StartsWith("backtesting/", StringComparison.Ordinal))
            throw new InvalidOperationException("ES/Daily workload selection requires the explicit Backtesting frame clock.");
        return new(clock);
    }
    public void RequireClock(TimeProvider expected)
    {
        if (!ReferenceEquals(clock, expected)) throw new InvalidOperationException("BACKTEST.ANALYTICS.CLOCK_OWNER_MISMATCH");
    }
}
