using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.BrokerAccount;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.OrderExecution;

namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

/// <summary>The resident composition can keep a composite Run state implementing this port.</summary>
public interface IBacktestingResidentEmulatorRunState
{
    BacktestingResidentEmulatorState Emulator { get; }
}

/// <summary>Mutable emulator state owned by one Run, not by a resident broker service.
/// The existing engine and its durability/ownership checks are used without resetting a ledger.</summary>
public sealed class BacktestingResidentEmulatorState : IBacktestingResidentEmulatorRunState
{
    public BacktestingResidentEmulatorState(BacktestingEmulatorClock clock, EmulatorLedger ledger,
        ITradeBroker? broker = null)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(ledger);
        ledger.VerifyBacktestingClock(clock);
        if (broker is not null && broker.AccountAlias != ledger.AccountAlias)
            throw new InvalidDataException("BACKTEST.RESIDENT.BROKER_ACCOUNT_STATE_MISMATCH");
        Clock = clock;
        Ledger = ledger;
        Orders = new EmulatedOrderExecutionBroker(ledger);
        Account = new EmulatedBrokerAccount(ledger);
        Broker = broker;
    }

    public BacktestingEmulatorClock Clock { get; }
    public EmulatorLedger Ledger { get; }
    public IFrameworkOrderExecutionBroker Orders { get; }
    public IFrameworkBrokerAccount Account { get; }
    public ITradeBroker? Broker { get; }
    BacktestingResidentEmulatorState IBacktestingResidentEmulatorRunState.Emulator => this;

    internal void RequireOwner(ResidentReplayRunContext context)
    {
        Clock.RequireClock(context.Clock);
        if (context.Clock.Identity.RunId != Clock.RunId || context.Clock.Identity.Generation != Clock.RunGeneration)
            throw new InvalidDataException("BACKTEST.RESIDENT.BROKER_RUN_STATE_MISMATCH");
    }
}
