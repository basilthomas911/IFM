using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
namespace TomasAI.IFM.Domain.MarketData.Analytics.FuturesEmaSignal.Command.EventProjector;
public static class FuturesEmaSourcePublication
{
 static long failures;public static long ObserverFailures=>Interlocked.Read(ref failures);
 public static void Publish(FuturesEmaSignalGeneratedEvent source,IEnumerable<IFuturesEmaSourceObserver>? observers,TimeProvider? clock)
 {
  if(observers is null)return;var at=(clock??TimeProvider.System).GetUtcNow();
  var observation=new FuturesEmaSourceObservation(source.Id,source.EventId,source.FuturesEmaSignal,source.Observation,source.ReceivedOn,at,at,FuturesEmaSourceObservationKind.GeneratedCachePublication);
  foreach(var observer in observers)try{observer.Observe(observation);}catch(Exception){Interlocked.Increment(ref failures);}
 }
}
