using System.Collections.Immutable;
using Ifm.SnapshotFinancialRuntimeAdapter;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed partial class ActionTapeTests
{
 [Theory][InlineData("subject")][InlineData("case")][InlineData("raw")][InlineData("missing-family")][InlineData("duplicate-family")][InlineData("source-bound")][InlineData("duplicate-action")]
 public void Foreign_inputs_and_incomplete_groups_cannot_cross_source_binding(string fault)
 {
  var s=Inputs();var t=Tape(Subject(),s);if(fault=="case")t=t with{SnapshotCase=Pin("other.json")};if(fault=="raw")t=t with{OriginalRawSource=Pin("other.dbn")};if(fault=="missing-family")s=s.RemoveAt(0);if(fault=="duplicate-family")s=s.SetItem(0,s[1]);if(fault=="source-bound")t=t with{Actions=[t.Actions[0] with{OriginalRawOrdinal=1711}]};if(fault=="duplicate-action")t=t with{Actions=[t.Actions[0],t.Actions[0]]};var subject=fault=="subject"?t.Subject with{RunId=Guid.NewGuid()}:t.Subject;
  Assert.Throws<InvalidDataException>(()=>FinancialSnapshotActionPlan.Validate(t,subject,Pin("input.json"),Pin("source.dbn"),1710,s));
 }
 [Fact]public void Two_explicit_triggers_at_one_source_cut_keep_both_groups_in_declared_order()
 {
  var first=Inputs();var trigger=Guid.NewGuid();var second=first.Select(x=>x with{Identity=x.Identity with{GroupId=x.Identity.GroupId+"/second",OriginalTriggerId=trigger,EvaluationId=x.Identity.EvaluationId+"/second",SnapshotId=x.Identity.SnapshotId+"/second"}}).ToImmutableArray();
  var t=Tape(Subject(),first);t=t with{Actions=[t.Actions[0],t.Actions[0] with{ActionId=Guid.NewGuid(),GroupId=second[0].Identity.GroupId,ActionSequence=1}]};var result=Validate(t,first.AddRange(second)).AtActuallyAppliedSource(1407,Available);
  Assert.Equal(2,result.Length);Assert.Equal(first[0].Identity.GroupId,result[0].Source.GroupId);Assert.Equal(second[0].Identity.GroupId,result[1].Source.GroupId);
 }
}
