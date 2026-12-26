using System.Text.Json;
using Ifm.SnapshotFinancialNativeDriver;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialNativeSession;
public sealed partial class FinancialNativeSessionOwner
{
 readonly SemaphoreSlim releaseGate=new(1,1);Task? nativeDisposal;bool released;
 public bool OriginalResourcesReleased=>released;
 public async Task AbortUnadmittedStartupAsync(CancellationToken token)
 {
  // Seal under the existing control's lock before checking business admission: an InitialStart
  // racing this abort either loses admission or requires the financial reconciliation path.
  var w=envelope.Worker;var s=envelope.Subject;
  control.Handle(new(2,s.RunId,s.ControlGeneration,w.ControllerId,w.ControllerEpoch,Guid.NewGuid(),WorkerV2CommandKind.Shutdown,
   w.Subject.SubmittedRequestSha256,w.Subject.ResolvedCaseSha256,w.Capability.Sha256));
  if(control.BusinessAdmissionEstablished)throw new InvalidOperationException("FINANCIAL.NATIVE.STARTED_FINANCIAL_SESSION_MUST_RECONCILE");
  await ReleaseOriginalsAsync(token).ConfigureAwait(false);
 }
 public async Task StopAfterActualReconciliationAsync(FinancialNativeFrameDriver actualDriver,FinancialCutReconciliation actual,FinancialNativeDrainBoundary boundary,CancellationToken token)
 {
  if(prepared is null||native is null||!control.BusinessAdmissionEstablished||!control.AdmissionClosed||actual.Subject!=envelope.Subject||
   boundary.EntrySeal.Subject!=envelope.Subject||boundary.WorkerGeneration!=native.Generation||boundary.NativeTradeEpoch!=native.SessionEpoch||
   boundary.OriginalClockNanoseconds!=clock.GetTimestamp()||boundary.ActualDrainCut.BusinessUtc!=clock.GetUtcNow()||
   actual.RemainingPosition!=0||actual.PendingObligations.Length!=0||actual.UnconfirmedBrokerWrites!=0||!actual.FinancialWritersJoined)
   throw new InvalidOperationException("FINANCIAL.NATIVE.ACTUAL_RECONCILED_AND_STOP_ACKNOWLEDGED_CHILD_REQUIRED");
  await actualDriver.RequireActuallyStoppedNativeOwnerAsync(native,boundary,token).ConfigureAwait(false);
  FinancialReconciliationReadbackRules.Require(envelope.Subject,recipe.NativeTradeEpoch,boundary.EntrySeal,actual);
  if(!JsonSerializer.SerializeToUtf8Bytes(actual.ActualDrainBoundary,WorkerV2Files.Json).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(boundary,WorkerV2Files.Json)))
   throw new InvalidDataException("FINANCIAL.NATIVE.READBACK_DRAIN_BOUNDARY_CHANGED");
  await control.RequireAsync(WorkerEpochEffect.Shutdown,token).ConfigureAwait(false);
  await ReleaseOriginalsAsync(token).ConfigureAwait(false);
 }
 async Task ReleaseOriginalsAsync(CancellationToken token)
 {
  await releaseGate.WaitAsync(token).ConfigureAwait(false);try
  {
   if(released)return;
   await owner.RunCleanupAsync(async ct=>
   {
    // Keep original tasks and leases reachable if their physical completion cannot be joined.
    if(preparation is {} preparing)try{await preparing.WaitAsync(ct).ConfigureAwait(false);}catch when(preparing.IsCompleted){_=preparing.Exception;}
    if(starting is {} start)try{native=await start.WaitAsync(ct).ConfigureAwait(false);}catch when(start.IsCompleted){_=start.Exception;}
    if(pendingRead is {} read)try{await read.WaitAsync(ct).ConfigureAwait(false);}catch when(read.IsCompleted){_=read.Exception;}
    if(reader is not null){await reader.DisposeAsync().AsTask().WaitAsync(ct).ConfigureAwait(false);reader=null;}
    if(native is not null){nativeDisposal??=native.DisposeAsync().AsTask();await nativeDisposal.WaitAsync(ct).ConfigureAwait(false);}
    if(opening is {} opened)try{archive=await opened.WaitAsync(ct).ConfigureAwait(false);}catch when(opened.IsCompleted){_=opened.Exception;}
    if(definitionsOpening is {} projected)try{definitions=await projected.WaitAsync(ct).ConfigureAwait(false);}catch when(projected.IsCompleted){_=projected.Exception;}
    if(archive is not null)await archive.DisposeAsync().ConfigureAwait(false);
    if(definitions is not null)await definitions.DisposeAsync().ConfigureAwait(false);
    released=true;return true;
   },token).ConfigureAwait(false);
  }finally{releaseGate.Release();}
 }
}
