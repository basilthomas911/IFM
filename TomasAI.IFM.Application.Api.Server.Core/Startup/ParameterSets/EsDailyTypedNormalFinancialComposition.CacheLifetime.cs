namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

public sealed partial class EsDailyTypedNormalFinancialComposition
{
 readonly SemaphoreSlim financialCacheLifecycle=new(1,1);
 IDisposable? financialCacheSchedule;
 int financialCacheDirty=1,financialCacheStopped;
 string? financialCacheRefreshFailure;
 public string? CachedFinancialRefreshFailure=>Volatile.Read(ref financialCacheRefreshFailure);

 /// <summary>Explicit setup only. The existing owner scheduler runs cold refresh work in its
 /// frozen logical timer frame, independently of strategy calls. No schedule starts in construction.</summary>
 public async ValueTask StartFinancialCacheAsync(CancellationToken materialLifetime)
 {
  await financialCacheLifecycle.WaitAsync(materialLifetime).ConfigureAwait(false);
  try{
   if(Volatile.Read(ref financialCacheStopped)!=0)throw new InvalidOperationException("ES_DAILY.CACHED_FINANCIAL.ALREADY_RETIRED");
   if(financialCacheSchedule is not null)return;
   await RefreshCachedFinancialStateAsync(materialLifetime).ConfigureAwait(false);
   // An explicit setup refresh may already own the deduplicated read. Startup
   // joins that attempt before admitting source time; it does not launch a second read.
   await cachedFinancialRefresh.WaitAsync(materialLifetime).ConfigureAwait(false);
   cachedFinancialRefresh.Release();
   Volatile.Write(ref financialCacheDirty,0);
   financialCacheSchedule=resources.Replay.Scheduler.Schedule("EsDailySnapshot.FinancialCache",TimeSpan.FromSeconds(1),
    TimeSpan.FromSeconds(1),RefreshScheduledFinancialCacheAsync);
  }finally{financialCacheLifecycle.Release();}
 }

 /// <summary>Material callback is a RAM invalidation signal, never a readback or projection.</summary>
 public void NotifyFinancialChanged()
 {
  FinancialCache.InvalidateForKnownChange();Volatile.Write(ref financialCacheDirty,1);
 }

 async ValueTask RefreshScheduledFinancialCacheAsync(CancellationToken token)
 {
  if(Volatile.Read(ref financialCacheStopped)!=0)return;
  if(ObservedFinancialClosure){await StopFinancialCacheAsync(token).ConfigureAwait(false);return;}
  var now=checked((resources.Replay.Clock.GetUtcNow().UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100);
  if(Volatile.Read(ref financialCacheDirty)==0&&!FinancialCache.RefreshPending&&CachedFinancialValidUntilNs is{} expires&&expires>now+1000000000L)return;
  Interlocked.Exchange(ref financialCacheDirty,0);
  try{await RefreshCachedFinancialStateAsync(token).ConfigureAwait(false);Volatile.Write(ref financialCacheRefreshFailure,null);}
  catch(OperationCanceledException)when(token.IsCancellationRequested){throw;}
  catch(Exception error){Volatile.Write(ref financialCacheRefreshFailure,error.GetType().Name);Volatile.Write(ref financialCacheDirty,1);}
 }

 /// <summary>Only actual financial closure stops this owner; UI Stop never calls it.</summary>
 public async ValueTask StopFinancialCacheAsync(CancellationToken token)
 {
  if(!ObservedFinancialClosure)throw new InvalidOperationException("ES_DAILY.CACHED_FINANCIAL.FINANCIAL_OWNER_RETAINED");
  await financialCacheLifecycle.WaitAsync(token).ConfigureAwait(false);
  try{
   Volatile.Write(ref financialCacheStopped,1);financialCacheSchedule?.Dispose();financialCacheSchedule=null;
   resources.Paper.RamFinancialStateChanged-=NotifyFinancialChanged;
   Volatile.Write(ref financialCacheDirty,0);Volatile.Write(ref financialCacheRefreshFailure,null);
   await cachedFinancialRefresh.WaitAsync(token).ConfigureAwait(false);
   try{FinancialCache.Invalidate();}finally{cachedFinancialRefresh.Release();}
  }finally{financialCacheLifecycle.Release();}
 }
}


