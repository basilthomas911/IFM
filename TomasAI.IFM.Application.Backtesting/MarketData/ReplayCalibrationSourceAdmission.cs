using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Application.Backtesting.MarketData;

/// <summary>Run-owned exact source evidence registered only by the initialization
/// publication path. Exchange time alone never determines admission phase.</summary>
public sealed class ReplayCalibrationSourceAdmission(ReplayTimeProvider clock, ReplayCausalBarrier barrier)
    : IEsDailyCalibrationSourceClassifier, IDisposable
{
    sealed record Key(Guid Frame, string Contract, DateOnly Date, FuturesItiSourceCursor Cursor);
    readonly HashSet<Key> sources = [];
    readonly object sync = new();
    Guid frameId;
    bool disposed;

    internal void Register(ReplayCausalBarrier.Work frame, string contract, DateOnly date,
        FuturesItiSourceCursor cursor, DateTimeOffset available, DateTimeOffset businessStart)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        frame.RequireOwner(barrier);
        if (clock.Identity != barrier.Identity || clock.ReplayFrameId != frame.FrameId
            || businessStart.Offset != TimeSpan.Zero || clock.GetUtcNow() != businessStart
            || available.Offset != TimeSpan.Zero || available >= businessStart
            || cursor.Dataset != "GLBX.MDP3" || cursor.Epoch == Guid.Empty
            || cursor.Ordinal <= 0 || cursor.InstrumentId <= 0 || cursor.PublisherId <= 0
            || cursor.ReceivedAtUtc.Kind != DateTimeKind.Utc || cursor.EventAtUtc.Kind != DateTimeKind.Utc
            || cursor.ReceivedAtUtc > available.UtcDateTime || cursor.EventAtUtc > available.UtcDateTime)
            throw new InvalidDataException("REPLAY.CALIBRATION_SOURCE_NOT_OWNED");
        lock (sync)
        {
            if (frameId != frame.FrameId) { sources.Clear(); frameId = frame.FrameId; }
            var key = new Key(frame.FrameId, contract, date, cursor);
            if (sources.Contains(key)) return;
            if (sources.Count >= 65_536) throw new InvalidDataException("REPLAY.CALIBRATION_SOURCE_CAPACITY");
            sources.Add(key);
        }
    }

    public void Dispose() { lock (sync) { disposed = true; sources.Clear(); } }

    public bool IsCalibration(GenerateFuturesItiSignalCommand source)
    {
        if (disposed) throw new ObjectDisposedException(nameof(ReplayCalibrationSourceAdmission));
        if (source.SourceCursor is not { } cursor || source.Timestamp != cursor.EventAtUtc
            || MessageOrigins.Get(source) is not { ReplayFrameId: { } frame } origin
            || origin.RunId != clock.Identity.RunId || origin.Generation != clock.WorkerGenerationId
            || origin.ClockDomainId != clock.ClockDomainId) return false;
        lock (sync) return sources.Contains(new(frame, source.ContractId, source.ValueDate, cursor));
    }
}
