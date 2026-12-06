using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;

namespace TomasAI.IFM.Domain.MarketData.Analytics.Shared;

/// <summary>Pure versioned native calculation; callers persist its checkpoints in their owning stream.</summary>
public interface IEsDailyNativeDetector
{
    string Policy { get; }
    FuturesItiSignalV2ReadModel? Advance(string contract, DateOnly date, DateTime atUtc, double price,
        double threshold, FuturesItiSignalV2ReadModel? previous);
}
