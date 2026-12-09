using Microsoft.Extensions.Logging;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesTradeSessionBarSignal.Realtime.Model;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Extensions;

namespace TomasAI.IFM.Domain.MarketData.Analytics.FuturesTradeSessionBarSignal.Realtime.Actor;

/// <summary>Defines readonly services required by the trade-session bar signal Realtime actor.</summary>
public interface IFuturesTradeSessionBarSignalRealtimeContext
    : IRealtimeActorContext<FuturesTradeSessionBarSignalRealtimeActor>
{
    /// <summary>Gets the actor supervisor.</summary>
    IActorSupervisor Supervisor { get; }
    /// <summary>Gets the actor-centric model that builds ephemeral open bars.</summary>
    FuturesTradeSessionBarAccumulatorRegistry Accumulators { get; }
    /// <summary>Gets the server clock.</summary>
    TimeProvider TimeProvider { get; }
    /// <summary>Joined logical callbacks for an explicitly replay-bound clock.</summary>
    IReplayBusinessScheduler? ReplayScheduler => null;
    /// <summary>Gets the typed logger.</summary>
    ILogger<FuturesTradeSessionBarSignalRealtimeActor> Logger { get; }
}
