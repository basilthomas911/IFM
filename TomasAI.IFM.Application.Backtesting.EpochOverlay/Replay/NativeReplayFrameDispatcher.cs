using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;

namespace TomasAI.IFM.Application.Backtesting.Replay;

/// <summary>Publishes a frozen contribution using normal application paths. Every
/// admitted asynchronous/durable child must receive its work ticket before return.
/// Returning after transport publication alone does not certify business completion.</summary>
public interface IReplayPublicationSink
{
    ValueTask DispatchAsync(LivePublication publication, ReplayGeneration generation,
        ReplayCausalBarrier.Work frame, CancellationToken physicalCancellation);
}

/// <summary>Single-worker bridge between the scheduler and provider-free native
/// book. A native frame stays pending until the application causal barrier drains.
/// Actual actor/outbox/broker completion adapters remain required at the sink.</summary>
public sealed class NativeReplayFrameDispatcher : IReplayFrameDispatcher<ReplayMarketFrame>, IReplayProjectionBoundary, IReplayNativeWatermark
{
    readonly ReplayTimeProvider clock;
    readonly ReplayCausalBarrier barrier;
    readonly IReplayMarketEpoch native;
    readonly IReplayPublicationSink sink;
    readonly ReplayCausalWorkRegistry? workRegistry;
    readonly IReplayProjectionBoundary? projection;
    readonly ReplayStageTimings? stageTimings;
    readonly IReadOnlyDictionary<string, uint> sources;
    readonly Func<ReplayTimeProvider, ReplayCausalBarrier.Work, CancellationToken, ValueTask> timers;
    ulong admitted, pending;
    readonly Action<ReplayMarketFrame>? sourceApplied;

    public NativeReplayFrameDispatcher(ReplayTimeProvider clock, ReplayCausalBarrier barrier,
        IReplayMarketEpoch native, IReplayPublicationSink sink, IReadOnlyDictionary<string, uint> sources,
        Func<ReplayTimeProvider, ReplayCausalBarrier.Work, CancellationToken, ValueTask> dispatchTimers,
        ReplayCausalWorkRegistry? workRegistry = null, ReplayInitialHistoryReceipt? initialHistory = null,
        IReplayProjectionBoundary? projection = null, ReplayStageTimings? stageTimings = null, Action<ReplayMarketFrame>? sourceApplied = null)
    {
        ArgumentNullException.ThrowIfNull(clock); ArgumentNullException.ThrowIfNull(barrier);
        ArgumentNullException.ThrowIfNull(native); ArgumentNullException.ThrowIfNull(sink);
        ArgumentNullException.ThrowIfNull(sources); ArgumentNullException.ThrowIfNull(dispatchTimers);
        if (clock.Identity != barrier.Identity || native.Generation != clock.WorkerGenerationId)
            throw new InvalidOperationException("REPLAY.GENERATION_FENCED");
        if (sources.Count is < 1 or > 128 || sources.Any(pair => string.IsNullOrWhiteSpace(pair.Key) || pair.Value == 0) ||
            sources.Values.Distinct().Count() != sources.Count)
            throw new ArgumentException("Unique frozen source bindings are required.", nameof(sources));
        this.clock = clock; this.barrier = barrier; this.native = native; this.sink = sink;
        workRegistry?.RequireBinding(clock, barrier);
        this.workRegistry = workRegistry;
        this.sources = sources.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        this.stageTimings = stageTimings; this.sourceApplied=sourceApplied;
        timers = dispatchTimers; this.projection=projection??sink as IReplayProjectionBoundary;
        admitted = initialHistory?.Consume(native, clock, sink, this.sources) ?? 0;
    }

    /// <summary>Exact acknowledged native source head for a dated epoch handoff.</summary>
    public ulong LastAcknowledgedSequence => pending==0?admitted:throw new InvalidOperationException("REPLAY.NATIVE_FRAME_NOT_ACKNOWLEDGED");

    public async ValueTask AcknowledgeNativeClockAsync(ReplayGeneration generation, DateTimeOffset instant,
        CancellationToken physicalCancellation)
    {
        if (generation != clock.Identity || instant != clock.GetUtcNow()) throw new InvalidOperationException("REPLAY.CLOCK_OR_GENERATION_MISMATCH");
        // This tests both physical cancellation and the barrier's generation fence,
        // including an otherwise empty barrier. A queue-empty check is insufficient.
        await RequireEpochAsync(physicalCancellation);
        await barrier.WaitForQuiescenceAsync(physicalCancellation).ConfigureAwait(false);
        await RequireEpochAsync(physicalCancellation);
        physicalCancellation.ThrowIfCancellationRequested();
        if (pending != 0)
        {
            using var timing = stageTimings?.Begin(ReplayStage.NativeAcknowledge) ?? default;
            await RequireEpochAsync(physicalCancellation);
            native.Acknowledge(pending); pending = 0;
            await RequireEpochAsync(physicalCancellation);
            timing.Succeed();
        }
        using var clockTiming = stageTimings?.Begin(ReplayStage.NativeClock) ?? default;
        await RequireEpochAsync(physicalCancellation);
        native.AdvanceClock(instant);
        clock.Ordering?.ObserveNativeAdvance(native,instant);
        await RequireEpochAsync(physicalCancellation);
        clockTiming.Succeed();
    }

    public async ValueTask DispatchInputAsync(ReplayScheduledInput<ReplayMarketFrame> input,
        ReplayCausalBarrier.Work frame, CancellationToken physicalCancellation)
    {
        physicalCancellation.ThrowIfCancellationRequested();
        frame.RequireOwner(barrier);
        using var originScope = EnterRoot(frame);
        var raw = input.Payload;
        if (pending != 0) throw new InvalidOperationException("REPLAY.CAUSAL_WORK_PENDING");
        if (input.Priority != ReplayInputPriority.MarketData || input.SourceOrdinal <= 0 ||
            (ulong)input.SourceOrdinal != raw.Ordinal || input.AvailabilityNs != raw.AvailableNs ||
            input.EventNs != raw.EventNs || input.ReceiveNs != raw.ReceiveNs || raw.Sequence != 0 ||
            !sources.TryGetValue(input.SourceId, out var source) || source != raw.Source ||
            ReplayInputMerge.ClockInstant(raw.AvailableNs) != clock.GetUtcNow())
            throw new InvalidDataException("REPLAY.SCHEDULED_SOURCE_IDENTITY_MISMATCH");
        raw.Sequence = checked(admitted + 1);
        ReplayPublications output;
        using (var timing = stageTimings?.Begin(ReplayStage.NativeApply) ?? default)
        {
            await RequireEpochAsync(physicalCancellation);
            output = native.Apply(raw);
            await RequireEpochAsync(physicalCancellation);
            timing.Succeed();
        }
        if (output.AlreadyCommitted) throw new InvalidOperationException("REPLAY.UNEXPECTED_COMMITTED_INPUT");
        admitted = pending = raw.Sequence;
        sourceApplied?.Invoke(raw);
        if (output.Count > 0) {await RequireEpochAsync(physicalCancellation);await sink.DispatchAsync(output.First, clock.Identity, frame, physicalCancellation).ConfigureAwait(false);await RequireEpochAsync(physicalCancellation);}
        if (output.Count > 1) {await RequireEpochAsync(physicalCancellation);await sink.DispatchAsync(output.Second, clock.Identity, frame, physicalCancellation).ConfigureAwait(false);await RequireEpochAsync(physicalCancellation);}
        // The coordinator completes the root ticket after this returns, waits for
        // registered children, then calls AcknowledgeNativeClockAsync. A failure
        // leaves the native frame unacknowledged for explicit failed-run teardown.
    }

    public async ValueTask DispatchDueTimersAsync(ReplayTimeProvider time, ReplayCausalBarrier.Work frame,
        CancellationToken physicalCancellation)
    {
        frame.RequireOwner(barrier);
        if (!ReferenceEquals(time, clock) || pending != 0) throw new InvalidOperationException("REPLAY.CLOCK_OR_PENDING_FRAME_MISMATCH");
        using var originScope = EnterRoot(frame);
        await FlushProjectionAsync(frame,physicalCancellation).ConfigureAwait(false);
        await RequireEpochAsync(physicalCancellation);
        await timers(time, frame, physicalCancellation).ConfigureAwait(false);
        await RequireEpochAsync(physicalCancellation);
    }

    public bool HasPendingProjection=>projection?.HasPendingProjection==true;
    public async ValueTask FlushProjectionAsync(ReplayCausalBarrier.Work frame,CancellationToken physicalCancellation)
    {
        frame.RequireOwner(barrier);
        if(projection?.HasPendingProjection!=true)return;
        using var originScope=EnterRoot(frame);
        await RequireEpochAsync(physicalCancellation);
        await projection.FlushProjectionAsync(frame,physicalCancellation).ConfigureAwait(false);
        await RequireEpochAsync(physicalCancellation);
    }

    static ValueTask RequireEpochAsync(CancellationToken token)=>WorkerEpochProtocolScope.Current?.RequireAsync(WorkerEpochEffect.DispatchEstablished,token)??ValueTask.CompletedTask;

    IDisposable EnterRoot(ReplayCausalBarrier.Work frame) => workRegistry is null
        ? clock.EnterReplayFrame(clock.Identity.RunId, clock.WorkerGenerationId, frame.FrameId)
        : workRegistry.EnterRoot(frame);
}
