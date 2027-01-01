using TomasAI.IFM.Application.MarketData.Contracts.Historical;

namespace TomasAI.IFM.Application.Backtesting.MarketData;

public sealed partial class ReplaySeedHostServices
{
    public override async Task<TomasAI.IFM.Shared.MarketData.Contracts.EconomicCalendarEntry[]> ReadEconomicCalendarAsync(DateOnly fromInclusive,DateOnly toInclusive,
        string[]? countryCodes,CancellationToken cancellationToken=default)
        => (await (referenceData?.Source??throw new ReplayNoCoverageException("OriginalEconomicCalendarSource")).GetAsync(fromInclusive,toInclusive,
            countryCodes?.ToHashSet(StringComparer.OrdinalIgnoreCase),cancellationToken).ConfigureAwait(false)).ToArray();
    public override Task<TomasAI.IFM.Shared.MarketData.Contracts.TreasuryCurveSnapshot?> ReadTreasuryCurveAsync(DateOnly asOfDate,CancellationToken cancellationToken=default)
        => (referenceData?.Source??throw new ReplayNoCoverageException("OriginalTreasurySource")).GetLatestAsync(asOfDate,cancellationToken);
    public override async Task<TomasAI.IFM.Shared.MarketData.Contracts.TreasuryCurveSnapshot[]> ReadTreasuryCurvesAsync(DateOnly fromInclusive,DateOnly toInclusive,CancellationToken cancellationToken=default)
        => (await (referenceData?.Source??throw new ReplayNoCoverageException("OriginalTreasurySource")).GetRangeAsync(fromInclusive,toInclusive,cancellationToken).ConfigureAwait(false)).ToArray();
    public override Task<TomasAI.IFM.Application.MarketData.Pricing.TreasuryPricingResult> WarmTreasuryPricingAsync(CancellationToken cancellationToken=default)
        => (referenceData??throw new ReplayNoCoverageException("NormalTreasuryPricingOwner")).WarmTreasury(cancellationToken);
    public override Task<TomasAI.IFM.Application.MarketData.Contracts.InstrumentDefinitionSnapshot> RefreshInstrumentDefinitionsAsync(CancellationToken cancellationToken = default)
        => (referenceRefresh?.Invoke() ?? throw new ReplayNoCoverageException("AuthoredInstrumentDefinitionRefresh")).RefreshAsync(cancellationToken);
    public override Task<DateTimeOffset?> GetHistoricalAvailableEndAsync(MarketDataHistoricalRequest request, CancellationToken cancellationToken = default)
        => (historical?.Invoke() ?? throw new ReplayNoCoverageException("AuthoredHistoricalProvider")).GetAvailableEndAsync(request,cancellationToken).AsTask();
    public override Task<MarketDataHistoricalEstimate> EstimateHistoricalAsync(MarketDataHistoricalRequest request, CancellationToken cancellationToken = default)
        => (historical?.Invoke() ?? throw new ReplayNoCoverageException("AuthoredHistoricalProvider")).EstimateAsync(request,cancellationToken).AsTask();
    public override Task<HistoricalDataLoaderState> LoadHistoricalAsync(MarketDataHistoricalRequest request, CancellationToken cancellationToken = default)
        => (historyLoader?.Invoke() ?? throw new ReplayNoCoverageException("RunOwnedNormalHistoricalLoader")).ExecuteAsync(request,cancellationToken).AsTask();
}
