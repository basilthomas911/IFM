using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Trade.Order.Broker.Realtime;
using TomasAI.IFM.Domain.BrokerAccount.Realtime;

namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

/// <summary>One application accessor for normal Paper and physical single-actor services.
/// Original Run identity is explicit; UI selection never supplies a fallback.</summary>
public sealed class BacktestingResidentFinancialRunAccessor(ResidentReplayRunRouter router)
    : IEsDailyPaperRunContextAccessor, IEsDailyExecutionActorRunBinding,
      IBrokerOrderObservationRunAccessor, IBrokerAccountObservationRunAccessor
{
    readonly ResidentReplayRunRouter router = router ?? throw new ArgumentNullException(nameof(router));
    public BacktestingResidentFinancialRunState RequireCurrent()
    {
        var context = router.RequireCurrent();
        var state = context.RequireState<BacktestingResidentFinancialRunState>(); state.RequireOwner(context); return state;
    }
    EsDailyPaperOwner.RunContext IEsDailyPaperRunContextAccessor.RequireCurrent() => RequireCurrent().Paper;
    EsDailyExecutionActorRunState IEsDailyExecutionActorRunAccessor.RequireCurrent() => RequireCurrent().RequireActor();
    BrokerOrderObservationBridge.RunState IBrokerOrderObservationRunAccessor.RequireCurrent() => RequireCurrent().BrokerOrders;
    BrokerAccountObservationBridge.RunState IBrokerAccountObservationRunAccessor.RequireCurrent() => RequireCurrent().BrokerAccount;
    IEsDailyPaperRunContextLease IEsDailyPaperRunContextAccessor.CaptureCurrent()
    {
        _ = RequireCurrent(); return new Lease(router.CaptureCurrent());
    }
    IEsDailyExecutionActorRunLease IEsDailyExecutionActorRunAccessor.CaptureCurrent()
    {
        _ = RequireCurrent().RequireActor(); return new Lease(router.CaptureCurrent());
    }
    IBrokerOrderObservationRunLease IBrokerOrderObservationRunAccessor.CaptureCurrent()
    {
        _ = RequireCurrent(); return new Lease(router.CaptureCurrent());
    }
    IBrokerAccountObservationRunLease IBrokerAccountObservationRunAccessor.CaptureCurrent()
    {
        _ = RequireCurrent(); return new Lease(router.CaptureCurrent());
    }
    public void BindCurrent(EsDailyExecutionActorRunState state)
    {
        var context = router.RequireCurrent(); var financial = RequireCurrent(); financial.BindActor(context, state);
    }
    public void ReleaseCurrent(EsDailyExecutionActorRunState state) => RequireCurrent().ReleaseActor(state);

    sealed class Lease(ResidentReplayRunRouter.CapturedRun capture) : IEsDailyPaperRunContextLease, IEsDailyExecutionActorRunLease,
        IBrokerOrderObservationRunLease, IBrokerAccountObservationRunLease
    {
        int disposed;
        BacktestingResidentFinancialRunState State
        {
            get
            {
                ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
                var state = capture.Context.RequireState<BacktestingResidentFinancialRunState>();
                state.RequireOwner(capture.Context); return state;
            }
        }
        public EsDailyPaperOwner.RunContext Context => State.Paper;
        BrokerOrderObservationBridge.RunState IBrokerOrderObservationRunLease.State => State.BrokerOrders;
        BrokerAccountObservationBridge.RunState IBrokerAccountObservationRunLease.State => State.BrokerAccount;
        public IDisposable Enter()
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this); return capture.Enter();
        }
        public void Dispose() { if (Interlocked.Exchange(ref disposed, 1) == 0) capture.Dispose(); }
    }
}
