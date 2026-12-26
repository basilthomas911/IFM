using System.Buffers.Binary;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Publication;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Framework.MarketData.DataBento.TickAggregation.Contracts;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;

namespace TomasAI.IFM.Application.Backtesting.MarketData;

/// <summary>Uses the normal native application event assembler and live-tick
/// router. Default replay configuration publishes every quote immediately.
/// An explicit versioned flat-ledger policy may reserve bounded immutable raw
/// rows for the next joined projection boundary; those rows do not retain an old
/// causal scope. Actual publication uses the current flush frame and original
/// source timestamps. Borrowed publishers/router/pool must be run-owned and joined
/// by the worker before disposal; successful Stop/EOF requires an empty reservation.</summary>
public sealed class ReplayFuturesPublicationSink : IReplayApplicationPublicationSink
{
    readonly ReplayTimeProvider clock;
    readonly ReplayCausalBarrier barrier;
    readonly ITickAggregationEventPublisher publisher;
    readonly ITickLiveRouter router;
    readonly Func<bool> businessActivated;
    readonly TickContractMapping mapping;
    readonly MarketDataLane lane;
    readonly NativeFuturesPublication publication;
    readonly ReplayCalibrationSourceAdmission? calibration;
    readonly ReplayStageTimings? stageTimings;
    readonly IReplayPendingWorkDiagnostics? pendingDiagnostics;
    readonly DateTimeOffset? businessStart;
    readonly ulong generationLow, generationHigh;

    public ReplayFuturesPublicationSink(ReplayTimeProvider clock, ReplayCausalBarrier barrier,
        DateOnly valueDate, TickContractMapping mapping, ITickAggregationEventPublisher publisher,
        ITickQuoteBufferPool pool, ITickLiveRouter router, Func<bool> businessActivated,
        TomasAI.IFM.Application.MarketData.Rust.Publication.ReplayQuoteProjectionPolicy? projectionPolicy = null, ushort projectionCapacity = 1, ReplayCalibrationSourceAdmission? calibration = null, DateTimeOffset? businessStart = null, ReplayStageTimings? stageTimings = null, IReplayPendingWorkDiagnostics? pendingDiagnostics = null)
    {
        this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
        this.barrier = barrier ?? throw new ArgumentNullException(nameof(barrier));
        ArgumentNullException.ThrowIfNull(publisher);
        this.stageTimings = stageTimings;
        this.pendingDiagnostics = pendingDiagnostics;
        publisher = ReplayTimedTickPublisher.Wrap(publisher, stageTimings);
        this.publisher = publisher;
        this.router = router ?? throw new ArgumentNullException(nameof(router));
        this.businessActivated = businessActivated ?? throw new ArgumentNullException(nameof(businessActivated));
        ArgumentNullException.ThrowIfNull(pool);
        var es = mapping.Dataset == "GLBX.MDP3" && mapping.ContractId is { Length: 10 }
            && mapping.ContractId.StartsWith("ES", StringComparison.Ordinal);
        var vx = mapping.Dataset == "XCBF.PITCH" && mapping.ContractId is { Length: 10 }
            && mapping.ContractId.StartsWith("VX", StringComparison.Ordinal);
        if (clock.Identity != barrier.Identity || valueDate == default || !(es || vx)
            || mapping.DefinitionDate > valueDate || mapping.DefinitionDate == default || mapping.PublisherId == 0
            || mapping.InstrumentId == 0 || mapping.AssetTypeId != AssetTypeId.Futures
            || !DateOnly.TryParseExact(mapping.ContractId[2..], "yyyyMMdd", out _))
            throw new ArgumentException("A frozen ES/GLBX or VX/XCBF replay publication binding is required.", nameof(mapping));
        if (vx && calibration is not null)
            throw new ArgumentException("ES calibration cannot consume VX publications.", nameof(calibration));
        if(projectionPolicy is null&&projectionCapacity!=1||projectionCapacity is 0 or >512)
            throw new ArgumentException("Replay quote projection capacity requires an explicit bounded policy.",nameof(projectionCapacity));
        this.mapping = mapping;
        lane = es ? MarketDataLane.FuturesGlbx : MarketDataLane.FuturesXcbf;
        this.calibration = calibration; this.businessStart = businessStart;
        Span<byte> bytes = stackalloc byte[16]; clock.WorkerGenerationId.TryWriteBytes(bytes);
        generationLow = BinaryPrimitives.ReadUInt64LittleEndian(bytes); generationHigh = BinaryPrimitives.ReadUInt64LittleEndian(bytes[8..]);
        publication = new(publisher, pool, valueDate, clock.WorkerGenerationId,
            [(lane, mapping)], projectionCapacity,
            (sourceLane, generation) => sourceLane == lane && generation == clock.WorkerGenerationId,
            router, _ => clock.WorkerGenerationId, projectionPolicy);
    }

    public async ValueTask DispatchAsync(LivePublication value, ReplayGeneration generation,
        ReplayCausalBarrier.Work frame, CancellationToken physicalCancellation)
        => await DispatchCoreAsync(value, generation, frame, businessActivated(), physicalCancellation).ConfigureAwait(false);

    public async ValueTask DispatchInitializationAsync(LivePublication value, ReplayGeneration generation,
        ReplayCausalBarrier.Work frame, Func<bool> initializationReady, CancellationToken physicalCancellation)
        {
        if (businessActivated() || !initializationReady()) throw new InvalidOperationException("REPLAY.APPLICATION_PUBLICATION_NOT_READY");
        if (calibration is not null && value.Source.Kind == 2 && value.Update is 2 or 3)
        {
            if (businessStart is not { } start || !value.TryGetMarketPrice(mapping.ContractId, mapping.AssetTypeId, out var price)
                || price.Trade is not { } trade) throw new InvalidDataException("REPLAY.CALIBRATION_TRADE_MISSING");
            calibration.Register(frame, mapping.ContractId, price.ValueDate,
                new(mapping.Dataset, price.PublisherId, price.InstrumentId, trade.StreamEpochId, trade.TradeOrdinal,
                    trade.SourceSequence, trade.EventTimestamp.UtcDateTime, trade.ReceiveTimestamp.UtcDateTime), value.ObservedAtUtc, start);
        }
        await DispatchCoreAsync(value, generation, frame, true, physicalCancellation).ConfigureAwait(false);
    }

    async ValueTask DispatchCoreAsync(LivePublication value, ReplayGeneration generation,
        ReplayCausalBarrier.Work frame, bool phaseReady, CancellationToken physicalCancellation)
    {
        physicalCancellation.ThrowIfCancellationRequested(); frame.RequireOwner(barrier);
        if (generation != clock.Identity || clock.ReplayFrameId != frame.FrameId
            || value.Source.GenerationLow != generationLow || value.Source.GenerationHigh != generationHigh
            || value.Source.Lane != lane || value.Source.Instrument != mapping.InstrumentId)
            throw new InvalidDataException("REPLAY.APPLICATION_PUBLICATION_FENCED");
        if (!phaseReady || !publisher.IsRunning || !router.IsActive(mapping.ContractId))
            throw new InvalidOperationException("REPLAY.APPLICATION_PUBLICATION_NOT_READY");
        // The native book and inline broker already consumed this exact raw
        // record. Commit its reserved quote evidence before any trade-triggered
        // business processing is admitted, retaining the current root identity.
        if(value.Source.Kind==2&&HasPendingProjection)
            await FlushProjectionAsync(frame,physicalCancellation).ConfigureAwait(false);
        await publication.ProcessAsync(value, physicalCancellation).ConfigureAwait(false);
    }

    public bool HasPendingProjection => publication.PendingQuoteCount != 0;

    public async ValueTask FlushProjectionAsync(ReplayCausalBarrier.Work frame, CancellationToken physicalCancellation)
    {
        frame.RequireOwner(barrier);
        if(clock.ReplayFrameId!=frame.FrameId)throw new InvalidOperationException("REPLAY.PROJECTION_FRAME_FENCED");
        physicalCancellation.ThrowIfCancellationRequested();
        if(!HasPendingProjection)return;
        if(!publisher.IsRunning||!router.IsActive(mapping.ContractId))
            throw new InvalidOperationException("REPLAY.PROJECTION_PUBLICATION_NOT_READY");
        using var timing = stageTimings?.Begin(ReplayStage.QuoteProjectionFlush, publication.PendingQuoteCount) ?? default;
        await publication.FlushAsync(QuoteEmissionReason.TradeObserved,clock.GetUtcNow(),physicalCancellation).ConfigureAwait(false);
        using (var drain = stageTimings?.Begin(ReplayStage.CausalDrain) ?? default)
        {
            await ReplayCausalWaitTimings.ObserveAsync(barrier.WaitForChildrenAsync(frame,physicalCancellation),pendingDiagnostics,stageTimings,clock.Identity).ConfigureAwait(false);
            drain.Succeed();
        }
        if(HasPendingProjection)throw new InvalidOperationException("REPLAY.PROJECTION_DRAIN_INCOMPLETE");
        timing.Succeed();
    }

    public void Dispose() => publication.Dispose();
}
