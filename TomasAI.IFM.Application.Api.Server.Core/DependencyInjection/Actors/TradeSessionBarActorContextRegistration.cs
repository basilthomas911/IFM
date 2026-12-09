using Microsoft.Extensions.Logging;
using SimpleInjector;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesTradeSessionBarSignal.Realtime.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesTradeSessionBarSignal.Realtime.Model;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Time;

namespace TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;

/// <summary>Composes optional replay scheduling at the owning host boundary.
/// SimpleInjector does not apply optional constructor parameter defaults.</summary>
public static class TradeSessionBarActorContextRegistration
{
    /// <summary>Registers one normal bar context; only an explicit frame clock
    /// requires the run's real scheduler, which remains owned by the replay host.</summary>
    public static void Register(Container actors, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(actors); ArgumentNullException.ThrowIfNull(clock);
        actors.RegisterSingleton<IRealtimeActorContext<FuturesTradeSessionBarSignalRealtimeActor>>(() =>
            new FuturesTradeSessionBarSignalRealtimeContext(
                actors.GetInstance<IActorSupervisor>(), actors.GetInstance<FuturesTradeSessionBarAccumulatorRegistry>(), clock,
                actors.GetInstance<ILogger<FuturesTradeSessionBarSignalRealtimeActor>>(),
                clock is IMessageFrameClockIdentity ? actors.GetInstance<IReplayBusinessScheduler>() : null));
        actors.RegisterSingleton<IEventActorContext<FuturesTradeSessionBarSignalRealtimeActor>>(() =>
            actors.GetInstance<IRealtimeActorContext<FuturesTradeSessionBarSignalRealtimeActor>>());
    }
}
