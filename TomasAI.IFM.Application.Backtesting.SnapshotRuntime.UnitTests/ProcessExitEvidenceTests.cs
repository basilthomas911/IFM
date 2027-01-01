using System.Diagnostics;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed class ProcessExitEvidenceTests
{
 static SnapshotWorkerInvocation Invocation(ProfileBindingTests.Fixture f){var hash=new string('a',64);var id=Guid.NewGuid();return new(1,"CaseSnapshotWorker.v1",new(id,1,Guid.NewGuid(),hash,hash,Path.Combine(f.Root,"controller"),hash,hash),Guid.NewGuid(),1,Guid.NewGuid(),WorkerV2Files.CurrentProcess(),EsDailyProfile.SnapshotDecision,f.Pin,f.Pin,f.Pin,f.Pin,f.Pin,f.Pin,f.Pin,f.Pin,f.Pin,Path.Combine(f.Root,"mutable"),Path.Combine(f.Root,"mutable/protocol"));}
 [Theory][InlineData(0,true)][InlineData(2,false)]public async Task ActualOsExitAfterScenarioCompletionControlsSuccessBeforeHandleDisposal(int code,bool expectedSuccess)
 {
  using var f=new ProfileBindingTests.Fixture();var invocation=Invocation(f);var executable=Environment.GetEnvironmentVariable("IFM_EXIT_PROBE_PATH")??throw new InvalidOperationException("Explicit owned exit child fixture required");var completion=Path.Combine(f.Root,"completion.txt");using var child=new Process{StartInfo=new(executable){UseShellExecute=false,CreateNoWindow=true}};child.StartInfo.ArgumentList.Add(completion);child.StartInfo.ArgumentList.Add(code.ToString());Assert.True(child.Start());var identity=await SnapshotProcessExitEvidence.AuthenticateStartedAsync(child,executable,WorkerV2Files.Hash(File.ReadAllBytes(executable)),TimeSpan.FromSeconds(5),()=>{});
  try{await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));Assert.Equal("ScenarioCompleted",File.ReadAllText(completion));var observed=SnapshotProcessExitEvidence.Observe(child,identity,invocation,new string('b',64),invocation.ControllerId,1);Assert.Equal(code,observed.ExitCode);Assert.Equal(expectedSuccess,SnapshotProcessExitEvidence.Successful(observed));SnapshotProcessExitEvidence.Persist(invocation,observed);var actual=SnapshotProcessExitEvidence.Read(invocation,identity,new string('b',64));Assert.Equal(observed,actual);Assert.DoesNotContain(Path.GetFullPath(invocation.MutableDirectory),SnapshotProcessExitEvidence.PathFor(invocation),StringComparison.OrdinalIgnoreCase);}
  finally{if(!child.HasExited){child.Kill(true);await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));}}
 }
 [Fact]public void WorkerOwnedCompletionJsonAndMissingControllerOsProofCannotBecomeExitZero()
 {
  using var f=new ProfileBindingTests.Fixture();var invocation=Invocation(f);Directory.CreateDirectory(invocation.ProtocolDirectory);File.WriteAllText(Path.Combine(invocation.ProtocolDirectory,"snapshot-worker-exit.json"),"{\"SnapshotWorkflowJoined\":true,\"ExitCode\":0,\"ScenarioCompleted\":true}");var missing=SnapshotProcessExitEvidence.Read(invocation,new(7,7,"not-a-real-process",new string('c',64)),new string('b',64));Assert.Null(missing);Assert.False(SnapshotProcessExitEvidence.Successful(missing));
 }
 [Fact]public void ControllerReceiptForDifferentInvocationIsRejected()
 {
  using var f=new ProfileBindingTests.Fixture();var invocation=Invocation(f);var worker=new WorkerProcessIdentity(7,7,"not-a-real-process",new string('c',64));var fake=new SnapshotObservedProcessExit(1,SnapshotProcessExitEvidence.Contract,invocation.Subject.RunId,1,invocation.WorkerToken,new string('d',64),f.Pin.Sha256,f.Pin.Sha256,worker,invocation.ControllerId,1,invocation.Controller,0,DateTimeOffset.UtcNow,"AuthenticatedRetainedOsProcessHandle");SnapshotProcessExitEvidence.Persist(invocation,fake);Assert.Throws<InvalidDataException>(()=>SnapshotProcessExitEvidence.Read(invocation,worker,new string('b',64)));
 }
}