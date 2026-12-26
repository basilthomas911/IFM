using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace TomasAI.IFM.Application.Backtesting.RunHostV2.UnitTests;
public sealed class WorkerKernelTests
{
 [Fact] public void RealDurableStoreStringEnumStateAdmitsExactLaunchAndRejectsWrongAttempt()
 {using var f=new Fixture();using var kernel=f.Kernel();kernel.MarkReady();var reply=WorkerV2Files.ReadJson<WorkerV2Reply>(kernel.FileAt("startup-ready.json"));Assert.True(reply.AdmissionClosed);Assert.False(reply.NormalApplicationStarted);Assert.Equal("ProtocolReady",reply.Status);f.WriteState(f.Attempt with{RunId=Guid.NewGuid()});Assert.Throws<InvalidDataException>(()=>new WorkerReadOnlyControllerFence(f.Invocation).Require(f.Lease.Epoch,f.Lease.ControllerId));}
 [Fact] public async Task StaleEpochClosesKernelWithoutCreatingOrMutatingControllerStore()
 {using var f=new Fixture();using var kernel=f.Kernel();var revision=f.Store.Read().Revision;f.Lease.Dispose();using var next=f.Store.AcquireOwner(Guid.NewGuid(),1);var after=f.Store.Read().Revision;
 await Assert.ThrowsAsync<InvalidDataException>(async()=>await kernel.RequireAsync(WorkerEpochEffect.Startup,CancellationToken.None));Assert.True(kernel.StopAdmission.IsCancellationRequested);Assert.Equal(after,f.Store.Read().Revision);Assert.True(after>revision);}
 [Fact] public void WorkerCannotStartAfterCommittedStopEvenWithoutParentSealFile()
 {using var f=new Fixture();f.WriteState(f.Attempt with{Phase=ControlPhase.Finalizing,UserStopRequested=true});Assert.Throws<InvalidDataException>(()=>f.Kernel());}
 [Fact] public async Task SealCannotPublishPriorCutWhileActualFrameIsStillAdmitted()
 {using var f=new Fixture();using var kernel=f.Kernel();kernel.MarkReady();f.WriteState(f.Attempt with{Phase=ControlPhase.Running});using var control=new CancellationTokenSource();var commandLoop=kernel.RunCommandsAsync(control.Token);var replayId=WorkerV2OperationIds.Replay(f.Attempt.StartOperationId);WorkerV2Files.WriteImmutable(kernel.FileAt("commands/"+replayId.ToString("N")+".json"),new WorkerV2Command(2,f.Attempt.RunId,1,f.Lease.ControllerId,1,replayId,WorkerV2CommandKind.Replay,f.Attempt.SubmittedRequestSha256,f.Attempt.ResolvedCaseSha256,WorkerV2Files.Hash(WorkerV2Files.Read(f.Invocation.CapabilityFile))));await kernel.WaitForReplayAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(3));kernel.ObserveQuiescentBoundary(new(DateTimeOffset.UnixEpoch,0,null,0,0,"Bootstrap",[]));kernel.BeginAdmittedFrame();kernel.Seal("TEST");
 Assert.False(kernel.Reply(Guid.NewGuid(),"Inspected","TEST").AdmissionClosed);Assert.Null(kernel.Reply(Guid.NewGuid(),"Inspected","TEST").FinalCut);Assert.False(File.Exists(kernel.FileAt("final-cut.json")));
 kernel.ObserveQuiescentBoundary(new(DateTimeOffset.UnixEpoch.AddSeconds(1),1,"es",7,9,"Input",[new("es",7)]));Assert.False(File.Exists(kernel.FileAt("final-cut.json")));Assert.False(kernel.Reply(Guid.NewGuid(),"Inspected","TEST").AdmissionClosed);kernel.ObserveQuiescentBoundary(new(DateTimeOffset.UnixEpoch.AddSeconds(1),2,"es",7,9,"Final",[new("es",7)]));Assert.True(kernel.Reply(Guid.NewGuid(),"Inspected","TEST").AdmissionClosed);Assert.Equal(7,WorkerV2Files.ReadJson<WorkerV2FinalCut>(kernel.FileAt("final-cut.json")).LastSourceOrdinal);await control.CancelAsync();try{await commandLoop;}catch(OperationCanceledException)when(control.IsCancellationRequested){}}
 [Fact] public async Task SameWorkerRemainsRecoverableAfterStaleCommandAndNeverReopensAdmission()
 {
  using var f=new Fixture();using var kernel=f.Kernel();f.Lease.Dispose();f.Lease=f.Store.AcquireOwner(Guid.NewGuid(),1);using var lifetime=new CancellationTokenSource();
  var stale=WorkerV2OperationIds.Replay(f.Attempt.StartOperationId);var cap=WorkerV2Files.Hash(WorkerV2Files.Read(f.Invocation.CapabilityFile));
  WorkerV2Files.WriteImmutable(kernel.FileAt("commands/"+stale.ToString("N")+".json"),new WorkerV2Command(2,f.Attempt.RunId,1,f.Invocation.ControllerId,1,stale,WorkerV2CommandKind.Replay,f.Attempt.SubmittedRequestSha256,f.Attempt.ResolvedCaseSha256,cap));
  var recovery=Guid.NewGuid();WorkerV2Files.WriteImmutable(kernel.FileAt("commands/"+recovery.ToString("N")+".json"),new WorkerV2Command(2,f.Attempt.RunId,1,f.Lease.ControllerId,2,recovery,WorkerV2CommandKind.AuthenticateAndFence,f.Attempt.SubmittedRequestSha256,f.Attempt.ResolvedCaseSha256,cap,WorkerV2Files.CurrentProcess()));
  var loop=kernel.RunCommandsAsync(lifetime.Token);var path=kernel.FileAt("replies/"+recovery.ToString("N")+".json");using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(3));while(!File.Exists(path))await Task.Delay(10,deadline.Token);
  var reply=WorkerV2Files.ReadJson<WorkerV2Reply>(path);Assert.Equal("AuthenticatedFenced",reply.Status);Assert.Equal(2,reply.ControllerEpoch);Assert.True(reply.AdmissionClosed);Assert.False(reply.BusinessAdmissionEstablished);Assert.Equal(WorkerV2Files.CurrentProcess(),reply.Ownership.Worker);
  Assert.Equal("Rejected",WorkerV2Files.ReadJson<WorkerV2Reply>(kernel.FileAt("replies/"+stale.ToString("N")+".json")).Status);await lifetime.CancelAsync();try{await loop;}catch(OperationCanceledException)when(lifetime.IsCancellationRequested){}
 }
 [Fact] public void PreviouslyAuthenticControllerHeadCannotBeRolledBackToReopenOldEpoch()
 {using var f=new Fixture();var headPath=Path.Combine(f.Control,"head.json");var old=File.ReadAllBytes(headPath);var fence=new WorkerReadOnlyControllerFence(f.Invocation);fence.Require(1,f.Lease.ControllerId);f.Lease.Dispose();f.Lease=f.Store.AcquireOwner(Guid.NewGuid(),1);fence.Require(2,f.Lease.ControllerId);File.WriteAllBytes(headPath,old);Assert.Throws<InvalidDataException>(()=>fence.Require(1,f.Invocation.ControllerId));}
 [Fact] public void AcceptedLaunchPayloadsCannotChangeBetweenHashVerificationAndNormalParsing()
 {using var f=new Fixture();using(var kernel=f.Kernel()){Assert.Throws<IOException>(()=>File.WriteAllText(f.Invocation.NormalInvocation.Path,"tampered"));Assert.Throws<IOException>(()=>File.WriteAllText(f.InvocationPath,"tampered"));Assert.Throws<IOException>(()=>File.WriteAllBytes(f.Invocation.CapabilityFile,new byte[32]));}File.WriteAllText(f.Invocation.NormalInvocation.Path,"released after actual owner disposal");}
 [Fact] public void ActualControlSnapshotHashTamperAndDuplicateHeadAreRejected()
 {using var f=new Fixture();var fence=new WorkerReadOnlyControllerFence(f.Invocation);fence.Require(1,f.Lease.ControllerId);var head=Path.Combine(f.Control,"head.json");File.WriteAllText(head,"{\"Version\":2,\"Version\":2}");Assert.Throws<InvalidDataException>(()=>fence.Require(1,f.Lease.ControllerId));}
 internal sealed class Fixture:IDisposable
 {
  public readonly string Root=Path.Combine(Path.GetTempPath(),"ifm-worker-v2-"+Guid.NewGuid().ToString("N"));public string Control=>Path.Combine(Root,"control");
  public VersionedControlStore Store;public ControlStoreOwnerLease Lease;public ControlAttempt Attempt;public WorkerV2Invocation Invocation;public string InvocationPath;
  readonly LegacyControlInventory inventory=LegacyControlInventory.Incomplete("Explicit isolated kernel fixture; no admission by application controller");
  static readonly JsonSerializerOptions Json=new(){Converters={new JsonStringEnumConverter()}};
  public Fixture()
  {
   W10TestOwnerPins.Require();Directory.CreateDirectory(Root);Store=VersionedControlStore.Open(Control,inventory);Lease=Store.AcquireOwner(Guid.NewGuid(),0);
   var run=Guid.NewGuid();var operation=Guid.NewGuid();Attempt=new(run,1,operation,new('a',64),new('b',64),new('c',64),1,1,ControlPhase.Launching,ControlOutcome.None,ControlReconciliation.Pending,ControlWorkerState.Prepared,ControlEvidenceState.Pending,DateTimeOffset.UtcNow,DateTimeOffset.UnixEpoch,DateTimeOffset.UnixEpoch.AddHours(1),new());
   WriteState(Attempt);var mutable=Path.Combine(Root,"mutable");var protocol=Path.Combine(mutable,"protocol");Directory.CreateDirectory(protocol);var capability=Path.Combine(protocol,"capability.bin");File.WriteAllBytes(capability,System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
   var pin=Pin(Path.Combine(Root,"dummy.json"),"{}"u8.ToArray());
   Invocation=new(2,run,1,Lease.ControllerId,Lease.Epoch,Guid.NewGuid(),operation,Attempt.SubmittedRequestSha256,Attempt.ResolvedCaseSha256,Control,inventory.Sha256,inventory.AdmissionPolicySha256,WorkerV2Files.CurrentProcess(),pin,pin,pin,pin,pin,pin,mutable,protocol,capability,Path.Combine(protocol,"worker-ownership.json"),ExecutionMode:WorkerV2ExecutionMode.ProtocolQualificationOnly);
   InvocationPath=Path.Combine(Root,"invocation.json");SaveInvocation();
  }
  public void SaveInvocation(){File.WriteAllBytes(InvocationPath,JsonSerializer.SerializeToUtf8Bytes(Invocation,WorkerV2Files.Json));}
  public void WriteState(ControlAttempt attempt){Attempt=attempt;var snapshot=Store.Read();var state=new CaseControlState(Current:attempt,Effects:[new(Guid.NewGuid(),attempt.RunId,attempt.Generation,Lease.Epoch,"Start","Pending",DateTimeOffset.UtcNow)]);Store.Commit(Lease,snapshot.Revision,JsonSerializer.SerializeToNode(state,Json)!.AsObject());}
  public WorkerV2Kernel Kernel()=>new(InvocationPath);
  public static WorkerPinnedFile Pin(string path,byte[] bytes){File.WriteAllBytes(path,bytes);return new(path,bytes.LongLength,WorkerV2Files.Hash(bytes));}
  public void Dispose(){Lease.Dispose();Directory.Delete(Root,true);}
 }
}
