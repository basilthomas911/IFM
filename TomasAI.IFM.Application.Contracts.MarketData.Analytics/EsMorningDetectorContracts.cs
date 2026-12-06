using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;

namespace TomasAI.IFM.Domain.MarketData.Analytics.Shared.Morning;

public enum EsMorningDetectorKind { AtrFloor10, Fixed15 }
public sealed record EsMorningDetectorCheckpoint(EsMorningDetectorKind Kind, string Contract, DateOnly SessionDate,
    long Sequence, Guid SourceId, long EventNs, double Price, DailyItiAtrThreshold? RawAtr, FuturesItiSignalV2ReadModel? Native,
    bool HistoryIncomplete = false);
public sealed record EsMorningDetectorObservation(string StreamId, long Sequence, bool Published, bool Bootstrap,
    FuturesItiSignalV2ReadModel? Native, string? UnavailableReason);

public interface IEsMorningDetectorStream
{
    string StreamId { get; }
    EsMorningDetectorCheckpoint Snapshot();
    EsMorningDetectorObservation Advance(long sequence, Guid sourceId, long eventNs, double price, DailyItiAtrThreshold? rawAtr);
    decimal? ProjectExtension(DateTime atUtc, decimal price);
}

public interface IEsMorningDetectorFactory
{
    IEsMorningDetectorStream Restore(EsMorningDetectorCheckpoint checkpoint);
}
