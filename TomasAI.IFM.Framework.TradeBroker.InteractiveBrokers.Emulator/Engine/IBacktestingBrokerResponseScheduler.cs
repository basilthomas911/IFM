namespace TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

/// <summary>A replay owner schedules future effects without retaining or waiting
/// on the current causal frame. The callback runs in its due logical frame.</summary>
public interface IBacktestingBrokerResponseScheduler : IBacktestingEmulatorClock
{
    void ScheduleBrokerResponse(Guid operationId, DateTime dueAtUtc, Action execute);
}
