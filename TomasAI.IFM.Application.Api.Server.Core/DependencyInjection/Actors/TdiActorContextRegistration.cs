using Microsoft.Extensions.Logging;
using SimpleInjector;
using TomasAI.IFM.Application.EventProjector.Realtime.Contracts;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesTdiSignal.Realtime;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesTdiSignal.Realtime.Actor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Time;

namespace TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;

/// <summary>Composes the TDI actor with the same host-owned clock, receipts and optional replay scheduler.</summary>
public static class TdiActorContextRegistration
{
    /// <summary>Registers one actor context without requiring replay-only services in Development.</summary>
    public static void Register(Container actors, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(actors); ArgumentNullException.ThrowIfNull(clock);
        actors.RegisterSingleton<IRealtimeActorContext<FuturesTdiSignalRealtimeActor>>(() =>
            new FuturesTdiSignalRealtimeContext(actors.GetInstance<IActorSupervisor>(),
                actors.GetInstance<IRealtimeProjector<FuturesTdiSignalRealtimeActor>>(), actors.GetInstance<IDbContextFactory>(),
                actors.GetInstance<ILogger<FuturesTdiSignalRealtimeActor>>(), actors.GetInstance<FuturesTdiResultReceipts>(), clock,
                clock is IMessageFrameClockIdentity ? actors.GetInstance<IReplayBusinessScheduler>() : null));
        actors.RegisterSingleton<IEventActorContext<FuturesTdiSignalRealtimeActor>>(() =>
            actors.GetInstance<IRealtimeActorContext<FuturesTdiSignalRealtimeActor>>());
    }
}
