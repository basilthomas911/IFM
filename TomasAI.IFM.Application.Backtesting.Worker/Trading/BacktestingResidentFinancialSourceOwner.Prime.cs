using TomasAI.IFM.Application.Backtesting.Control;
namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;
public sealed partial class BacktestingResidentFinancialSourceOwner
{
 BacktestingPreparedReplayRecord[] primedRows=[];
 int primedReplayIndex,primeStarted;
 bool primingPrefix,replayingPrefix;
 /// <summary>Actual original source prefix, once, after source activation and before Paper admission.
 /// Later exact C# warmup visits verify these actual receipts; they never reapply/ACK native input or evaluate strategy.</summary>
 public async Task PrimePrefixAsync(IReadOnlyList<BacktestingPreparedReplayRecord> prefix,CancellationToken token)
 {
  MaterialLifetime.ThrowIfCancellationRequested();token.ThrowIfCancellationRequested();
  if(token!=MaterialLifetime||settings.PreparedPrefixLastOrdinal<=0||prefix.Count==0||prefix.Count>frames.Length||prefix[^1].Ordinal!=settings.PreparedPrefixLastOrdinal||
     nextFrame!=0||currentFrame is not null||currentRow is not null||Interlocked.CompareExchange(ref primeStarted,1,0)!=0)
   throw new InvalidOperationException("BACKTEST.SOURCE.EXACT_SINGLE_USE_PREFIX_REQUIRED");
  primingPrefix=true;
  try{
   foreach(var row in prefix){await BeforeSourceAsync(row,token).ConfigureAwait(false);await AfterSourceAsync(row,token).ConfigureAwait(false);}
   var actual=resources.Native.Acknowledged;
   if(prefix.Any(row=>!actual.Any(a=>a.OriginalRawOrdinal==(ulong)row.OriginalSequence&&a.EventNs==row.EventNs&&a.ReceiveNs==row.ReceiveNs&&a.AvailableNs==row.AvailableNs)))throw new InvalidDataException("BACKTEST.SOURCE.ACTUAL_PREFIX_ACK_REQUIRED");
   primedRows=prefix.ToArray();
  }catch(Exception error){Failed(error);throw;}finally{primingPrefix=false;}
 }
}
