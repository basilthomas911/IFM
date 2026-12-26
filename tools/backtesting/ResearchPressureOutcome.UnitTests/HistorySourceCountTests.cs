using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
public partial class PressureOutcomeTests
{
 [Theory][InlineData(null)][InlineData(-1)][InlineData(6)]public void MissingOrInvalidSourcePriorCountIsUnavailable(int? count){var s=Snapshots()[0];var payload=s.MorningBull.Value!;var actual=EsDailySnapshotEconomicRules.Assess(s with{MorningBull=P(payload with{History=P(payload.History.Value! with{PriorSessions=count is{} n?N(n):null})})});Assert.Null(actual.Candidate);Assert.Equal(count is null?"History.PriorSessions":"History.PriorSessions.ValidSourceCount",actual.MissingField);}
}
