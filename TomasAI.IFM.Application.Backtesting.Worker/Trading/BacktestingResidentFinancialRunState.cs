using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Trade.Order.Broker.Realtime;
using TomasAI.IFM.Domain.BrokerAccount.Realtime;

namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

/// <summary>Run-owned state behind resident Paper, submission, scheduler and broker services.
/// Construction starts no actor, graph, broker subscription or financial operation.</summary>
public sealed class BacktestingResidentFinancialRunState : IResidentReplaySchedulerRunState, IBacktestingResidentEmulatorRunState
{
    readonly object sync = new();
    EsDailyExecutionActorRunState? actor;
    bool actorBound, actorReleased;

    public BacktestingResidentFinancialRunState(ReplayBusinessScheduler scheduler,
        EsDailyPaperOwner.RunContext paper, BacktestingResidentEmulatorState emulator)
    {
        ArgumentNullException.ThrowIfNull(scheduler); ArgumentNullException.ThrowIfNull(paper);
        ArgumentNullException.ThrowIfNull(emulator);
        if (!ReferenceEquals(scheduler, paper.Replay.Scheduler) || !ReferenceEquals(scheduler.BusinessClock, paper.Clock) ||
            paper.Broker.Environment != BrokerEnvironment.Emulator || paper.Broker.AccountAlias != emulator.Ledger.AccountAlias ||
            paper.Replay.Account != paper.Broker.AccountAlias)
            throw new InvalidDataException("BACKTEST.RESIDENT.FINANCIAL_RUN_BINDING_MISMATCH");
        Scheduler = scheduler; Paper = paper; Emulator = emulator;
        BrokerOrders = new(paper.Replay.RunId, paper.Broker); BrokerAccount = new(paper.Replay.RunId, paper.Broker);
    }
    public ReplayBusinessScheduler Scheduler { get; }
    public EsDailyPaperOwner.RunContext Paper { get; }
    public BacktestingResidentEmulatorState Emulator { get; }
    public BrokerOrderObservationBridge.RunState BrokerOrders { get; }
    public BrokerAccountObservationBridge.RunState BrokerAccount { get; }
    public EsDailyExecutionActorRunState? ActorRunState { get { lock (sync) return actor; } }

    internal void RequireOwner(ResidentReplayRunContext context)
    {
        if (!ReferenceEquals(context.Clock, Paper.Clock) || !ReferenceEquals(context.Clock, Scheduler.BusinessClock) ||
            Paper.Replay.RunId != context.RunId)
            throw new InvalidDataException("BACKTEST.RESIDENT.FINANCIAL_CONTEXT_OWNER_MISMATCH");
        Emulator.RequireOwner(context);
    }
    internal EsDailyExecutionActorRunState RequireActor()
    {
        lock (sync)
            return actor ?? throw new InvalidOperationException("BACKTEST.RESIDENT.EXECUTION_RUN_NOT_BOUND");
    }
    internal void BindActor(ResidentReplayRunContext context, EsDailyExecutionActorRunState value)
    {
        ArgumentNullException.ThrowIfNull(value); RequireOwner(context);
        if (!ReferenceEquals(value.BusinessClock, context.Clock) || value.AccountAlias != Paper.Broker.AccountAlias || value.IsRetired)
            throw new InvalidDataException("BACKTEST.RESIDENT.EXECUTION_RUN_OWNER_MISMATCH");
        lock (sync)
        {
            if (actorBound || actorReleased) throw new InvalidOperationException("BACKTEST.RESIDENT.EXECUTION_RUN_BIND_IS_ONE_SHOT");
            actor = value; actorBound = true;
        }
    }
    internal void ReleaseActor(EsDailyExecutionActorRunState value)
    {
        ArgumentNullException.ThrowIfNull(value);
        lock (sync)
        {
            if (!actorBound || actorReleased || !ReferenceEquals(actor, value))
                throw new InvalidOperationException("BACKTEST.RESIDENT.EXECUTION_RUN_RELEASE_MISMATCH");
            actor = null; actorReleased = true;
        }
    }
}
