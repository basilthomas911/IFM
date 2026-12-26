using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Storage.EventSourceDb;
namespace TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
public sealed record SnapshotPostgresIdentity(string Database,string Principal,int ConnectionLimit,bool Superuser,bool ReadOnlyServer);
/// <summary>Actual source transaction owner, finite pooled admissions and physically tracked operations.</summary>
public sealed class SnapshotBoundPostgres:IPostgresEventTransaction
{
 readonly IPostgresEventTransaction actual;readonly AttemptSupervisor owner;readonly BoundedPool normal,observers;readonly SnapshotPostgresIdentity expected;readonly SemaphoreSlim normalReserve;int verified;
 public SnapshotBoundPostgres(IPostgresEventTransaction actual,AttemptSupervisor owner,string database,string principal):this(actual,owner,database,principal,null){}
 public SnapshotBoundPostgres(IPostgresEventTransaction actual,AttemptSupervisor owner,RuntimeBindingRequest request):this(actual,owner,request.Validate().PostgresDatabase,request.Validate().RuntimePrincipal,request){}
 SnapshotBoundPostgres(IPostgresEventTransaction actual,AttemptSupervisor owner,string database,string principal,RuntimeBindingRequest? request)
 {
  ArgumentNullException.ThrowIfNull(actual);ArgumentNullException.ThrowIfNull(owner);
  if(request is not null){var selected=request.Validate();if(owner.Identity.RunId!=request.RunId||owner.Identity.Generation!=request.Generation||owner.Identity.SubmittedRequestSha256!=request.RequestSha256||database!=selected.PostgresDatabase||principal!=selected.RuntimePrincipal)throw new InvalidDataException("SNAPSHOT.STORAGE.DERIVED_BINDING_SUBJECT");}
  else if(!System.Text.RegularExpressions.Regex.IsMatch(database,"^ifm_snapshot_run_[0-9a-f]{32}$")||!System.Text.RegularExpressions.Regex.IsMatch(principal,"^ifm_snapshot_role_[0-9a-f]{32}$"))throw new InvalidDataException("SNAPSHOT.STORAGE.OWNED_IDENTITY");
  this.actual=actual;this.owner=owner;expected=new(database,principal,owner.Profile.DatabaseConnections,false,false);
  normal=new(owner, false);observers=new(owner,true);normalReserve=new(owner.Profile.DatabaseConnections-owner.Profile.Chart.Connections,owner.Profile.DatabaseConnections-owner.Profile.Chart.Connections);
 }
 public Guid? RunId=>owner.Identity.RunId;public long? Generation=>owner.Identity.Generation;public SnapshotPostgresIdentity? VerifiedIdentity=>Volatile.Read(ref verified)==1?expected:null;
 public (int NormalActive,int ObserverActive) Active=>(normal.Active,observers.Active);
 public async Task<SnapshotPostgresIdentity> VerifyAsync(CancellationToken token=default)
 {
  return await owner.RunIoAsync(async physical=>{using var lease=await AcquireNormal(physical);return await actual.ExecuteReadOnlySnapshotAsync(async(tx,ct)=>{
   var rows=await tx.QueryAsync("SELECT current_database(),current_user,rolconnlimit,rolsuper,pg_is_in_recovery() FROM pg_roles WHERE rolname=current_user",[],r=>new SnapshotPostgresIdentity(r.GetString(0),r.GetString(1),r.GetInt32(2),r.GetBoolean(3),r.GetBoolean(4)),ct,new(TimeSpan.FromSeconds(owner.Profile.IoSeconds)));
   var identity=rows.SingleOrDefault();if(identity!=expected){owner.FailResource("SNAPSHOT.STORAGE.SOURCE_OR_SERVER_CAP_MISMATCH");throw new InvalidDataException("SNAPSHOT.STORAGE.SOURCE_OR_SERVER_CAP_MISMATCH");}Volatile.Write(ref verified,1);return identity;
  },physical);},token).ConfigureAwait(false);
 }
 async Task<T> Execute<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> operation,bool readOnly,bool once,CancellationToken token)
 {
  ArgumentNullException.ThrowIfNull(operation);if(Volatile.Read(ref verified)==0)throw new InvalidOperationException("SNAPSHOT.STORAGE.NOT_QUALIFIED");
  return await owner.RunIoAsync(async physical=>{using var lease=await(readOnly?observers.AcquireAsync(physical):AcquireNormal(physical));
   // Verification belongs to provisioning/readiness, never every signal.
   return readOnly?await actual.ExecuteReadOnlySnapshotAsync(operation,physical):once?await actual.ExecuteOnceAsync(operation,physical):await actual.ExecuteAsync(operation,physical);
  },token).ConfigureAwait(false);
 }
 async ValueTask<IDisposable> AcquireNormal(CancellationToken token)
 {
  await normalReserve.WaitAsync(token).ConfigureAwait(false);
  try {var lease=await normal.AcquireAsync(token);return new WorkLease<IDisposable>(lease,()=>{lease.Dispose();normalReserve.Release();});}
  catch {normalReserve.Release();throw;}
 }
 public Task<T> ExecuteOnceAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> operation,CancellationToken token=default)=>Execute(operation,false,true,token);
 public Task<T> ExecuteAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> operation,CancellationToken token=default)=>Execute(operation,false,false,token);
 public Task<T> ExecuteReadOnlySnapshotAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> operation,CancellationToken token=default)=>Execute(operation,true,true,token);
}
