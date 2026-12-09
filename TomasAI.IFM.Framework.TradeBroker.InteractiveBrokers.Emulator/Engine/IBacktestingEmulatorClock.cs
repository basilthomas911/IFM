namespace TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

/// <summary>Explicit historical run identity; never permits a controlled clock in a Development ledger.</summary>
public interface IBacktestingEmulatorClock : IEmulatorClock
{
    Guid RunId { get; }
    long RunGeneration { get; }
    string IsolationScope { get; }
}
