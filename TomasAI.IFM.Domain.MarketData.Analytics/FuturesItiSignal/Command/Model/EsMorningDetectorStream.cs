using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Morning;

namespace TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model;

/// <summary>Independent native detector state. The owner journals source input and commits this checkpoint with its output.</summary>
public sealed class EsMorningDetectorStream : IEsMorningDetectorStream
{
    EsMorningDetectorCheckpoint state;
    public string StreamId => $"{state.Contract}.{state.SessionDate:yyyyMMdd}.Daily.Morning.{state.Kind}.v1";
    public EsMorningDetectorCheckpoint Snapshot() => state with { Native = state.Native is { } n ? n with { } : null };
    public decimal? ProjectExtension(DateTime atUtc, decimal price) => state.Native is null ? null
        : FuturesItiSignalCompute.ProjectCandidateExtension(state.Native, atUtc, price);

    public EsMorningDetectorStream(EsMorningDetectorKind kind, string contract, DateOnly date)
        : this(new(kind, contract, date, 0, Guid.Empty, 0, 0, null, null)) { }

    public EsMorningDetectorStream(EsMorningDetectorCheckpoint checkpoint)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        ArgumentException.ThrowIfNullOrWhiteSpace(checkpoint.Contract);
        if (!Enum.IsDefined(checkpoint.Kind) || checkpoint.SessionDate == default || checkpoint.Sequence < 0
            || checkpoint.Native is { } n && (n.ContractId != checkpoint.Contract || n.ValueDate != checkpoint.SessionDate
                || n.TimePeriod != TimeFrameType.Daily || n.Threshold <= 0 || n.DailyAtr is not null))
            throw new InvalidDataException("ITI.CANDIDATE.CHECKPOINT_INVALID");
        state = checkpoint with { Native = checkpoint.Native is { } native ? native with { } : null };
    }

    public EsMorningDetectorObservation Advance(long sequence, Guid sourceId, long eventNs, double price, DailyItiAtrThreshold? rawAtr)
    {
        if (state.Sequence == sequence && state.SourceId == sourceId && state.EventNs == eventNs
            && state.Price.Equals(price) && state.RawAtr == rawAtr)
            return new(StreamId, sequence, false, false, state.Native, state.HistoryIncomplete ? "ITI.CANDIDATE.ATR_HISTORY_UNVERIFIED" : null);
        if (sequence != state.Sequence + 1 || sourceId == Guid.Empty || eventNs <= 0 || eventNs < state.EventNs
            || !double.IsFinite(price) || price <= 0 || price % .25 != 0)
            throw new InvalidDataException("ITI.CANDIDATE.SOURCE_GAP_OR_CONFLICT");
        var at = DateTime.UnixEpoch.AddTicks(eventNs / 100);
        var threshold = 15d;
        if (state.Kind == EsMorningDetectorKind.AtrFloor10)
        {
            if (state.HistoryIncomplete || rawAtr?.IsUsableAt(state.Contract, at) != true)
            {
                // Report the missing input explicitly. The source owner must block new entries and retain/protect exposure.
                var reason = state.HistoryIncomplete ? "ITI.CANDIDATE.ATR_HISTORY_UNVERIFIED" : "ITI.CANDIDATE.ATR_UNAVAILABLE";
                state = state with { Sequence = sequence, SourceId = sourceId, EventNs = eventNs, Price = price, RawAtr = rawAtr, HistoryIncomplete = true };
                return new(StreamId, sequence, false, false, state.Native, reason);
            }
            threshold = Math.Max(10, rawAtr.Value);
        }
        var bootstrap = state.Native is null;
        var published = FuturesItiSignalCompute.TryComputeCandidate(state.Contract, state.SessionDate, at, price,
            threshold, state.Native, out var next);
        state = state with { Sequence = sequence, SourceId = sourceId, EventNs = eventNs, Price = price,
            RawAtr = rawAtr, Native = published ? next : state.Native };
        return new(StreamId, sequence, published, published && bootstrap, state.Native, null);
    }
}

public sealed class EsMorningDetectorFactory : IEsMorningDetectorFactory
{
    public IEsMorningDetectorStream Restore(EsMorningDetectorCheckpoint checkpoint) => new EsMorningDetectorStream(checkpoint);
}
