using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Shared.Time;

namespace Ifm.SnapshotFinancialPostgres;

/// <summary>Original work identity, not an order grant. Only this owner can issue a permit.</summary>
public sealed class FinancialPostgresWorkPermit
{
 internal readonly FinancialPostgresWorkGate Owner;
 internal readonly Task Lifetime;
 internal readonly WorkerEpochEffect Effect;
 public Guid OriginalWorkId{get;}
 internal FinancialPostgresWorkPermit(FinancialPostgresWorkGate owner,Guid id,Task lifetime,WorkerEpochEffect effect)
 {Owner=owner;OriginalWorkId=id;Lifetime=lifetime;Effect=effect;}
}

/// <summary>Does not infer that a task is a real financial owner. The closed runtime must register its
/// actual source/callback/monitor lifetimes and qualify frame propagation before readiness.</summary>
internal sealed class FinancialPostgresWorkGate
{
 readonly object sync=new();readonly AttemptSupervisor owner;readonly IWorkerEpochProtocol control;
 readonly IMessageFrameClockIdentity clock;readonly Guid worker;readonly string domain;
 readonly Dictionary<Guid,FinancialPostgresWorkPermit> works=[];
 readonly Dictionary<Guid,(FinancialPostgresWorkPermit Permit,int Leases)> frames=[];
 readonly HashSet<Task> operations=[];readonly AsyncLocal<FinancialPostgresWorkPermit?> ambient=new();
 volatile bool disposed;
 public FinancialPostgresWorkGate(AttemptSupervisor owner,IWorkerEpochProtocol control,IMessageFrameClockIdentity clock)
 {
  if(owner.Identity.RunId is not{} run||run==Guid.Empty||owner.Identity.Generation is not>0||control.RunId!=run||control.Generation!=owner.Identity.Generation||
   clock.RunId!=run||clock.Generation is not{} generation||generation==Guid.Empty||string.IsNullOrWhiteSpace(clock.ClockDomainId))
   throw new InvalidDataException("FINANCIAL.DB.ORIGINAL_CONTROL_CLOCK_REQUIRED");
  this.owner=owner;this.control=control;this.clock=clock;worker=generation;domain=clock.ClockDomainId;
  RequireOriginal();
 }
 internal AttemptSupervisor Supervisor=>owner;
 internal void RequireOriginal()
 {
  ObjectDisposedException.ThrowIf(disposed,this);
  if(!ReferenceEquals(WorkerEpochProtocolScope.Current,control)||control.RunId!=owner.Identity.RunId||control.Generation!=owner.Identity.Generation||
   clock.RunId!=owner.Identity.RunId||clock.Generation!=worker||clock.ClockDomainId!=domain)
   throw new InvalidDataException("FINANCIAL.DB.ORIGINAL_SCOPE_CHANGED");
 }
 static bool Existing(WorkerEpochEffect effect)=>effect is WorkerEpochEffect.ReadSource or WorkerEpochEffect.AdvanceClock or
  WorkerEpochEffect.DispatchEstablished or WorkerEpochEffect.ReconcileAtCut or WorkerEpochEffect.Shutdown;
 public async ValueTask<FinancialPostgresWorkPermit> RegisterAsync(Guid id,Task originalLifetime,WorkerEpochEffect effect,CancellationToken token)
 {
  RequireOriginal();owner.RequireAdmission();
  if(id==Guid.Empty||originalLifetime is null||originalLifetime.IsCompleted||!Existing(effect)||control.AdmissionClosed||!control.BusinessAdmissionEstablished)
   throw new InvalidDataException("FINANCIAL.DB.ACTIVE_ORIGINAL_WORK_REQUIRED");
  await control.RequireAsync(effect,token).ConfigureAwait(false);
  lock(sync)
  {
   RequireOriginal();owner.RequireAdmission();if(control.AdmissionClosed||originalLifetime.IsCompleted)throw new InvalidOperationException("FINANCIAL.DB.REGISTRATION_CLOSED");
   if(works.TryGetValue(id,out var prior))
   {if(!ReferenceEquals(prior.Lifetime,originalLifetime)||prior.Effect!=effect)throw new InvalidDataException("FINANCIAL.DB.WORK_ID_CONFLICT");return prior;}
   if(works.Count>=owner.Profile.QueueItems)throw new InvalidOperationException("FINANCIAL.DB.WORK_ROSTER_BOUND");
   owner.TrackEstablishedEffect(originalLifetime);
   var permit=new FinancialPostgresWorkPermit(this,id,originalLifetime,effect);works.Add(id,permit);return permit;
  }
 }
 public bool IsOriginalPretradeCleanupScope
 {
  get{RequireOriginal();var permit=Current();if(permit is null||permit.Effect!=WorkerEpochEffect.ReconcileAtCut||control.BusinessAdmissionEstablished)return false;Check(permit);return true;}
 }
 // Attempt-lifetime resource ownership must not read a captured message clock frame.
 // Only the explicit original ambient cleanup permit identifies cleanup here; SQL's
 // Current()/frame fallback remains strict and unchanged.
 public bool IsOriginalAmbientPretradeCleanupScope
 {
  get{RequireOriginal();var permit=ambient.Value;if(permit is null||permit.Effect!=WorkerEpochEffect.ReconcileAtCut||control.BusinessAdmissionEstablished)return false;Check(permit);return true;}
 }
 public async Task<T> RunUnadmittedCleanupAsync<T>(Func<CancellationToken,Task<T>> work,CancellationToken token)
 {
  RequireOriginal();if(control.BusinessAdmissionEstablished)throw new InvalidOperationException("FINANCIAL.DB.PRETRADE_ONLY_CLEANUP_REQUIRED");
  var operation=new DeferredPhysical<T>(async cleanup=>
  {
   RequireOriginal();if(control.BusinessAdmissionEstablished)throw new InvalidOperationException("FINANCIAL.DB.PRETRADE_ONLY_CLEANUP_REQUIRED");
   await control.RequireAsync(WorkerEpochEffect.ReconcileAtCut,cleanup).ConfigureAwait(false);
   owner.Check();owner.CleanupToken.ThrowIfCancellationRequested();
   var lifetime=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
   FinancialPostgresWorkPermit permit;
   lock(sync){if(works.Count>=owner.Profile.QueueItems)throw new InvalidOperationException("FINANCIAL.DB.WORK_ROSTER_BOUND");
    permit=new(this,Guid.NewGuid(),lifetime.Task,WorkerEpochEffect.ReconcileAtCut);works.Add(permit.OriginalWorkId,permit);}
   // The real delegate below stays owned by original RunCleanup, including a cancellation-ignoring task.
   try{return await RunRegisteredAsync(permit,work,cleanup).ConfigureAwait(false);}
   finally{lifetime.TrySetResult();lock(sync)works.Remove(permit.OriginalWorkId);}
  },token,owner.CleanupToken);
  Task<T> observed;
  try{observed=owner.RunCleanupAsync(ct=>{operation.BindCleanup(ct);return operation.Actual;},token);}
  catch{operation.RejectBeforeStart();throw;}
  if(observed.IsCompleted){operation.RejectBeforeStart();return await observed.ConfigureAwait(false);}
  operation.Start();return await observed.ConfigureAwait(false);
 }
 public ValueTask<IDisposable> BindCurrentPretradeCleanupFrameAsync(CancellationToken token)
 {
  if(!IsOriginalPretradeCleanupScope)throw new InvalidOperationException("FINANCIAL.DB.ORIGINAL_PRETRADE_CLEANUP_SCOPE_REQUIRED");
  return BindCurrentFrameAsync(Current()!,token);
 }
 void Check(FinancialPostgresWorkPermit permit)
 {
  ArgumentNullException.ThrowIfNull(permit);
  RequireOriginal();
  lock(sync)if(!ReferenceEquals(permit.Owner,this)||!works.TryGetValue(permit.OriginalWorkId,out var actual)||!ReferenceEquals(actual,permit)||permit.Lifetime.IsCompleted)
   throw new InvalidOperationException("FINANCIAL.DB.ORIGINAL_WORK_NOT_ACTIVE");
 }
 public async Task<T> RunRegisteredAsync<T>(FinancialPostgresWorkPermit permit,Func<CancellationToken,Task<T>> work,CancellationToken token)
 {
  ArgumentNullException.ThrowIfNull(work);Check(permit);await control.RequireAsync(permit.Effect,token).ConfigureAwait(false);Check(permit);
  var previous=ambient.Value;ambient.Value=permit;
  try{return await work(token).ConfigureAwait(false);}finally{ambient.Value=previous;}
 }
 public async ValueTask<IDisposable> BindCurrentFrameAsync(FinancialPostgresWorkPermit permit,CancellationToken token)
 {
  Check(permit);await control.RequireAsync(permit.Effect,token).ConfigureAwait(false);Check(permit);
  var id=clock.ReplayFrameId??throw new InvalidOperationException("FINANCIAL.DB.ACTUAL_FRAME_REQUIRED");
  if(id==Guid.Empty)throw new InvalidOperationException("FINANCIAL.DB.ACTUAL_FRAME_REQUIRED");
  lock(sync)
  {
   if(frames.TryGetValue(id,out var previous))
   {if(!ReferenceEquals(previous.Permit,permit))throw new InvalidDataException("FINANCIAL.DB.FRAME_OWNER_CONFLICT");frames[id]=(permit,checked(previous.Leases+1));}
   else{if(frames.Count>=owner.Profile.QueueItems)throw new InvalidOperationException("FINANCIAL.DB.FRAME_ROSTER_BOUND");frames.Add(id,(permit,1));}
  }
  return new FrameLease(this,id,permit);
 }
 sealed class FrameLease(FinancialPostgresWorkGate owner,Guid id,FinancialPostgresWorkPermit permit):IDisposable
 {
  int disposed;
  public void Dispose(){if(Interlocked.Exchange(ref disposed,1)!=0)return;lock(owner.sync){var actual=owner.frames[id];
   if(!ReferenceEquals(actual.Permit,permit))throw new InvalidOperationException("FINANCIAL.DB.FRAME_OWNER_CHANGED");
   if(actual.Leases==1)owner.frames.Remove(id);else owner.frames[id]=(permit,actual.Leases-1);}}
 }
 FinancialPostgresWorkPermit? Current()
 {
  if(ambient.Value is{} local)return local;
  lock(sync)return clock.ReplayFrameId is{} id&&frames.TryGetValue(id,out var frame)?frame.Permit:null;
 }
 public async Task<T> ExecuteAsync<T>(Func<CancellationToken,Task<T>> physical,CancellationToken caller)
 {
  RequireOriginal();var permit=Current();
  if(permit is null)
  {await control.RequireAsync(WorkerEpochEffect.Startup,caller).ConfigureAwait(false);owner.RequireAdmission();return await owner.RunIoAsync(physical,caller).ConfigureAwait(false);}
  Check(permit);await control.RequireAsync(permit.Effect,caller).ConfigureAwait(false);Check(permit);owner.Check();owner.CleanupToken.ThrowIfCancellationRequested();
  // Established I/O is never linked to the new-entry cancellation token, even if it began before seal.
  return await RunPhysicalAsync(physical,caller,owner.Snapshot().AdmissionClosed||control.AdmissionClosed).ConfigureAwait(false);
 }
 sealed class DeferredPhysical<T>
 {
  readonly TaskCompletionSource start=new(TaskCreationOptions.RunContinuationsAsynchronously);
  readonly CancellationTokenSource linked;CancellationTokenRegistration cleanup;
  public Task<T> Actual{get;}public CancellationToken Token{get;}
  public DeferredPhysical(Func<CancellationToken,Task<T>> physical,CancellationToken caller,CancellationToken originalCleanup)
  {
   linked=CancellationTokenSource.CreateLinkedTokenSource(caller,originalCleanup);Token=linked.Token;
   async Task<T> Run(){await start.Task.ConfigureAwait(false);Token.ThrowIfCancellationRequested();return await physical(Token).ConfigureAwait(false);}
   Actual=Run();
   _=Actual.ContinueWith(_=>{cleanup.Dispose();linked.Dispose();},CancellationToken.None,TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
  }
  public void BindCleanup(CancellationToken token)=>cleanup=token.Register(Cancel);
  public void Start()=>start.SetResult();
  public void RejectBeforeStart()=>start.TrySetCanceled();
  public void Cancel(){try{linked.Cancel();}catch(Exception e)when(e is AggregateException or ObjectDisposedException){}}
 }
 async Task<T> RunPhysicalAsync<T>(Func<CancellationToken,Task<T>> physical,CancellationToken caller,bool cleanup)
 {
  var operation=new DeferredPhysical<T>(physical,caller,owner.CleanupToken);var actual=operation.Actual;
  lock(sync)operations.Add(actual);
  _=actual.ContinueWith(_=>{lock(sync)operations.Remove(actual);},CancellationToken.None,TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
  // Reserve original supervisor capacity before the physical delegate can run.
  try{owner.TrackEstablishedEffect(actual);}catch{operation.RejectBeforeStart();throw;}
  Task<T> observed=actual;
  if(cleanup)
  {
   // The SAME not-yet-started task is already in the original roster. RunCleanup's
   // idempotent tracking adds no second slot and preserves its original deadline.
   observed=owner.RunCleanupAsync(ct=>{operation.BindCleanup(ct);return actual;},caller);
   if(observed.IsCompleted){operation.RejectBeforeStart();return await observed.ConfigureAwait(false);}
  }
  operation.Start();
  try
  {
   return await observed.WaitAsync(TimeSpan.FromSeconds(owner.Profile.IoSeconds),owner.PhysicalTime,operation.Token).ConfigureAwait(false);
  }
  catch(TimeoutException)
  {operation.Cancel();owner.FailResource("FINANCIAL.DB.ESTABLISHED_IO_TIMEOUT");throw new SupervisionException("FINANCIAL.DB.ESTABLISHED_IO_TIMEOUT");}
 }
 public void DisposeAfterJoin()
 {
  lock(sync){if(disposed)return;if(operations.Any(t=>!t.IsCompleted)||works.Values.Any(p=>!p.Lifetime.IsCompleted)||frames.Count!=0)
    throw new InvalidOperationException("FINANCIAL.DB.UNJOINED_ORIGINAL_WORK_RETAINED");disposed=true;}
 }
}
