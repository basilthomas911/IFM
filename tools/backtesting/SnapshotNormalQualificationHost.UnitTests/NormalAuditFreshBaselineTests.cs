using Ifm.SnapshotControllerProbe;
using Ifm.SnapshotNormalQualification;
public sealed class NormalAuditFreshBaselineTests
{
 static PrivateSnapshotObservationResult Empty()=>new(1,"controlled","Partial","owned","owner",null,true,"RepeatableRead",true,false,false,true,false,false,new('a',64),new('b',64),new('c',64),4,0,0,[],[],[],[],new('d',64));
 [Fact] public void GenuinelyEmptyObservationDoesNotRequirePostRunCompleteness()=>NormalAuditFreshBaseline.Require(Empty());
 [Theory][InlineData("trade.es_daily_strategy_signal_state")][InlineData("trade.es_daily_strategy_operator_decision")][InlineData("trade.es_daily_strategy_selection_group")]
 public void OrphanProjectionWithNoSourceIsNotAFreshDatabase(string table)
 {
  var orphan=Empty() with{TotalRows=1,Tables=[new("trade",table,1,[new('e',64)])]};
  Assert.Empty(orphan.SourceEvents);Assert.Throws<InvalidDataException>(()=>NormalAuditFreshBaseline.Require(orphan));
 }
}
