using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;

public sealed class RamMetadataAccessPolicyTests
{
 static (ReplayGeneration Owner,ReplayTimeProvider Clock,ReplayCausalBarrier Barrier) Owner()
 {
  var owner=new ReplayGeneration(Guid.NewGuid(),1);
  var clock=new ReplayTimeProvider(new(2026,11,4,14,30,0,TimeSpan.Zero),owner);
  return(owner,clock,new(owner));
 }
 [Fact] public void RejectsForeignOwner()
 {
  var s=Owner();Assert.Throws<UnauthorizedAccessException>(()=>new BacktestingRamMetadataAccessPolicy(new(Guid.NewGuid(),1),s.Clock,s.Barrier,CancellationToken.None));
 }
 [Fact] public void RequiresAnActualCurrentFrameForReadsAndWrites()
 {
  var s=Owner();var policy=new BacktestingRamMetadataAccessPolicy(s.Owner,s.Clock,s.Barrier,CancellationToken.None);
  Assert.Throws<UnauthorizedAccessException>(()=>policy.Demand(ParameterCapability.Read));
  Assert.Throws<UnauthorizedAccessException>(()=>policy.Demand(ParameterCapability.Publish));
 }
 [Fact] public void ActualFrameAllowsOnlyExistingMetadataCapabilitiesAndCannotBeReusedAfterJoin()
 {
  var s=Owner();var policy=new BacktestingRamMetadataAccessPolicy(s.Owner,s.Clock,s.Barrier,CancellationToken.None);
  var root=s.Barrier.BeginFrame(s.Owner,1);
  using(s.Clock.EnterReplayFrame(s.Owner.RunId,s.Clock.WorkerGenerationId,root.FrameId)){
   foreach(var capability in new[]{ParameterCapability.Read,ParameterCapability.Author,ParameterCapability.Publish,ParameterCapability.Assign})policy.Demand(capability);
   Assert.Throws<UnauthorizedAccessException>(()=>policy.Demand(ParameterCapability.Retire));
   root.CompleteAfterDurableEffectsRegistered();
   Assert.Throws<InvalidOperationException>(()=>policy.Demand(ParameterCapability.Publish));
  }
 }
 [Fact] public void ExpiredOwnerCannotUseItsStillOpenFrame()
 {
  var s=Owner();using var lifetime=new CancellationTokenSource();
  var policy=new BacktestingRamMetadataAccessPolicy(s.Owner,s.Clock,s.Barrier,lifetime.Token);var root=s.Barrier.BeginFrame(s.Owner,1);
  using(s.Clock.EnterReplayFrame(s.Owner.RunId,s.Clock.WorkerGenerationId,root.FrameId)){
   lifetime.Cancel();Assert.Throws<OperationCanceledException>(()=>policy.Demand(ParameterCapability.Read));
   Assert.Throws<OperationCanceledException>(()=>policy.Demand(ParameterCapability.Assign));root.CompleteAfterDurableEffectsRegistered();
  }
 }
}