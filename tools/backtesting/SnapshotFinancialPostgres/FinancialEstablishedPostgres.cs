using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Shared.Time;
namespace Ifm.SnapshotFinancialPostgres;

/// <summary>Owner-issued source/transaction pair. Database identity proof grants no trade authority.</summary>
public sealed class FinancialPostgresSourceProof
{
 readonly FinancialEstablishedPostgres owner;
 internal FinancialPostgresSourceProof(FinancialEstablishedPostgres owner)=>this.owner=owner;
 public IPostgresEventTransaction Transactions=>owner;
 public Guid RunId=>owner.RunId;
 public long Generation=>owner.Generation;
 public SnapshotPostgresIdentity Identity=>owner.VerifiedIdentity;
 public void Validate()=>owner.RequireVerified();
}

/// <summary>One original physical transaction source/pool for readiness, ordinary and established work.
/// Generic SnapshotBoundPostgres remains unchanged. Actual financial root integration is a separate gate.</summary>
public sealed partial class FinancialEstablishedPostgres:IPostgresEventTransaction,IAsyncDisposable
{
 readonly FinancialSharedPostgresPool pool;readonly FinancialPostgresWorkGate gate;readonly AttemptSupervisor owner;
 readonly RuntimeBindingRequest request;
 public SnapshotBoundPostgres AdmissionVerificationSource{get;}
 public FinancialPostgresSourceProof SourceProof{get;}
 public Guid RunId=>request.RunId;
 public long Generation=>request.Generation;
 public SnapshotPostgresIdentity VerifiedIdentity=>AdmissionVerificationSource.VerifiedIdentity??throw new InvalidOperationException("FINANCIAL.DB.SOURCE_NOT_VERIFIED");
 public (int Normal,int Observer,int Pending) Active=>pool.Active;
 FinancialEstablishedPostgres(FinancialSharedPostgresPool pool,SnapshotBoundPostgres source,FinancialPostgresWorkGate gate,AttemptSupervisor owner,RuntimeBindingRequest request)
 {this.pool=pool;AdmissionVerificationSource=source;this.gate=gate;this.owner=owner;this.request=request;SourceProof=new(this);}
 public static async Task<FinancialEstablishedPostgres> CreateVerifiedAsync(IPostgresEventTransaction actual,AttemptSupervisor originalOwner,
  RuntimeBindingRequest request,IWorkerEpochProtocol actualControl,TimeProvider actualBusinessClock,CancellationToken token=default)
 {
  if(actual is not PostgresEventTransaction)throw new InvalidDataException("FINANCIAL.DB.ORIGINAL_RAW_TRANSACTION_REQUIRED");
  var target=request.Validate();
  if(actualBusinessClock is not IMessageFrameClockIdentity clock||originalOwner.Identity.RunId!=request.RunId||originalOwner.Identity.Generation!=request.Generation||
   originalOwner.Identity.SubmittedRequestSha256!=request.RequestSha256)
   throw new InvalidDataException("FINANCIAL.DB.EXACT_RESOURCE_CLOCK_SUBJECT_REQUIRED");
  var gate=new FinancialPostgresWorkGate(originalOwner,actualControl,clock);
  await actualControl.RequireAsync(WorkerEpochEffect.Startup,token).ConfigureAwait(false);originalOwner.RequireAdmission();
  var pool=new FinancialSharedPostgresPool(actual,originalOwner.Profile);
  var source=new SnapshotBoundPostgres(pool,originalOwner,request);
  var observed=await source.VerifyAsync(token).ConfigureAwait(false);
  if(observed.Database!=target.PostgresDatabase||observed.Principal!=target.RuntimePrincipal)throw new InvalidDataException("FINANCIAL.DB.ACTUAL_SOURCE_MISMATCH");
  return new(pool,source,gate,originalOwner,request);
 }
 internal void RequireVerified(){gate.RequireOriginal();_=VerifiedIdentity;}
 public void RequireOwnerBinding(AttemptSupervisor originalOwner,RuntimeBindingRequest selected)
 {RequireVerified();if(!ReferenceEquals(owner,originalOwner)||selected!=request)throw new InvalidDataException("FINANCIAL.DB.ORIGINAL_OWNER_BINDING_REQUIRED");}
 public ValueTask<FinancialPostgresWorkPermit> RegisterOriginalWorkAsync(Guid id,Task actualLifetime,WorkerEpochEffect effect,CancellationToken token=default)
 {RequireVerified();return gate.RegisterAsync(id,actualLifetime,effect,token);}
 public Task<T> RunRegisteredWorkAsync<T>(FinancialPostgresWorkPermit permit,Func<CancellationToken,Task<T>> work,CancellationToken token=default)
 {RequireVerified();return gate.RunRegisteredAsync(permit,work,token);}
 public ValueTask<IDisposable> BindCurrentEstablishedFrameAsync(FinancialPostgresWorkPermit permit,CancellationToken token=default)
 {RequireVerified();return gate.BindCurrentFrameAsync(permit,token);}
 public bool IsOriginalPretradeCleanupScope=>gate.IsOriginalPretradeCleanupScope;
 public bool IsOriginalAmbientPretradeCleanupScope=>gate.IsOriginalAmbientPretradeCleanupScope;
 public Task<T> RunUnadmittedCleanupAsync<T>(Func<CancellationToken,Task<T>> work,CancellationToken token=default)
 {RequireVerified();return gate.RunUnadmittedCleanupAsync(work,token);}
 public ValueTask<IDisposable> BindCurrentPretradeCleanupFrameAsync(CancellationToken token=default)
 {RequireVerified();return gate.BindCurrentPretradeCleanupFrameAsync(token);}
 public Task<T> ExecuteOnceAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> work,CancellationToken token=default)
 {RequireVerified();RequireNotReadOnlyCleanupWrite();return gate.ExecuteAsync(ct=>pool.ExecuteOnceAsync(work,ct),token);}
 public Task<T> ExecuteAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> work,CancellationToken token=default)
 {RequireVerified();RequireNotReadOnlyCleanupWrite();return gate.ExecuteAsync(ct=>pool.ExecuteAsync(work,ct),token);}
 public Task<T> ExecuteReadOnlySnapshotAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> work,CancellationToken token=default)
 {RequireVerified();return gate.ExecuteAsync(ct=>pool.ExecuteReadOnlySnapshotAsync(work,ct),token);}
 public ValueTask DisposeAsync()
 {gate.DisposeAfterJoin();if(owner.Snapshot() is{UnjoinedEffects:>0} or{UntrackedPhysicalEffects:true})throw new InvalidOperationException("FINANCIAL.DB.UNJOINED_OWNER_RETAINED");pool.Dispose();return ValueTask.CompletedTask;}
}
