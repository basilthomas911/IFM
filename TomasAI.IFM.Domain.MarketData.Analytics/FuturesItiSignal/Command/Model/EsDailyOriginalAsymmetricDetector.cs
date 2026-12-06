using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;

namespace TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model;

public sealed class EsDailyOriginalAsymmetricDetector : IEsDailyNativeDetector
{
    public string Policy => EsDailyOriginalAsymmetricCompute.Policy;
    public FuturesItiSignalV2ReadModel? Advance(string contract, DateOnly date, DateTime atUtc, double price,
        double threshold, FuturesItiSignalV2ReadModel? previous)
        => EsDailyOriginalAsymmetricCompute.TryComputeCandidate(contract, date, atUtc, price, threshold, previous, out var next) ? next : null;
}
