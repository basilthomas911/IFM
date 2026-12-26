using System.Collections.Immutable;
using Ifm.SnapshotFinancialNormalRoot;
using Ifm.SnapshotFinancialRuntimeAdapter;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
public sealed partial class ActionTapeTests
{
 [Fact] public void Actual_four_target_completion_does_not_require_strategy_audit()
 {
  var snapshots=Inputs();var frame=Guid.NewGuid();var targets=snapshots.Select(s=>new SnapshotTargetInvocation(s.Identity.EvaluationId,"SharedConsumerCompleted")).ToImmutableArray();
  var dispatch=new FinancialSnapshotGroupDispatch(frame,snapshots[0].Identity.GroupId,targets){SharedDispatchMeasurement=new(targets,TimeSpan.Zero,0)};
  Assert.Null(dispatch.ActualAuditDrain);
  FinancialSnapshotDispatchCompletion.Require(dispatch,frame,snapshots[0].Identity.GroupId,snapshots);
 }
 [Theory] [InlineData("frame")] [InlineData("group")] [InlineData("foreign")] [InlineData("duplicate")] [InlineData("incomplete")] [InlineData("failed")] [InlineData("unmeasured")] [InlineData("substituted")]
 public void Completion_cannot_substitute_the_actual_original_frame_or_targets(string tamper)
 {
  var snapshots=Inputs();var frame=Guid.NewGuid();var group=snapshots[0].Identity.GroupId;
  var original=snapshots.Select(s=>new SnapshotTargetInvocation(s.Identity.EvaluationId,"SharedConsumerCompleted")).ToImmutableArray();var targets=original;
  if(tamper=="foreign")targets=targets.SetItem(0,targets[0] with{EvaluationId="foreign"});
  if(tamper=="duplicate")targets=targets.SetItem(0,targets[1]);
  if(tamper=="incomplete")targets=targets.RemoveAt(0);
  if(tamper=="failed")targets=targets.SetItem(0,targets[0] with{FailureCategory="ActualFailure"});
  var dispatch=new FinancialSnapshotGroupDispatch(tamper=="frame"?Guid.NewGuid():frame,tamper=="group"?"foreign":group,targets){SharedDispatchMeasurement=tamper=="unmeasured"?null:new(tamper=="substituted"?original.SetItem(0,original[0] with{EvaluationId="different"}):targets,TimeSpan.Zero,0)};
  Assert.Throws<InvalidDataException>(()=>FinancialSnapshotDispatchCompletion.Require(dispatch,frame,group,snapshots));
 }
}


