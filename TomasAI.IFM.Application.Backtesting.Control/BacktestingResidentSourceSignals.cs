using System.Collections.Immutable;
namespace TomasAI.IFM.Application.Backtesting.Control;
/// <summary>Actual native ITI facts, independent of routing and workflow rows.</summary>
public readonly record struct BacktestingResidentSourceSignal(int SourceIndex,long OriginalOrdinal,long GeneratedNs,long NativeSequence,string Clock,double Price,string Mode,string Trend);
public interface IBacktestingResidentSourceSignals { bool HasSignalCoverage=>true; int SignalCount{get;} BacktestingResidentSourceSignal SignalAt(int index); }
/// <summary>Single producer, readonly consumers. Published slots never change.</summary>
public sealed class BacktestingResidentSignalBuffer:IBacktestingResidentSourceSignals
{
 const int ChunkSize=128;BacktestingResidentSourceSignal[][] chunks=[];int count;
 public int SignalCount=>Volatile.Read(ref count);
 public void Append(BacktestingResidentSourceSignal signal)
 {
  var index=count;var segment=index/ChunkSize;if(segment==chunks.Length){var next=new BacktestingResidentSourceSignal[chunks.Length+1][];Array.Copy(chunks,next,chunks.Length);next[^1]=new BacktestingResidentSourceSignal[ChunkSize];Volatile.Write(ref chunks,next);}
  chunks[segment][index%ChunkSize]=signal;Volatile.Write(ref count,index+1);
 }
 public BacktestingResidentSourceSignal SignalAt(int index){if((uint)index>=(uint)SignalCount)throw new ArgumentOutOfRangeException(nameof(index));return Volatile.Read(ref chunks)[index/ChunkSize][index%ChunkSize];}
}
public static class BacktestingResidentSignalCapture
{
 /// <summary>Cold Save boundary only. Never regenerates ITIs or executes strategy work.</summary>
 public static ImmutableArray<BacktestingResidentSourceSignal> Capture(BacktestingResidentRuntimeView? view)
 {
  if(view?.SourceProgress is not{} progress||progress.Source is not IBacktestingResidentSourceSignals source||!source.HasSignalCoverage)return default;
  var count=progress.ConsumedSignals;if(count<0||count>source.SignalCount)throw new InvalidDataException("BACKTEST.RESIDENT.SIGNAL_CURSOR_INVALID");var result=ImmutableArray.CreateBuilder<BacktestingResidentSourceSignal>(count);
  for(var i=0;i<count;i++){var signal=source.SignalAt(i);if(signal.SourceIndex<0||signal.SourceIndex>=progress.ConsumedRows)throw new InvalidDataException("BACKTEST.RESIDENT.SIGNAL_SOURCE_CUT_INVALID");result.Add(signal);}return result.MoveToImmutable();
 }
}
