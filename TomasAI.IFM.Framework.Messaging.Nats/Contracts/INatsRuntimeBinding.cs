namespace TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;

/// <summary>Optional explicit host composition carried by scoped transport options.
/// Producers/consumers borrow these services; they never dispose the shared owner.
/// Credentials remain private to the connection manager, separate from URLs.</summary>
public interface INatsRuntimeBinding
{
    NatsConnectionManager ConnectionManager { get; }
    TimeProvider BusinessClock { get; }
    TomasAI.IFM.Shared.EventModelActor.Contracts.IReplayCausalMessageTracker? ReplayWork => null;
}
