using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

/// <summary>Actual initialized owners for a prepared RAM source. This has no native
/// epoch, journal writer, source actor or original-source readback dependency.
/// AwaitCurrentMaterialBoundaryAsync joins only finite currently admitted material work
/// (and due finite scheduler work), returning completed when none exists. It must never
/// wait for future fills/quotes, global decision audit or query financial SQL per ordinary row.</summary>
public sealed record BacktestingPreparedRamFinancialSourceResources(
    ReplayTimeProvider Clock, ReplayCausalBarrier Barrier, ReplayCausalWorkRegistry Work,
    BacktestingEmulatorClock EmulatorClock, EmulatorLedger Ledger, ReplayContractBinding Instrument,
    EsDailyPaperOwner Paper, ITradeBroker Broker, BacktestingBrokerObservationContext Observations,
    EsDailyRamSource Source, EsDailyReplayExecutionBinding ReplayBinding, ReplayBusinessScheduler Scheduler, Action MaterialChanged,
    Func<CancellationToken,ValueTask>? AwaitCurrentMaterialBoundaryAsync = null)
{
    // Exact run-owned session boundary; absent means idle coalescing is not authorized.
    public DateTimeOffset? IdleCoalescingBoundaryUtc {get;init;}
}
