using System.Collections.Immutable;
namespace TomasAI.IFM.Application.Backtesting.Control;
/// <summary>Cold prepared normal fifteen-second display samples, never strategy inputs.</summary>
public sealed record BacktestingPreparedEsBar(long BarDateNs,long AvailableNs,decimal Close,double UpTrendTrigger,double DownTrendTrigger);
public sealed record BacktestingPreparedEsBarSource(BacktestingPreparedProvenance Provenance,ImmutableArray<BacktestingPreparedEsBar> Bars);
public interface IBacktestingResidentBarHistory { BacktestingPreparedEsBarSource? EsBarHistory { get; } }
