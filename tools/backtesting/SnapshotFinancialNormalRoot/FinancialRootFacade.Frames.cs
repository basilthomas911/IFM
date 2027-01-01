using Ifm.SnapshotFinancialCausality;
using Ifm.SnapshotFinancialComposition;
using Ifm.SnapshotFinancialOwnedInvocation;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialNormalRoot;
public sealed partial class FinancialRootFacade
{
 readonly HashSet<Guid> actualFinancialFrameLeases=[],actualEstablishedFrameLeases=[];
 /// <summary>Uses the existing coordinator root; never begins another frame or admits an opening.</summary>
 async ValueTask RequireActualFinancialFrameWorkAsync(CancellationToken token,bool allowPretradeCleanup=false)
 {
  ObjectDisposedException.ThrowIf(disposed,this);
  if(WorkerEpochProtocolScope.Current is not IFinancialOwnedWorkerControl control||control.RunId!=invocation.Subject.RunId||control.Generation!=invocation.Subject.ControlGeneration)throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_ORIGINAL_WORKER_CONTROL_REQUIRED");
  var established=control.BusinessAdmissionEstablished;var cleanup=establishedPostgres?.IsOriginalPretradeCleanupScope==true;if(cleanup&&!allowPretradeCleanup)throw new InvalidOperationException("FINANCIAL.ROOT.PRETRADE_CLEANUP_CANNOT_START_OR_IMPORT");control.RequireOriginalEnvelope(invocation,profile);await control.RequireAsync(cleanup?WorkerEpochEffect.ReconcileAtCut:established?WorkerEpochEffect.DispatchEstablished:WorkerEpochEffect.Startup,token).ConfigureAwait(false);
  if(established||cleanup){owner.Check();owner.CleanupToken.ThrowIfCancellationRequested();}else owner.RequireAdmission();
  var frame=provider.GetRequiredService<FinancialCausalWorkRegistry>().RequireCurrentRootFrame(clock,owner);
  lock(actualFinancialFrameLeases)if(!actualFinancialFrameLeases.Contains(frame)||established&&!actualEstablishedFrameLeases.Contains(frame))throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_APPROPRIATE_FRAME_LEASE_REQUIRED");
 }
 public Task<T> RunActualPretradeCleanupAsync<T>(Func<CancellationToken,Task<T>> work,CancellationToken token)
 {
  RequireOriginalPretrade();if(establishedPostgres is null)throw new InvalidOperationException("FINANCIAL.ROOT.ORIGINAL_PRETRADE_SQL_OWNER_REQUIRED");
  return establishedPostgres.RunUnadmittedCleanupAsync(work,token);
 }
 public async ValueTask RequireActualResourceAccessAsync(CancellationToken token)
 {
  if(establishedPostgres?.IsOriginalAmbientPretradeCleanupScope==true)
  {RequireOriginalPretrade();await RequireOriginalAttemptEffectAsync(WorkerEpochEffect.ReconcileAtCut,token).ConfigureAwait(false);}
  else {var control=WorkerEpochProtocolScope.Current as IFinancialOwnedWorkerControl;var effect=control?.BusinessAdmissionEstablished==true?(control.AdmissionClosed?WorkerEpochEffect.ReconcileAtCut:WorkerEpochEffect.DispatchEstablished):WorkerEpochEffect.Startup;await RequireOriginalAttemptEffectAsync(effect,token).ConfigureAwait(false);}
 }
 public ValueTask<IDisposable> BindActualPretradeCleanupDatabaseFrameAsync(CancellationToken token)
 {
  RequireOriginalPretrade();provider.GetRequiredService<FinancialCausalWorkRegistry>().RequireCurrentRootFrame(clock,owner);
  return (establishedPostgres??throw new InvalidOperationException("FINANCIAL.ROOT.ORIGINAL_PRETRADE_SQL_OWNER_REQUIRED")).BindCurrentPretradeCleanupFrameAsync(token);
 }
 public ValueTask<FinancialRootFrameLease> BindActualFinancialFrameAsync(CancellationToken token)
 {
  if(WorkerEpochProtocolScope.Current is not IFinancialOwnedWorkerControl protocol||protocol.RunId!=invocation.Subject.RunId||protocol.Generation!=invocation.Subject.ControlGeneration)throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_ORIGINAL_WORKER_CONTROL_REQUIRED");
  return establishedPostgres?.IsOriginalPretradeCleanupScope==true?BindActualPretradeCleanupFrameAsync(token):protocol.BusinessAdmissionEstablished?BindActualEstablishedFrameAsync(token):BindActualPreparationFrameAsync(token);
 }
 async ValueTask<FinancialRootFrameLease> BindActualPretradeCleanupFrameAsync(CancellationToken token)
 {
  RequireOriginalPretrade();await RequireActualEffectAsync(WorkerEpochEffect.ReconcileAtCut,token).ConfigureAwait(false);
  var messages=provider.GetRequiredService<FinancialCausalWorkRegistry>();var frame=messages.RequireCurrentRootFrame(clock,owner);
  lock(actualFinancialFrameLeases)if(!actualFinancialFrameLeases.Add(frame))throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_FRAME_ALREADY_BOUND");
  try{var database=await BindActualPretradeCleanupDatabaseFrameAsync(token).ConfigureAwait(false);return FinancialRootFrameLease.OriginalPretradeCleanup(frame,database,messages,observations,clock,owner,actualFinancialFrameLeases);}
  catch{lock(actualFinancialFrameLeases)actualFinancialFrameLeases.Remove(frame);throw;}
 }
 public async ValueTask<FinancialRootFrameLease> BindActualPreparationFrameAsync(CancellationToken token)
 {
  await RequireActualEffectAsync(WorkerEpochEffect.Startup,token).ConfigureAwait(false);
  if(WorkerEpochProtocolScope.Current is not IFinancialOwnedWorkerControl protocol)throw new InvalidOperationException("FINANCIAL.ROOT.ORIGINAL_STARTUP_ADMISSION_REQUIRED");FinancialStartupFrameRules.RequireUnstartedOriginalStartup(protocol);
  var messages=provider.GetRequiredService<FinancialCausalWorkRegistry>();var frame=messages.RequireCurrentRootFrame(clock,owner);
  lock(actualFinancialFrameLeases)if(!actualFinancialFrameLeases.Add(frame))throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_FRAME_ALREADY_BOUND");
  // Ordinary verified SQL remains under actual Require(Startup) + original RunIo. No opaque
  // established permit exists until real InitialStart/BusinessAdmission and actual owners register.
  try{return FinancialRootFrameLease.OriginalStartup(frame,messages,observations,clock,owner,actualFinancialFrameLeases);}
  catch{lock(actualFinancialFrameLeases)actualFinancialFrameLeases.Remove(frame);throw;}
 }
 public async ValueTask<FinancialRootFrameLease> BindActualEstablishedFrameAsync(CancellationToken token)
 {
  ObjectDisposedException.ThrowIf(disposed,this);
  var messages=provider.GetRequiredService<FinancialCausalWorkRegistry>();var frame=messages.RequireCurrentRootFrame(clock,owner);
  if(WorkerEpochProtocolScope.Current is not IFinancialOwnedWorkerControl protocol||protocol.RunId!=invocation.Subject.RunId||protocol.Generation!=invocation.Subject.ControlGeneration)
   throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_ORIGINAL_WORKER_CONTROL_REQUIRED");
  protocol.RequireOriginalEnvelope(invocation,profile);
  await protocol.RequireAsync(WorkerEpochEffect.DispatchEstablished,token).ConfigureAwait(false);owner.Check();owner.CleanupToken.ThrowIfCancellationRequested();
  if(establishedPostgres is null||establishedAggregatePermit is null||establishedServiceRegistration is not{IsCompletedSuccessfully:true})throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_REGISTERED_ESTABLISHED_OWNERS_REQUIRED");
  lock(actualFinancialFrameLeases)if(!actualFinancialFrameLeases.Add(frame))throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_FRAME_ALREADY_BOUND");
  IDisposable database;
  try{database=await establishedPostgres.BindCurrentEstablishedFrameAsync(establishedAggregatePermit,token).ConfigureAwait(false);}
  catch{lock(actualFinancialFrameLeases)actualFinancialFrameLeases.Remove(frame);throw;}
  lock(actualFinancialFrameLeases)actualEstablishedFrameLeases.Add(frame);
  return new(frame,database,messages,observations,clock,owner,actualFinancialFrameLeases,actualEstablishedFrameLeases);
 }
}
/// <summary>A strong original-frame lease. A failed drain retains database frame ownership.</summary>
public sealed class FinancialRootFrameLease:IAsyncDisposable
{
 readonly IDisposable? database;readonly FinancialCausalWorkRegistry messages;readonly SnapshotFinancialBrokerObservationContext observations;
 readonly SnapshotFinancialClock clock;readonly AttemptSupervisor owner;readonly HashSet<Guid> retained;readonly HashSet<Guid>? established;readonly SemaphoreSlim serial=new(1,1);bool released;
 public Guid ActualFrameId{get;}public bool JoinedAndReleased=>released;public string DatabaseOwnership{get;private init;}="EstablishedOriginalWorkPermit";
 internal FinancialRootFrameLease(Guid frame,IDisposable database,FinancialCausalWorkRegistry messages,SnapshotFinancialBrokerObservationContext observations,SnapshotFinancialClock clock,AttemptSupervisor owner,HashSet<Guid> retained,HashSet<Guid>? established=null)
 {this.established=established;ActualFrameId=frame;this.database=database;this.messages=messages;this.observations=observations;this.clock=clock;this.owner=owner;this.retained=retained;}
 internal static FinancialRootFrameLease OriginalStartup(Guid frame,FinancialCausalWorkRegistry messages,SnapshotFinancialBrokerObservationContext observations,SnapshotFinancialClock clock,AttemptSupervisor owner,HashSet<Guid> retained)
 {owner.RequireAdmission();if(messages.RequireCurrentRootFrame(clock,owner)!=frame)throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_STARTUP_FRAME_REQUIRED");return new(frame,null!,messages,observations,clock,owner,retained){DatabaseOwnership="StartupOriginalAdmission.NoEstablishedPermit"};}
 internal static FinancialRootFrameLease OriginalPretradeCleanup(Guid frame,IDisposable database,FinancialCausalWorkRegistry messages,SnapshotFinancialBrokerObservationContext observations,SnapshotFinancialClock clock,AttemptSupervisor owner,HashSet<Guid> retained)
 {owner.Check();owner.CleanupToken.ThrowIfCancellationRequested();if(messages.RequireCurrentRootFrame(clock,owner)!=frame)throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_PRETRADE_CLEANUP_FRAME_REQUIRED");return new(frame,database,messages,observations,clock,owner,retained){DatabaseOwnership="UnadmittedPretrade.OriginalCleanup.ReconcileAtCutOnly"};}
 public async ValueTask DrainAndReleaseAsync(CancellationToken token)
 {await DrainCoreAsync(token,true).ConfigureAwait(false);}
 /// <summary>Joins real durable descendants while retaining the original lease for native ACK.</summary>
 public async ValueTask JoinBeforeNativeAcknowledgementAsync(CancellationToken token)
 {await DrainCoreAsync(token,false).ConfigureAwait(false);}
 async ValueTask DrainCoreAsync(CancellationToken token,bool release)
 {
  await serial.WaitAsync(token).ConfigureAwait(false);try
  {
   if(released){if(release)return;throw new InvalidOperationException("FINANCIAL.ROOT.NATIVE_ACK_LEASE_ALREADY_RELEASED");}
   if(messages.RequireCurrentRootFrame(clock,owner)!=ActualFrameId)throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_FRAME_LEASE_CHANGED");
   using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(owner.Profile.IoSeconds),owner.PhysicalTime);
   using var stop=CancellationTokenSource.CreateLinkedTokenSource(token,owner.CleanupToken,deadline.Token);
   do
   {
    var callbacks=observations.JoinActualCurrentFrameAsync(clock,owner,stop.Token).AsTask();
    try{owner.TrackExpectedWait(callbacks);}catch{stop.Cancel();try{await callbacks.ConfigureAwait(false);}catch(OperationCanceledException){}throw;}
    await callbacks.ConfigureAwait(false);await messages.JoinCurrentFrameChildrenAsync(stop.Token).ConfigureAwait(false);
   }while(observations.Inspect() is{UnsettledOrders:>0} or{UnsettledAccounts:>0}||messages.CaptureUsage().PendingReceipts!=0);
   if(messages.RequireCurrentRootFrame(clock,owner)!=ActualFrameId)throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_FRAME_LEASE_CHANGED");
   if(release){database?.Dispose();lock(retained){retained.Remove(ActualFrameId);established?.Remove(ActualFrameId);}released=true;}
  }finally{serial.Release();}
 }
 public ValueTask DisposeAsync()=>DrainAndReleaseAsync(owner.CleanupToken);
}

