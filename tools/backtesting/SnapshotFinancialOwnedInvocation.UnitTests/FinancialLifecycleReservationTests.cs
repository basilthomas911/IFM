using Ifm.SnapshotFinancialOwnedInvocation;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;

public sealed class FinancialLifecycleReservationTests
{
 static FinancialOwnedSubject Subject()=>new(Guid.NewGuid(),1,Guid.NewGuid(),Guid.NewGuid(),"Controlled.Session","Portfolio","Fund","Owned.Account","ES20261218");
 static AttemptSupervisor Owner(FinancialOwnedSubject subject)
 {
  var profile=new SupervisionProfile(new('a',64),"component",120,30,10,20,10,10,10,10,32,1048576,4,268435456,2,104857600,10485760,10485760,10485760,100,1048576,100,new(1,1,100,1000,2,2,100,200,1048576,65536),100,100);
  var time=TimeProvider.System;var owner=new AttemptSupervisor(profile,AttemptBudgetIdentity.Create(Guid.NewGuid(),new('b',64),time.GetUtcNow(),profile,time),_=>{},time);
  owner.BindRun(subject.RunId,subject.ControlGeneration);return owner;
 }
 static WorkerV2FinalCut Cut()=>JsonSerializer.Deserialize<WorkerV2FinalCut>("{\"BusinessUtc\":\"2026-11-04T14:33:00Z\",\"FrameSequence\":1,\"LastSourceId\":\"controlled\",\"LastSourceOrdinal\":1,\"LastFrameKind\":\"Trade\",\"NativeAcknowledgedSequence\":1,\"Sources\":[]}",WorkerV2Files.Json)!;
 [Fact]
 public async Task CapacityDeniedLifecycleNeverEntersAdapterOrLeavesAnUnownedStartedTask()
 {
  using var owner=Owner(Subject());var held=Enumerable.Range(0,owner.Profile.InFlight)
   .Select(_=>new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
  foreach(var item in held)owner.TrackEstablishedEffect(item.Task);
  var entries=0;
  try
  {
   var error=Assert.Throws<SupervisionException>(()=>{_ = FinancialOwnedExecutionSession.StartTrackedLifecycle(owner,
    ()=>{Interlocked.Increment(ref entries);return Task.FromResult(Cut());},default);});
   Assert.Equal("SUPERVISION.INFLIGHT_BOUND",error.Message);
   await Task.Yield();Assert.Equal(0,Volatile.Read(ref entries));
   Assert.Equal(held.Length,owner.Snapshot().UnjoinedEffects);
  }
  finally{foreach(var item in held)item.TrySetResult();await Task.WhenAll(held.Select(x=>x.Task));}
  // The supervisor retains its capacity failure; all actual physical tasks are nevertheless complete.
  await owner.JoinAsync();Assert.Equal(0,owner.Snapshot().UnjoinedEffects);Assert.Equal(0,entries);
 }

 [Fact]
 public async Task AdmissionWaitCancellationRetainsTheSameStartedLifecycleUntilPhysicalJoin()
 {
  using var owner=Owner(Subject());using var admission=new CancellationTokenSource();
  var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
  var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var entries=0;
  var actual=FinancialOwnedExecutionSession.StartTrackedLifecycle(owner,async()=>
  {Interlocked.Increment(ref entries);entered.SetResult();await release.Task;return Cut();},admission.Token);
  await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));Assert.Equal(1,owner.Snapshot().UnjoinedEffects);
  admission.Cancel();await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>actual.WaitAsync(admission.Token));
  Assert.False(actual.IsCompleted);var joining=owner.JoinAsync();Assert.False(joining.IsCompleted);
  release.SetResult();Assert.Equal(1UL,(await actual).NativeAcknowledgedSequence);Assert.True(await joining);
  Assert.Equal(1,entries);Assert.Equal(0,owner.Snapshot().UnjoinedEffects);Assert.False(owner.Snapshot().UntrackedPhysicalEffects);
 }

 [Fact]
 public async Task SynchronousAdapterFailureBelongsToTheReservedOriginalTask()
 {
  using var owner=Owner(Subject());var entries=0;
  var actual=FinancialOwnedExecutionSession.StartTrackedLifecycle(owner,
   ()=>{Interlocked.Increment(ref entries);throw new InvalidOperationException("Controlled lifecycle fault before first await");},default);
  await Assert.ThrowsAsync<InvalidOperationException>(()=>actual);Assert.True(await owner.JoinAsync());
  Assert.Equal(1,entries);Assert.Equal(1,owner.Snapshot().CompletedFaultedEffects);
  Assert.Equal(0,owner.Snapshot().UnjoinedEffects);Assert.False(owner.Snapshot().UntrackedPhysicalEffects);
 }

 [Fact]
 public async Task AlreadyCanceledAdmissionDoesNotInvokeTheAdapter()
 {
  using var owner=Owner(Subject());using var admission=new CancellationTokenSource();admission.Cancel();var entries=0;
  var actual=FinancialOwnedExecutionSession.StartTrackedLifecycle(owner,
   ()=>{Interlocked.Increment(ref entries);return Task.FromResult(Cut());},admission.Token);
  await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>actual);Assert.True(await owner.JoinAsync());
  Assert.Equal(0,entries);Assert.Equal(0,owner.Snapshot().UnjoinedEffects);Assert.Equal(0,owner.Snapshot().CompletedFaultedEffects);
 }
}
