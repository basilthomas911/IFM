namespace TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

/// <summary>Schedules approved order deadlines without retaining the placement frame.
/// The callback must execute under the actual admitted due frame.</summary>
public interface IBacktestingOrderExpiryScheduler : IBacktestingEmulatorClock
{
    void ScheduleOrderExpiry(Guid expiryId, DateTime dueAtUtc, Action execute);
}
