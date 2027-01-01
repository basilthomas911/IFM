using System.Collections.Immutable;
using TomasAI.IFM.Application.Backtesting.Control;
namespace TomasAI.IFM.Application.Backtesting.Resident.Runner;
public sealed partial class BacktestingTypedPreparedWorkflowRunner
{
 // Shares already decoded immutable data. Each Run owns only its own consumed cursor.
 sealed class SourceTrades(ImmutableArray<DecodedRow> source,BacktestingPreparedEsBarSource? esBarHistory,BacktestingPreparedPresentationHistory? presentationHistory):IBacktestingResidentSourceTrades,IBacktestingResidentBarHistory,IBacktestingResidentPresentationHistory,IBacktestingResidentSourceSignals
 {
  public BacktestingPreparedEsBarSource? EsBarHistory=>esBarHistory;
  public BacktestingPreparedPresentationHistory? PresentationHistory=>presentationHistory;
  readonly BacktestingResidentSignalBuffer signals=new();
  public int SignalCount=>signals.SignalCount;
  public BacktestingResidentSourceSignal SignalAt(int index)=>signals.SignalAt(index);
  public void Signal(long ordinal,long generated,long sequence,string clock,double price,string mode,string trend)=>signals.Append(new(ConsumedRows-1,ordinal,generated,sequence,clock,price,mode,trend));
  int consumed;
  public int RowCount=>source.Length;
  public int ConsumedRows=>Volatile.Read(ref consumed);
  public void ConsumedOne()=>Volatile.Write(ref consumed,consumed+1);
  public BacktestingResidentSourceTrade? TradeAt(int index)
  {
   if((uint)index>=(uint)ConsumedRows)throw new ArgumentOutOfRangeException(nameof(index));
   var row=source[index];return row.Kind==BacktestingPreparedReplayKind.Trade?new(row.OriginalSequence,row.EventNs,row.AvailableNs,row.Price):null;
  }
 }
}
