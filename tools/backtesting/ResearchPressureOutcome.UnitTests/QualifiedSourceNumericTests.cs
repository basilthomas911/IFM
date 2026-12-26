using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
public partial class PressureOutcomeTests
{
 [Theory][InlineData("Activity")][InlineData("Efficiency")][InlineData("Severity")]
 public void QualifiedSourceMustSupplyActualNumericInputs(string field){var s=Snapshots()[0];var payload=s.MorningBull.Value!;var pressure=payload.Pressure.Value!;var history=payload.History.Value!;if(field=="Activity")pressure=pressure with{Activity=new()};else if(field=="Efficiency")pressure=pressure with{Efficiency=new()};else history=history with{FailureSeverity=new()};var actual=EsDailySnapshotEconomicRules.Assess(s with{MorningBull=P(payload with{Pressure=P(pressure),History=P(history)})});Assert.Null(actual.Candidate);Assert.Equal(field=="Severity"?"History.FailureSeverity":"Pressure."+field,actual.MissingField);Assert.DoesNotContain(actual.Checks,c=>c.RuleCode=="TS.PRESSURE_OUTCOME");}
 [Theory][InlineData(false)][InlineData(true)]
 public void SourceFaultCannotBecomeValidBaselineFallback(bool historyFault){var s=Snapshots()[0];var payload=s.MorningBull.Value!;var pressure=payload.Pressure.Value! with{Qualification=P("Unqualified"),Activity=historyFault?new():new(){Status=EsDailyFieldStatus.SourceFault}};var history=payload.History.Value! with{Qualified=P(new EsDailyFlag(false)),FailureSeverity=historyFault?new(){Status=EsDailyFieldStatus.SourceFault}:new()};var actual=EsDailySnapshotEconomicRules.Assess(s with{MorningBull=P(payload with{Pressure=P(pressure),History=P(history)})});Assert.Null(actual.Candidate);Assert.Equal(historyFault?"History.FailureSeverity":"Pressure.Activity",actual.MissingField);}
}
