namespace TomasAI.IFM.Application.Backtesting.Control;
internal static partial class BacktestingResidentDisplayProjection
{
 sealed record SourceSignalGraphPoint(string Identity,double UtcSeconds,double Price,string Direction,string Tooltip);
 static SourceSignalGraphPoint[]? IndependentSignals(BacktestingResidentOutput output)
 {
  IEnumerable<BacktestingResidentSourceSignal> actual;
  if(!output.SourceSignals.IsDefault)actual=output.SourceSignals;
  else if(output.RuntimeView?.SourceProgress is{} progress&&progress.Source is IBacktestingResidentSourceSignals source&&source.HasSignalCoverage){
   if(progress.ConsumedSignals<0||progress.ConsumedSignals>source.SignalCount)throw new BacktestingControlFailure(409,"BACKTEST.RESIDENT.SIGNAL_CURSOR_INVALID");
   actual=Enumerable.Range(0,progress.ConsumedSignals).Select(source.SignalAt).Where(s=>s.SourceIndex>=0&&s.SourceIndex<progress.ConsumedRows);
  }
  else return null;
  var epoch=(output.SourceEpoch??output.RuntimeView?.SourceEpoch)?.ToString("D")??output.Run.RunId.ToString("D");
  return actual.Where(s=>double.IsFinite(s.Price)&&s.Price>0&&s.Mode is "TrendDirectionChanged" or "TrendOvershootExtended" or "TrendOvershootReversal")
   .Select(s=>new SourceSignalGraphPoint($"iti:{epoch}:{s.Clock}:{s.OriginalOrdinal}:{s.NativeSequence}",s.GeneratedNs/1_000_000_000d,s.Price,s.Mode switch{"TrendOvershootExtended"=>"OvershootExtended","TrendOvershootReversal"=>"OvershootReversal",_=>s.Trend=="UpTrend"?"Up":"Down"},s.Clock+" ITI: "+s.Mode+"; "+s.Trend+"; native sequence "+s.NativeSequence+"; original source ordinal "+s.OriginalOrdinal+".")).ToArray();
 }
}
