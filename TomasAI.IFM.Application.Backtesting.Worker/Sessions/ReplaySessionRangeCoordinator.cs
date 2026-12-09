using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;

namespace TomasAI.IFM.Application.Backtesting.Worker.Sessions;

/// <summary>One continuous causal/financial lifetime. Session close at the exact
/// final boundary is admitted; unrelated future timers are not. Only terminal
/// EOF/Stop/failure fences the shared barrier. It does not reset financial state.</summary>
public sealed class ReplaySessionRangeCoordinator
{
    readonly ReplaySessionPlanPreflightReceipt preflight;
    readonly ReplayTimeProvider clock;
    readonly ReplayCausalBarrier barrier;
    readonly ReplayCausalWorkRegistry registry;
    readonly IReplaySessionRangeBackend backend;
    readonly IMarketSessionCalendar calendar;
    readonly TimeSpan budget;
    readonly ReplayStageTimings? stageTimings;
    readonly List<ReplaySessionCloseReceipt> closed = [];
    int started;
    long frameSequence, marketFrames, timerFrames;
    ReplaySessionSlice? current;
    bool opened;

    public ReplaySessionRangeCoordinator(ReplaySessionPlanPreflightReceipt preflight, ReplayTimeProvider clock,
        ReplayCausalBarrier barrier, ReplayCausalWorkRegistry registry, IReplaySessionRangeBackend backend,
        IMarketSessionCalendar calendar, TimeSpan physicalStallBudget, ReplayStageTimings? stageTimings = null)
    {
        this.stageTimings=stageTimings;
        this.preflight=preflight??throw new ArgumentNullException(nameof(preflight));
        this.clock=clock??throw new ArgumentNullException(nameof(clock));this.barrier=barrier??throw new ArgumentNullException(nameof(barrier));
        this.registry=registry??throw new ArgumentNullException(nameof(registry));this.backend=backend??throw new ArgumentNullException(nameof(backend));
        this.calendar=calendar??throw new ArgumentNullException(nameof(calendar));budget=physicalStallBudget;
        registry.RequireBinding(clock,barrier);
        if (clock.Identity!=preflight.FrozenPlan.Identity || !ReferenceEquals(backend.BusinessClock,clock)
            || clock.GetUtcNow()!=preflight.FrozenPlan.Sessions[0].Market.BusinessStartUtc)
            throw new InvalidOperationException("BACKTEST.SESSION_RANGE.RUN_CLOCK_FENCED");
        if (budget<=TimeSpan.Zero||budget>TimeSpan.FromMinutes(10))throw new ArgumentOutOfRangeException(nameof(physicalStallBudget));
    }
    public async Task<ReplaySessionRangeCompletion> RunAsync(IAsyncEnumerable<ReplaySessionRuntimeInput> source,
        CancellationToken physicalCancellation, CancellationToken stopAdmission=default)
    {
        ArgumentNullException.ThrowIfNull(source);
        if(Interlocked.Exchange(ref started,1)!=0)throw new InvalidOperationException("BACKTEST.SESSION_RANGE.ALREADY_STARTED");
        // Clock/barrier are already bootstrapped. Derive the next root from the
        // actual drained clock; never invent a frame counter or new generation.
        frameSequence=barrier.QuiescentFrameSequence(clock.Identity);
        var end=preflight.FrozenPlan.Sessions[^1].Market.BusinessExclusiveEndUtc;
        using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(physicalCancellation,stopAdmission);
        var input=source.GetAsyncEnumerator(lifetime.Token);Task<bool>? move=null;
        Exception? failure=null;
        try
        {
            var hasInput=await MoveAsync().ConfigureAwait(false);DateTimeOffset? previous=null;
            while(!stopAdmission.IsCancellationRequested)
            {
                physicalCancellation.ThrowIfCancellationRequested();
                var item=hasInput?input.Current:null;var at=item?.AvailableAtUtc;var timer=clock.NextTimerUtc;
                if(at<clock.GetUtcNow()||at<previous||at>end)throw new InvalidDataException("BACKTEST.SESSION_RANGE.CLOCK_OR_SOURCE_ORDER_CHANGED");
                // Normal close must join a same-instant business cutoff before
                // finalizing EOD. Begin/Open precede same-instant business timers.
                var inputFirst=at is not null&&(timer is null||at<timer||at==timer&&item!.Boundary!=ReplaySessionBoundary.Close);
                var next=inputFirst?at:timer;
                if(next is null||next>end||next==end&&!inputFirst&&item?.Boundary!=ReplaySessionBoundary.Close)break;
                await Bounded(DrainAsync,physicalCancellation).ConfigureAwait(false);
                clock.AdvanceClockTo(next.Value);
                await Bounded(token=>backend.AcknowledgeNativeClockAsync(token).AsTask(),physicalCancellation).ConfigureAwait(false);
                var frame=barrier.BeginFrame(clock.Identity,++frameSequence);
                await Bounded(async token=>
                {
                    using(registry.EnterRoot(frame))
                    {
                        if(backend is IReplayProjectionBoundary projection&&(!inputFirst||item!.Boundary is not null))
                            await projection.FlushProjectionAsync(frame,token).ConfigureAwait(false);
                        if(inputFirst)
                        {
                            using var timing=stageTimings?.Begin(ReplayStage.RawDispatch)??default;
                            await DispatchAsync(item!,frame,token).ConfigureAwait(false);timing.Succeed();
                        }
                        else
                        {
                            using var timing=stageTimings?.Begin(ReplayStage.TimerDispatch)??default;
                            await backend.DispatchTimersAsync(frame,token).ConfigureAwait(false);timerFrames++;timing.Succeed();
                        }
                    }
                    frame.CompleteAfterDurableEffectsRegistered();await DrainAsync(token).ConfigureAwait(false);
                },physicalCancellation).ConfigureAwait(false);
                if(!inputFirst&&clock.NextTimerUtc<=next)throw new InvalidOperationException("BACKTEST.SESSION_RANGE.DUE_TIMER_NOT_DISPATCHED");
                if(inputFirst){previous=at;hasInput=await MoveAsync().ConfigureAwait(false);}
            }
            if(backend is IReplayProjectionBoundary {HasPendingProjection:true} finalProjection)
            {
                var terminal=barrier.BeginFrame(clock.Identity,++frameSequence);
                await Bounded(async token=>
                {
                    using(registry.EnterRoot(terminal))await finalProjection.FlushProjectionAsync(terminal,token).ConfigureAwait(false);
                    terminal.CompleteAfterDurableEffectsRegistered();
                    await DrainAsync(token).ConfigureAwait(false);
                    if(finalProjection.HasPendingProjection)throw new InvalidOperationException("REPLAY.PROJECTION_DRAIN_INCOMPLETE");
                },physicalCancellation).ConfigureAwait(false);
            }
            await Bounded(DrainAsync,physicalCancellation).ConfigureAwait(false);
            await Bounded(token=>backend.AcknowledgeNativeClockAsync(token).AsTask(),physicalCancellation).ConfigureAwait(false);
            if(!stopAdmission.IsCancellationRequested)
            {
                if(hasInput)throw new InvalidDataException("BACKTEST.SESSION_RANGE.UNCONSUMED_SESSION_BOUNDARY");
                var final=preflight.FrozenPlan.Sessions[^1];
                if(current?.Sequence!=final.Sequence||!opened||final.Market.BusinessExclusiveEndUtc==final.ExchangeSession.EndUtc&&closed.Count!=preflight.FrozenPlan.Sessions.Count)
                    throw new InvalidDataException("BACKTEST.SESSION_RANGE.COMPLETE_LIFECYCLE_REQUIRED");
                clock.AdvanceClockTo(end);await Bounded(token=>backend.AcknowledgeNativeClockAsync(token).AsTask(),physicalCancellation).ConfigureAwait(false);
            }
            return new(marketFrames,timerFrames,clock.GetUtcNow(),stopAdmission.IsCancellationRequested,Array.AsReadOnly(closed.ToArray()));
        }
        catch(Exception error){failure=error;throw;}
        finally
        {
            barrier.Fence();
            try
            {
                await lifetime.CancelAsync().WaitAsync(budget,TimeProvider.System,CancellationToken.None).ConfigureAwait(false);
                if(move is not null){try{await move.WaitAsync(budget,TimeProvider.System,CancellationToken.None).ConfigureAwait(false);}catch when(move.IsCompleted){_=move.Exception;}}
                await input.DisposeAsync().AsTask().WaitAsync(budget,TimeProvider.System,CancellationToken.None).ConfigureAwait(false);
            }
            catch(Exception cleanup)when(failure is not null){throw new AggregateException("Session range failed and actual source cleanup also failed.",failure,cleanup);}
        }
        async Task<bool> MoveAsync()
        {
            if(stopAdmission.IsCancellationRequested)return false;
            try
            {
                using var timing=stageTimings?.Begin(ReplayStage.SourceRead)??default;
                move=input.MoveNextAsync().AsTask();var result=false;
                await Bounded(async token=>result=await move.WaitAsync(token).ConfigureAwait(false),lifetime.Token).ConfigureAwait(false);
                move=null;timing.Succeed();return result;
            }
            catch(OperationCanceledException)when(stopAdmission.IsCancellationRequested&&!physicalCancellation.IsCancellationRequested){return false;}
        }
    }
    async ValueTask DispatchAsync(ReplaySessionRuntimeInput item,ReplayCausalBarrier.Work frame,CancellationToken token)
    {
        var expected=preflight.FrozenPlan.Sessions.ElementAtOrDefault(checked((int)item.Session.Sequence-1));
        if(expected is null||item.Session!=expected||item.AvailableAtUtc!=clock.GetUtcNow()||(item.Boundary is null)==(item.Market is null))
            throw new InvalidDataException("BACKTEST.SESSION_RANGE.FROZEN_SESSION_CHANGED");
        if(item.Boundary==ReplaySessionBoundary.Begin)
        {
            if(current is not null&&closed.Count!=current.Sequence||item.Session.Sequence!=(current?.Sequence??0)+1)
                throw new InvalidOperationException("BACKTEST.SESSION_RANGE.PREVIOUS_CLOSE_NOT_COMMITTED");
            var expectedAt=item.Session.Sequence==1?item.Session.Market.BusinessStartUtc:item.Session.Market.InitialHistoryStartUtc;
            if(clock.GetUtcNow()!=expectedAt)throw new InvalidOperationException("BACKTEST.SESSION_RANGE.BEGIN_BOUNDARY_CHANGED");
            await backend.BeginAsync(item.Session,closed.LastOrDefault(),frame,token).ConfigureAwait(false);
            current=item.Session;opened=false;return;
        }
        if(current?.SessionEpoch!=item.Session.SessionEpoch)throw new InvalidOperationException("BACKTEST.SESSION_RANGE.SESSION_EPOCH_FENCED");
        if(item.Boundary==ReplaySessionBoundary.Open)
        {
            if(opened||clock.GetUtcNow()!=item.Session.Market.BusinessStartUtc)throw new InvalidOperationException("BACKTEST.SESSION_RANGE.OPEN_BOUNDARY_CHANGED");
            var ready=await backend.OpenAsync(item.Session,Array.AsReadOnly(closed.ToArray()),frame,token).ConfigureAwait(false);
            if(ready.Identity!=clock.Identity||ready.SessionEpoch!=item.Session.SessionEpoch||ready.ValueDate!=item.Session.Market.ValueDate
                ||!ready.FeedReady||!ready.IndicatorSeedsReady||!ready.CompletePolicyBundleActive)
                throw new InvalidOperationException("BACKTEST.SESSION_RANGE.ACTUAL_SESSION_READINESS_REQUIRED");
            opened=true;return;
        }
        if(item.Boundary==ReplaySessionBoundary.Close)
        {
            if(!opened||closed.Count>=item.Session.Sequence||clock.GetUtcNow()!=item.Session.ExchangeSession.EndUtc)
                throw new InvalidOperationException("BACKTEST.SESSION_RANGE.CLOSE_BOUNDARY_CHANGED");
            var receipt=await backend.CloseAsync(item.Session,frame,token).ConfigureAwait(false);
            var next=item.Session.Market.ValueDate.AddDays(1);while(!calendar.IsTradingDate(next))next=next.AddDays(1);
            if(receipt.Identity!=clock.Identity||receipt.SessionEpoch!=item.Session.SessionEpoch||receipt.ValueDate!=item.Session.Market.ValueDate
                ||receipt.CommittedNextValueDate!=next||receipt.CloseOperationId==Guid.Empty||receipt.CompletedHistoryEvidenceSha256 is not{Length:64} hash||!hash.All(char.IsAsciiHexDigitLower))
                throw new InvalidOperationException("BACKTEST.SESSION_RANGE.DURABLE_EOD_HISTORY_AND_FINAL_VALUE_DATE_REQUIRED");
            closed.Add(receipt);return;
        }
        if(item.Market is not{} market||closed.Count>=item.Session.Sequence
            ||ReplayInputMerge.ClockInstant(market.AvailabilityNs)!=item.AvailableAtUtc)
            throw new InvalidDataException("BACKTEST.SESSION_RANGE.MARKET_FRAME_FENCED");
        await backend.DispatchMarketAsync(item.Session,market,!opened,frame,token).ConfigureAwait(false);marketFrames++;
    }
    async Task DrainAsync(CancellationToken token)
    {
        using var timing=stageTimings?.Begin(ReplayStage.CausalDrain)??default;
        await ReplayCausalWaitTimings.ObserveAsync(barrier.WaitForQuiescenceAsync(token),registry,stageTimings,clock.Identity).ConfigureAwait(false);timing.Succeed();
    }
    async Task Bounded(Func<CancellationToken,Task> operation,CancellationToken token)
    {
        using var deadline=new CancellationTokenSource(budget,TimeProvider.System);
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(token,deadline.Token);
        try{await operation(linked.Token).WaitAsync(linked.Token).ConfigureAwait(false);}
        catch(OperationCanceledException error)when(!token.IsCancellationRequested&&deadline.IsCancellationRequested)
        {throw new TimeoutException("BACKTEST.SESSION_RANGE.PHYSICAL_PROGRESS_STALLED",error);}
    }
}
