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
        using var sourceLifetime = CancellationTokenSource.CreateLinkedTokenSource(physicalCancellation, stopAdmission);
        var inputs = orderedInputs.GetAsyncEnumerator(sourceLifetime.Token);
        Exception? failure = null;
        try
        {
            await BoundedAsync(token => dispatcher.AcknowledgeNativeClockAsync(generation, clock.GetUtcNow(), token).AsTask(), physicalCancellation);
            var hasInput = await ReadUntilStopAsync();
            DateTimeOffset? previousInputUtc = null;
            while (true)
            {
                physicalCancellation.ThrowIfCancellationRequested();
                if (stopAdmission.IsCancellationRequested) break;
                var inputUtc = hasInput ? ReplayInputMerge.ClockInstant(inputs.Current.AvailabilityNs) : (DateTimeOffset?)null;
                if (inputUtc < clock.GetUtcNow() || inputUtc < previousInputUtc)
                    throw new InvalidDataException("REPLAY.INPUT_CLOCK_REGRESSION");
                var timerUtc = clock.NextTimerUtc;
                // Inputs at a shared 100ns clock instant precede logical timer dispatch.
                var inputFirst = inputUtc is not null && (timerUtc is null || inputUtc <= timerUtc);
                var next = inputFirst ? inputUtc : timerUtc;
                if (next is null || next >= exclusiveEndUtc) break;
                await BoundedAsync(DrainAsync, physicalCancellation);
                clock.AdvanceClockTo(next.Value);
                await BoundedAsync(token => dispatcher.AcknowledgeNativeClockAsync(generation, next.Value, token).AsTask(), physicalCancellation);
                var frame = barrier.BeginFrame(generation, ++sequence);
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
                    frame.CompleteAfterDurableEffectsRegistered();
                    await DrainAsync(token);
                }, physicalCancellation);
                if (inputFirst)
                {
                    inputFrames++; previousInputUtc = inputUtc;
                    hasInput = await ReadUntilStopAsync();
                }
                else timerFrames++;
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
            if (!stopAdmission.IsCancellationRequested && clock.GetUtcNow() < exclusiveEndUtc)
            {
                clock.AdvanceClockTo(exclusiveEndUtc);
                await BoundedAsync(token => dispatcher.AcknowledgeNativeClockAsync(generation, exclusiveEndUtc, token).AsTask(), physicalCancellation);
            }
            return new(inputFrames, timerFrames, clock.GetUtcNow(), stopAdmission.IsCancellationRequested);
        }
        catch (Exception error) { failure = error; throw; }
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
