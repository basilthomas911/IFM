using System.Globalization;
using System.Text.Json;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

/// <summary>One actual serialized source owner. Calculation context never becomes a native receipt.
/// Material ownership and normal exit/broker work outlive best-effort strategy admission.</summary>
public sealed partial class BacktestingResidentFinancialSourceOwner : IBacktestingResidentFinancialSourceOwner
{
    readonly BacktestingResidentRunContext run;
    readonly BacktestingResidentFinancialSourceResources resources;
    readonly BacktestingResidentFinancialSourceSettings settings;
    readonly ReplayScheduledInput<ReplayMarketFrame>[] frames;
    readonly NativeReplayFrameDispatcher dispatcher;
    readonly TimeProvider physicalClock;
    ReplayCausalBarrier.Work? currentFrame;
    BacktestingPreparedReplayRecord? currentRow;
    BrokerSubmissionRecovery? observedCoverage;
    long frameSequence, lastPreparedOrdinal;
    int nextFrame, timerFrames, operation;
    bool completing, drained;
    string? fault, evidence;

    public BacktestingResidentFinancialSourceOwner(BacktestingResidentRunContext run,
        BacktestingResidentFinancialSourceResources resources, BacktestingResidentFinancialSourceSettings settings,
        CancellationToken materialLifetime, TimeProvider? physicalClock = null)
    {
        ArgumentNullException.ThrowIfNull(run); ArgumentNullException.ThrowIfNull(resources); ArgumentNullException.ThrowIfNull(settings);
        var binding = resources.Native.Binding;
        if (run.RunId == Guid.Empty || run.SourceEpoch == Guid.Empty || resources.Clock.Identity.RunId != run.RunId ||
            resources.Clock.Identity.Generation != run.Generation || resources.Barrier.Identity != resources.Clock.Identity ||
            binding.RunId != run.RunId || binding.ControlGeneration != run.Generation || binding.Session.ScopeId != run.RunId ||
            binding.WorkerGeneration != resources.Clock.WorkerGenerationId || resources.Native.Generation != resources.Clock.WorkerGenerationId ||
            resources.EmulatorClock.RunId != run.RunId || resources.EmulatorClock.RunGeneration != run.Generation ||
            binding.Session.Contract != resources.Instrument.ContractId || binding.Session.Date != run.Input.StartDate ||
            string.IsNullOrWhiteSpace(settings.SnapshotNamespace) || !Path.IsPathFullyQualified(settings.EvidencePath) ||
            settings.MaximumSourceFrames is < 1 or > 1000000 || settings.MaximumTimerFrames is < 1 or > 1000000 ||
            settings.MaximumTimerCallbacks is < 1 or > 100000 || settings.MaximumBrokerRecords is < 1 or > 100000 ||
            settings.MaximumEvidenceBytes is < 1024 or > 33554432 ||
            resources.OriginalSourceSha256 is not { Length: 64 } sourceHash || !sourceHash.All(char.IsAsciiHexDigitLower))
            throw new InvalidDataException("BACKTEST.SOURCE.EXACT_INITIALIZED_OWNERS_REQUIRED");
        if (resources.Frames.Count is < 1 || resources.Frames.Count > settings.MaximumSourceFrames)
            throw new InvalidDataException("BACKTEST.SOURCE.FINITE_ORIGINAL_TAPE_REQUIRED");
        this.run = run; this.resources = resources; this.settings = settings;
        this.physicalClock = physicalClock ?? TimeProvider.System;
        if (this.physicalClock is TomasAI.IFM.Shared.Time.IMessageClockIdentity)
            throw new InvalidDataException("BACKTEST.SOURCE.PHYSICAL_WATCHDOG_CLOCK_REQUIRED");
        MaterialLifetime = materialLifetime;
        resources.Work.RequireBinding(resources.Clock, resources.Barrier);
        frames = resources.Frames.ToArray();
        ulong previous = binding.InitialRawOrdinal; long available = 0;
        foreach (var input in frames)
        {
            var raw = input.Payload;
            if (input.SourceOrdinal <= 0 || (ulong)input.SourceOrdinal != raw.Ordinal || raw.Ordinal <= previous || raw.Sequence != 0 ||
                input.AvailabilityNs != raw.AvailableNs || input.EventNs != raw.EventNs || input.ReceiveNs != raw.ReceiveNs ||
                raw.Source != binding.Source || raw.Instrument != binding.Instrument || raw.Publisher != binding.Publisher ||
                raw.EventNs <= 0 || raw.ReceiveNs <= 0 || raw.AvailableNs < Math.Max(raw.EventNs, raw.ReceiveNs) || raw.AvailableNs < available ||
                input.Priority != ReplayInputPriority.MarketData || string.IsNullOrWhiteSpace(input.SourceId))
                throw new InvalidDataException("BACKTEST.SOURCE.ORIGINAL_TAPE_IDENTITY_CHANGED");
            previous = raw.Ordinal; available = raw.AvailableNs;
        }
        var sources = frames.GroupBy(f => f.SourceId, StringComparer.Ordinal).ToDictionary(g => g.Key,
            g => g.Select(f => f.Payload.Source).Distinct().Single(), StringComparer.Ordinal);
        var quotes = new BacktestingEmulatorQuoteSink(resources.EmulatorClock, resources.Barrier, resources.Ledger,
            resources.Instrument, binding.Session.Date, resources.OriginalPublications);
        dispatcher = new(resources.Clock, resources.Barrier, resources.Native, quotes, sources, DispatchTimersAsync,
            resources.Work, resources.InitialHistory);
        if (dispatcher.LastAcknowledgedSequence != resources.Native.LastObservedAcknowledgedSequence)
            throw new InvalidDataException("BACKTEST.SOURCE.ACTUAL_INITIAL_ACK_PREFIX_REQUIRED");
        frameSequence = resources.Barrier.QuiescentFrameSequence(resources.Clock.Identity);
    }

    public Guid RunId => run.RunId;
    public Guid SourceEpoch => run.SourceEpoch;
    public string SnapshotNamespace => settings.SnapshotNamespace;
    public string EvaluationScope => run.RunId.ToString("D");
    public long KnowledgeCutNs => checked((resources.Clock.GetUtcNow().UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100);
    public EsDailyTypedNativeOrigin? CurrentOrigin { get; private set; }
    public EsDailyFactOnlyNativePublication? CurrentNativePublication { get; private set; }
    public string PhysicalClockDomain => "PhysicalUtc";
    public long PhysicalNowNs() => checked((physicalClock.GetUtcNow().UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100);
    public CancellationToken MaterialLifetime { get; }
    public bool ObservedDrained => drained;
    public string? EvidencePath => evidence;
    public bool RequiresSourceContinuation => fault is not null || currentFrame is not null || observedCoverage is null ||
        !observedCoverage.Account.Complete || observedCoverage.Account.Positions.Any(p => p.SignedQuantity != 0) ||
        observedCoverage.Orders.Any(o => !o.Filled && !o.Cancelled) || observedCoverage.Receipts.Any(r => r.Outcome == BrokerDispatchOutcome.OutcomeUnknown) ||
        resources.Work.CaptureUsage().PendingReceipts != 0;

    public IDisposable EnterCurrentFrame()
    {
        MaterialLifetime.ThrowIfCancellationRequested();
        if (drained || currentFrame is null) throw new InvalidOperationException("BACKTEST.SOURCE.ACTUAL_CURRENT_FRAME_REQUIRED");
        return resources.Work.EnterRoot(currentFrame);
    }
    void EnterOperation(CancellationToken token)
    {
        MaterialLifetime.ThrowIfCancellationRequested(); token.ThrowIfCancellationRequested();
        if (token != MaterialLifetime) throw new InvalidOperationException("BACKTEST.SOURCE.MATERIAL_LIFETIME_REQUIRED");
        if (Interlocked.CompareExchange(ref operation, 1, 0) != 0) throw new InvalidOperationException("BACKTEST.SOURCE.CONCURRENT_OPERATION_NO_QUEUE");
    }
    void Failed(Exception error) => fault ??= "BACKTEST.SOURCE.RETAINED:" + error.GetType().Name;
}
