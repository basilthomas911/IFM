namespace TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
/// <summary>The qualified actual native owner synchronizes CLOCK before financial timers.
/// This port does not acknowledge raw inputs or grant startup/order permission.</summary>
public interface ISnapshotFinancialNativeClockObserver
{
 SnapshotFinancialClock OriginalClock{get;}
 Guid RunId{get;}
 Guid WorkerGeneration{get;}
 ValueTask SynchronizeClockBeforeInstantAsync(long originalNanoseconds,CancellationToken physicalCancellation);
}
public sealed partial class SnapshotFinancialClock
{
 ISnapshotFinancialNativeClockObserver? nativeClockObserver;
 public void BindOriginalNativeClockObserver(ISnapshotFinancialNativeClockObserver actual)
 {
  ArgumentNullException.ThrowIfNull(actual);
  lock(gate){ObjectDisposedException.ThrowIf(disposed||lifetime.IsCancellationRequested,this);
   if(!ReferenceEquals(actual.OriginalClock,this)||actual.RunId!=RunId||actual.WorkerGeneration!=Generation||nativeClockObserver is not null||observed||advancing||timers.Count!=0||failure is not null)
    throw new InvalidOperationException("SNAPSHOT.FINANCIAL_CLOCK.ORIGINAL_NATIVE_BINDING_BEFORE_TIMERS_REQUIRED");
   nativeClockObserver=actual;
  }
 }
 public void RequireOriginalNativeClockObserver(ISnapshotFinancialNativeClockObserver actual)
 {
  lock(gate){ObjectDisposedException.ThrowIf(disposed||lifetime.IsCancellationRequested,this);if(!ReferenceEquals(nativeClockObserver,actual)||!ReferenceEquals(actual.OriginalClock,this)||actual.RunId!=RunId||actual.WorkerGeneration!=Generation||failure is not null)throw new InvalidOperationException("SNAPSHOT.FINANCIAL_CLOCK.ACTUAL_NATIVE_OWNER_REQUIRED");}
 }
 async ValueTask AcknowledgeNativeBeforeInstantAsync(long actualNs,CancellationToken token)
 {
  token.ThrowIfCancellationRequested();var observer=nativeClockObserver;
  if(observer is null)return; // Old constructors/default behavior remain compatible.
  RequireOriginalNativeClockObserver(observer);
  await observer.SynchronizeClockBeforeInstantAsync(actualNs,token).ConfigureAwait(false);
  token.ThrowIfCancellationRequested();
 }
}
