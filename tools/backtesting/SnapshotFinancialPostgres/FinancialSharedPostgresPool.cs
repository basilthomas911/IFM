using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Storage.EventSourceDb;
namespace Ifm.SnapshotFinancialPostgres;

/// <summary>All routes share the same raw transaction/connection-string pool and finite lane gates.</summary>
internal sealed class FinancialSharedPostgresPool:IPostgresEventTransaction,IDisposable
{
 readonly object lifecycle=new();readonly IPostgresEventTransaction actual;readonly SemaphoreSlim normal,observers;readonly int bound;
 int pending,normalActive,observerActive,disposed;
 public FinancialSharedPostgresPool(IPostgresEventTransaction actual,SupervisionProfile profile)
 {ArgumentNullException.ThrowIfNull(actual);profile.Validate();this.actual=actual;bound=profile.QueueItems;
  normal=new(profile.DatabaseConnections-profile.Chart.Connections,profile.DatabaseConnections-profile.Chart.Connections);
  observers=new(profile.Chart.Connections,profile.Chart.Connections);}
 public (int Normal,int Observer,int Pending) Active{get{lock(lifecycle)return(normalActive,observerActive,pending);}}
 async Task<T> Run<T>(Func<IPostgresEventTransaction,CancellationToken,Task<T>> call,bool readOnly,CancellationToken token)
 {
  lock(lifecycle){ObjectDisposedException.ThrowIf(disposed!=0,this);if(pending>=bound)throw new InvalidOperationException("FINANCIAL.DB.POOL_QUEUE_BOUND");pending++;}
  var lane=readOnly?observers:normal;
  try{await lane.WaitAsync(token).ConfigureAwait(false);}catch{lock(lifecycle)pending--;throw;}
  lock(lifecycle){if(readOnly)observerActive++;else normalActive++;pending--;}
  try{token.ThrowIfCancellationRequested();return await call(actual,token).ConfigureAwait(false);}
  finally{lock(lifecycle){if(readOnly)observerActive--;else normalActive--;lane.Release();}}
 }
 public Task<T> ExecuteOnceAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> work,CancellationToken token=default)
  =>Run((source,ct)=>source.ExecuteOnceAsync(work,ct),false,token);
 public Task<T> ExecuteAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> work,CancellationToken token=default)
  =>Run((source,ct)=>source.ExecuteAsync(work,ct),false,token);
 public Task<T> ExecuteReadOnlySnapshotAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> work,CancellationToken token=default)
  =>Run((source,ct)=>source.ExecuteReadOnlySnapshotAsync(work,ct),true,token);
 public void Dispose()
 {lock(lifecycle){if((normalActive,observerActive,pending) is not(0,0,0))throw new InvalidOperationException("FINANCIAL.DB.PHYSICAL_POOL_NOT_JOINED");
  if(disposed==0){disposed=1;normal.Dispose();observers.Dispose();}}}
}
