using System.Collections.Immutable;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesBbSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
namespace TomasAI.IFM.Application.Backtesting.Control;

/// <summary>Normal backend-calculated display observations, prepared once and never evaluated by the strategy.</summary>
public sealed record BacktestingPreparedOutlookObservation(long AvailableNs,MarketOutlookReadModel Value);
public sealed record BacktestingPreparedBollingerObservation(long AvailableNs,FuturesBbSignalReadModel Value);
public sealed record BacktestingPreparedPresentationHistory(BacktestingPreparedProvenance Provenance,
 ImmutableArray<BacktestingPreparedOutlookObservation> Outlook,
 ImmutableArray<BacktestingPreparedBollingerObservation> Bollinger);
public interface IBacktestingResidentPresentationHistory
{BacktestingPreparedPresentationHistory? PresentationHistory{get;}}
