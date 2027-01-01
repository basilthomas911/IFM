using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
namespace TomasAI.IFM.Domain.MarketData.Analytics.FuturesAtrSignal.Command.EventProjector;
/// <summary>Facts-only callback after actual cache publication. Failures cannot stop accepted analytics persistence.</summary>
public static class FuturesAtrSourcePublication
{
 static long failures;public static long ObserverFailures=>Interlocked.Read(ref failures);
 public static void Publish(FuturesAtrSignalGeneratedEvent source,IEnumerable<IFuturesAtrSourceObserver>? observers,TimeProvider? clock)
 {
  if(observers is null)return;var at=(clock??TimeProvider.System).GetUtcNow();
  var observation=new FuturesAtrSourceObservation(source.Id,source.EventId,source.FuturesAtrSignal,
   source.FuturesAtrCheckpoint is {} checkpoint&&checkpoint.LastIntervalEndUtc!=default?checkpoint.LastIntervalEndUtc:null,
   source.CreatedOn,source.ReceivedOn,at,at);
  foreach(var observer in observers)try{observer.Observe(observation);}catch(Exception){Interlocked.Increment(ref failures);}
 }
}
