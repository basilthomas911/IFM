using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.MarketData.Recovery;

namespace TomasAI.IFM.Application.Backtesting.Worker.MarketData;

/// <summary>Offline runs cannot acquire a missing historical closing quote from
/// a provider. Ordinary recorded quote delivery and trade flattening remain
/// unchanged; unsupported recovery must retain its missing-evidence outcome.</summary>
public sealed class ReplayPositionClosingQuoteSource : IPositionClosingQuoteSource
{
    public Task<AcquiredPositionClosingQuote?> AcquireAsync(PositionClosingInstrument instrument,
        DateOnly date, DateTime boundaryUtc, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromException<AcquiredPositionClosingQuote?>(
            new ReplayNoCoverageException("RecordedPositionClosingQuoteRecovery"));
    }
}
