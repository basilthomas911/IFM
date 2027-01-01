using TomasAI.IFM.Application.Backtesting.CaseScheduling;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace TomasAI.IFM.Application.Backtesting.Replay;

/// <summary>Worker adapters must register durable child work before returning; future waits must yield.</summary>
public interface IReplayFrameDispatcher<T>
{
    ValueTask AcknowledgeNativeClockAsync(ReplayGeneration generation, DateTimeOffset instant, CancellationToken physicalCancellation);
    ValueTask DispatchInputAsync(ReplayScheduledInput<T> input, ReplayCausalBarrier.Work frame, CancellationToken physicalCancellation);
    ValueTask DispatchDueTimersAsync(ReplayTimeProvider clock, ReplayCausalBarrier.Work frame, CancellationToken physicalCancellation);
}

public sealed record ReplayCompletion(long InputFrames, long TimerFrames, DateTimeOffset EndedAtUtc, bool Stopped = false);

/// <summary>
/// Single-use scheduler. The physical stall deadline bounds IO and unfinished causal
/// work even when logical time is frozen. EOF never invents a closing market quote.
/// </summary>
public sealed class ReplayCoordinator<T>(ReplayGeneration generation, ReplayTimeProvider clock,
    ReplayCausalBarrier barrier, IReplayFrameDispatcher<T> dispatcher, TimeSpan physicalStallBudget,
    IReplayPendingWorkDiagnostics? pendingDiagnostics = null, ReplayStageTimings? stageTimings = null)
{
    int started;
    Task<bool>? pendingInputMove;

    public async Task<ReplayCompletion> RunAsync(IAsyncEnumerable<ReplayScheduledInput<T>> orderedInputs,
        DateTimeOffset exclusiveEndUtc, CancellationToken physicalCancellation, CancellationToken stopAdmission = default)
    {
        ArgumentNullException.ThrowIfNull(orderedInputs);
        if (generation != barrier.Identity || generation != clock.Identity) throw new InvalidOperationException("REPLAY.GENERATION_FENCED");
        if (physicalStallBudget <= TimeSpan.Zero || physicalStallBudget > TimeSpan.FromMinutes(10))
            throw new ArgumentOutOfRangeException(nameof(physicalStallBudget));
        if (exclusiveEndUtc.Offset != TimeSpan.Zero || exclusiveEndUtc < clock.GetUtcNow())
            throw new ArgumentOutOfRangeException(nameof(exclusiveEndUtc));
        if (Interlocked.Exchange(ref started, 1) != 0) throw new InvalidOperationException("REPLAY.COORDINATOR_ALREADY_USED");
        long sequence = barrier.QuiescentFrameSequence(generation), inputFrames = 0, timerFrames = 0;
        var protocol=WorkerEpochProtocolScope.Current;
        var watermarks=new Dictionary<string,long>(StringComparer.Ordinal);string? lastSource=null;long lastOrdinal=0;
        using var combinedStop=CancellationTokenSource.CreateLinkedTokenSource(stopAdmission,protocol?.StopAdmission??default);
        stopAdmission=combinedStop.Token;
        void Observe(string kind){protocol?.ObserveQuiescentBoundary(new(clock.GetUtcNow(),sequence,lastSource,lastOrdinal,
            dispatcher is IReplayNativeWatermark source?source.LastAcknowledgedSequence:0,kind,watermarks.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>new WorkerSourceWatermark(x.Key,x.Value)).ToArray()));}
        using var sourceLifetime = CancellationTokenSource.CreateLinkedTokenSource(physicalCancellation, stopAdmission);
        var ordering=(pendingDiagnostics as ReplayCausalWorkRegistry)?.Ordering;
        using var orderingScope=ReplayOrderingInputScope.Enter(ordering);
        var inputs = orderedInputs.GetAsyncEnumerator(sourceLifetime.Token);
        Exception? failure = null;
        try
        {
            await BoundedAsync(token => dispatcher.AcknowledgeNativeClockAsync(generation, clock.GetUtcNow(), token).AsTask(), physicalCancellation);
            Observe("Bootstrap");
            var hasInput = await ReadUntilStopAsync();
            DateTimeOffset? previousInputUtc = null;
            while (true)
            {
                physicalCancellation.ThrowIfCancellationRequested();
                ordering?.Ledger.RequireHealthy();
                if (stopAdmission.IsCancellationRequested) break;
                var inputUtc = hasInput ? ReplayInputMerge.ClockInstant(inputs.Current.AvailabilityNs) : (DateTimeOffset?)null;
                if (inputUtc < clock.GetUtcNow() || inputUtc < previousInputUtc)
                    throw new InvalidDataException("REPLAY.INPUT_CLOCK_REGRESSION");
                var timerKey=ordering?.Scheduler?.NextQualifiedTimerKey;
                var timerUtc = ordering is null?clock.NextTimerUtc:timerKey?.LogicalClockUtc;
                var inputKey=hasInput?inputs.Current.Ordering:null;
                if(ordering is not null&&hasInput){if(inputKey is null)throw new InvalidDataException("ORDER.UNQUALIFIED_INPUT_ROOT");ordering.RequireInputKey(inputKey,inputs.Current.SourceId,inputs.Current.AvailabilityNs,inputs.Current.SourceOrdinal);}
                // Inputs at a shared 100ns clock instant precede logical timer dispatch.
                var inputFirst = ordering is null?inputUtc is not null && (timerUtc is null || inputUtc <= timerUtc):inputKey is not null&&(timerKey is null||inputKey.CompareTo(timerKey)<=0);
                var next = inputFirst ? inputUtc : timerUtc;
                if (next is null || next >= exclusiveEndUtc) break;
                if(ordering is not null&&!hasInput&&next>clock.GetUtcNow()&&!ordering.CoversQuietUntil(next.Value))break;
                await BoundedAsync(DrainAsync, physicalCancellation);
                if(protocol is not null){try{await protocol.RequireAsync(WorkerEpochEffect.AdmitFrame,physicalCancellation);}catch(OperationCanceledException) when(stopAdmission.IsCancellationRequested){break;}protocol.BeginAdmittedFrame();}
                clock.AdvanceClockTo(next.Value);
                await BoundedAsync(token => dispatcher.AcknowledgeNativeClockAsync(generation, next.Value, token).AsTask(), physicalCancellation);
                var frame = barrier.BeginFrame(generation, ++sequence);
                if(ordering is not null){ordering.Ledger.RequireHealthy();ordering.SelectedTimer=inputFirst?null:timerKey;ordering.Begin((inputFirst?inputKey:timerKey)!,frame);}
                await BoundedAsync(async token =>
                {
                    if (inputFirst)
                    {
                        using var timing = stageTimings?.Begin(ReplayStage.RawDispatch) ?? default;
                        await dispatcher.DispatchInputAsync(inputs.Current, frame, token);
                        timing.Succeed();
                    }
                    else
                    {
                        using var timing = stageTimings?.Begin(ReplayStage.TimerDispatch) ?? default;
                        await dispatcher.DispatchDueTimersAsync(clock, frame, token);
                        timing.Succeed();
                        if (clock.NextTimerUtc <= next) throw new InvalidOperationException("REPLAY.DUE_TIMER_NOT_DISPATCHED");
                    }
                    if(ordering is not null){if(dispatcher is IReplayProjectionBoundary {HasPendingProjection:true} boundary){await boundary.FlushProjectionAsync(frame,token);if(boundary.HasPendingProjection)throw new InvalidOperationException("ORDER.ROOT_PROJECTION_NOT_SETTLED");}await ordering.DrainDueChildrenAsync(frame,token);}
                    frame.CompleteAfterDurableEffectsRegistered();
                    await DrainAsync(token);
                }, physicalCancellation);
                ordering?.Ledger.CompleteRoot();
                if (inputFirst)
                {
                    inputFrames++; previousInputUtc = inputUtc;
                    lastSource=inputs.Current.SourceId;lastOrdinal=inputs.Current.SourceOrdinal;watermarks[lastSource]=lastOrdinal;
                    await BoundedAsync(token => dispatcher.AcknowledgeNativeClockAsync(generation,clock.GetUtcNow(),token).AsTask(),physicalCancellation);Observe("Input");
                    hasInput = await ReadUntilStopAsync();
                }
                else { timerFrames++; await BoundedAsync(token => dispatcher.AcknowledgeNativeClockAsync(generation,clock.GetUtcNow(),token).AsTask(),physicalCancellation);Observe("Timer"); }
            }
            if(dispatcher is IReplayProjectionBoundary {HasPendingProjection:true} projection)
            {
                var terminal=barrier.BeginFrame(generation,++sequence);
                await BoundedAsync(async token=>
                {
                    await projection.FlushProjectionAsync(terminal,token).ConfigureAwait(false);
                    terminal.CompleteAfterDurableEffectsRegistered();
                    await DrainAsync(token).ConfigureAwait(false);
                    if(projection.HasPendingProjection)throw new InvalidOperationException("REPLAY.PROJECTION_DRAIN_INCOMPLETE");
                },physicalCancellation).ConfigureAwait(false);
            }
            // The caller owns end-of-range marking and terminal lifecycle; this does
            // not fire future timers, synthesize an exit, or classify EOF as outage.
            await BoundedAsync(token => dispatcher.AcknowledgeNativeClockAsync(generation, clock.GetUtcNow(), token).AsTask(), physicalCancellation);
            Observe("Final");
            if (ordering is null && protocol is null && !stopAdmission.IsCancellationRequested && clock.GetUtcNow() < exclusiveEndUtc)
            {
                clock.AdvanceClockTo(exclusiveEndUtc);
                await BoundedAsync(token => dispatcher.AcknowledgeNativeClockAsync(generation, exclusiveEndUtc, token).AsTask(), physicalCancellation);
            }
            ordering?.CaptureBoundary(stopAdmission.IsCancellationRequested?"Stop":hasInput&&ReplayInputMerge.ClockInstant(inputs.Current.AvailabilityNs)>=exclusiveEndUtc?"ExclusiveEnd":"EOF");
            return new(inputFrames, timerFrames, clock.GetUtcNow(), stopAdmission.IsCancellationRequested);
        }
        catch (Exception error) { failure = error;try{ordering?.CaptureBoundary("Failure");}catch{/* Preserve original failure; unfinished registry work remains observable. */}throw; }
        finally
        {
            barrier.Fence();
            try
            {
                await sourceLifetime.CancelAsync().WaitAsync(physicalStallBudget, TimeProvider.System, CancellationToken.None);
                // A timed-out waiter does not finish the underlying native/file
                // read. Join its real cancellation before disposing its iterator.
                if (pendingInputMove is { } pending)
                {
                    try { await pending.WaitAsync(physicalStallBudget, TimeProvider.System, CancellationToken.None); }
                    catch when (pending.IsCompleted) { _ = pending.Exception; }
                    pendingInputMove = null;
                }
                await inputs.DisposeAsync().AsTask().WaitAsync(physicalStallBudget, TimeProvider.System, CancellationToken.None);
            }
            catch (Exception cleanup) when (failure is not null)
            {
                throw new AggregateException("Replay failed and its bounded source cleanup also failed.", failure, cleanup);
            }
        }
        async Task<bool> ReadUntilStopAsync()
        {
            if (stopAdmission.IsCancellationRequested) return false;
            if(protocol is not null) { try{await protocol.RequireAsync(WorkerEpochEffect.ReadSource,physicalCancellation);}catch(OperationCanceledException) when(stopAdmission.IsCancellationRequested){return false;} }
            try { return await MoveNextAsync(inputs, physicalCancellation).ConfigureAwait(false); }
            catch (OperationCanceledException) when (stopAdmission.IsCancellationRequested && !physicalCancellation.IsCancellationRequested)
            { return false; }
        }
    }

    async Task<bool> MoveNextAsync(IAsyncEnumerator<ReplayScheduledInput<T>> inputs, CancellationToken cancellation)
    {
        using var timing = stageTimings?.Begin(ReplayStage.SourceRead) ?? default;
        var pending = inputs.MoveNextAsync().AsTask(); pendingInputMove = pending;
        try
        {
            var result = false;
            await BoundedAsync(async token => result = await pending.WaitAsync(token), cancellation);
            timing.Succeed();
            return result;
        }
        finally { if (pending.IsCompleted) { pendingInputMove = null; _ = pending.Exception; } }
    }

    async Task DrainAsync(CancellationToken token)
    {
        using var timing = stageTimings?.Begin(ReplayStage.CausalDrain) ?? default;
        await ReplayCausalWaitTimings.ObserveAsync(barrier.WaitForQuiescenceAsync(token),pendingDiagnostics,stageTimings,generation).ConfigureAwait(false);
        timing.Succeed();
    }

    async Task BoundedAsync(Func<CancellationToken, Task> operation, CancellationToken cancellation)
    {
        using var deadline = new CancellationTokenSource(physicalStallBudget, TimeProvider.System);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, deadline.Token);
        try { await operation(linked.Token).WaitAsync(linked.Token); }
        catch (OperationCanceledException error) when (!cancellation.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            throw new TimeoutException("REPLAY.PHYSICAL_PROGRESS_STALLED" + PendingDiagnosticDetail(), error);
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Read-only diagnostic failure must never replace the original physical stall or manufacture completion.")]
    string PendingDiagnosticDetail()
    {
        if(pendingDiagnostics is null)return string.Empty;
        try{return "; PendingWork="+System.Text.Json.JsonSerializer.Serialize(pendingDiagnostics.CapturePendingWork());}
        catch(Exception error){return "; PendingDiagnosticsUnavailable="+error.GetType().Name;}
    }
}

public interface IReplayNativeWatermark { ulong LastAcknowledgedSequence {get;} }
