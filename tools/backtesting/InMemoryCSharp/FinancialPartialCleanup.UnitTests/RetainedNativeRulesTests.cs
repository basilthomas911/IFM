using Ifm.SnapshotFinancialAggregateAdapter;
using Ifm.SnapshotFinancialCausality;
using TomasAI.IFM.Application.Backtesting.Replay;
public sealed class RetainedNativeRulesTests
{
 [Fact]public void Exact_root_and_unreleased_lease_match_without_completing_source()
 {
  var identity=new ReplayGeneration(Guid.NewGuid(),1);var barrier=new FinancialCausalBarrier(identity,8);var original=barrier.BeginFrame(identity,1);
  FinancialRetainedNativeCleanupRules.Require(original,original.FrameId,original.FrameId,false);
  Assert.Equal(1,barrier.OutstandingCount);Assert.Throws<InvalidOperationException>(()=>barrier.QuiescentFrameSequence(identity));
 }
 [Theory][InlineData("failed")][InlineData("absent")][InlineData("lease")][InlineData("released")]
 public void Foreign_or_already_released_lease_is_rejected(string change)
 {
  var identity=new ReplayGeneration(Guid.NewGuid(),1);var barrier=new FinancialCausalBarrier(identity,8);var original=barrier.BeginFrame(identity,1);
  Guid? failed=original.FrameId;var lease=original.FrameId;var released=false;
  if(change=="failed")failed=Guid.NewGuid();if(change=="absent")failed=null;if(change=="lease")lease=Guid.NewGuid();if(change=="released")released=true;
  Assert.Throws<InvalidDataException>(()=>FinancialRetainedNativeCleanupRules.Require(original,failed,lease,released));Assert.Equal(1,barrier.OutstandingCount);
 }
}
