using System.Collections.Immutable;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using static SnapshotAdapterFixture;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class AfternoonEntryDeadlinePolicyTests
{
 static long Ns(string time)=>(DateTimeOffset.Parse("2026-11-04T"+time+"-05:00",global::System.Globalization.CultureInfo.InvariantCulture).UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100;
 [Theory][InlineData("14:59:59.5000000")][InlineData("15:00:00")][InlineData("15:44:59.5000000")]
 public void Continuous_bear_window_does_not_expire_at_1500_and_retains_normal_candidate_ttl(string time)
 {
  var at=Ns(time);var flatten=Ns("15:45:00");var snapshot=Input(EsDailyStrategyCode.AfternoonBearExtension);
  // Explicit adopted policy fixture, independent of immutable historical prepared profiles.
  var declared=TomasAI.IFM.Domain.Reference.Shared.ParameterSets.EsDailyStrategyParameterSet.Create(TomasAI.IFM.Domain.Reference.Shared.ParameterSets.EsDailyStrategyKind.AfternoonBearExtension).EntryWindows;
  Assert.Single(declared);Assert.Equal(810,declared[0].StartMinute);Assert.Equal(945,declared[0].EndMinute);
  var windows=EsDailySnapshotWorkflowConfiguration.Windows(EsDailyStrategyCode.AfternoonBearExtension,new(2026,11,4),declared);
  var configuration=snapshot.Configuration.Value!;var settings=configuration.ConstructionSettings.Value!;
  configuration=configuration with{EffectiveEndNs=N(flatten),ConstructionSettings=P(settings with{Items=settings.Items.Select(p=>p.Name=="ContractLastTradingNs"?new EsDailyPolicyScalar(p.Name,N(flatten+86_400_000_000_000)):p).ToImmutableArray()})};
  var market=snapshot.Market.Value!;var quote=market.QuoteReceipt.Value!;
  snapshot=snapshot with
  {
   Configuration=P(configuration),
   InstrumentSession=P(snapshot.InstrumentSession.Value! with{Windows=P(windows),FlattenNs=N(flatten)}),
   ObservationCut=P(snapshot.ObservationCut.Value! with{SignalCreatedNs=N(at),KnowledgeCutNs=N(at)}),
   Market=P(market with{QuoteReceipt=P(quote with{EventNs=N(at),AvailableNs=N(at)})}),SnapshotHash=null
  };
  snapshot=snapshot with{SnapshotHash=EsDailySnapshotWire.Hash(snapshot,Limits)};
  var selected=Selected(snapshot) with{Checks=[EsDailyOperatorValidityCodec.Check(at+3_000_000_000,"Explicit controlled preceding-stage validity")]};
  var result=new EsDailySnapshotCompositionPolicy().Assess(snapshot,selected);
  Assert.True(result.Decision==EsDailyBusinessDecision.Composed,result.Explanation);
  var candidate=EsDailyComposedCandidateCodec.Read(result.Checks.Single(c=>c.RuleCode==EsDailyComposedCandidateCodec.CheckCode).Actual);
  Assert.Equal(Math.Min(at+1_000_000_000,flatten),candidate.ValidUntilNs);
  if(time.StartsWith("14:",StringComparison.Ordinal))Assert.True(candidate.ValidUntilNs>Ns("15:00:00"));
 }
}
