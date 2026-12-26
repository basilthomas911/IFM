using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.ResearchCausalSnapshots;
public static class ResearchCaseAuthoring
{
 public static EsDailySnapshotCase FirstSourceGroup(HistoricalProducerArtifact producer,IReadOnlyList<EsDailyStrategySnapshot> all,IReadOnlyList<EsDailyScenarioOrder> scenario,EsDailyEffectPolicy effect,string? caseId=null)
 {
  if(effect.PolicyId!="SnapshotWorkflowResearchComparison.Effects.v1"||effect.HandoffDisposition!="NotDispatchedByProfile"||!effect.ForbiddenEffects.Contains("BrokerSubmission")||!effect.ForbiddenEffects.Contains("CashMutation")||effect.AllowedEffects.Any(e=>e is "BrokerSubmission" or "CashMutation" or "OrderMutation" or "FillMutation" or "PositionMutation" or "FinancialReservation" or "FinancialRecovery"))throw new InvalidDataException("RESEARCH.EXACT_NONFINANCIAL_EFFECT_POLICY_REQUIRED");
  var first=scenario.OrderBy(s=>long.Parse(s.EventNs.ExactText!,CultureInfo.InvariantCulture)).ThenBy(s=>s.Priority).ThenBy(s=>s.ItemId,StringComparer.Ordinal).First();var group=TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Research.EsDailyHistoricalScenarioCodec.Read(first.Input).GroupId;var peers=all.Where(s=>s.Identity.GroupId==group).ToImmutableArray();if(peers.Length!=4)throw new InvalidDataException("RESEARCH.FOUR_FIRST_SOURCE_TARGETS");
  EsDailyNumber N(long n,string unit)=>new(EsDailyNumericType.Int64,unit,"SP15.SourceDerivedCase.v1",ExactText:n.ToString(CultureInfo.InvariantCulture));
  var source=producer.Manifest.SourceInventory;var prep=producer.Manifest.Inputs.Where(r=>r.Id is "completed-history" or "implementation-owners").ToImmutableArray();
  var value=new EsDailySnapshotCase{CaseId=caseId??"SP15.Nov3.FirstChronologicalModeledIti.SourceScope.v1",ContentHash="",Profile=EsDailyProfile.SnapshotWorkflowResearchComparison,
   Provenance=new(){Classification=EsDailyField<string>.Present("PreservedSourceWithExplicitHistoricalAvailabilityModel"),SourceModelId=EsDailyField<string>.Present("OriginalCsvRaw12.CausalPrefix.v1"),SourceModelVersion=EsDailyField<string>.Present("1"),DerivationId=EsDailyField<string>.Present(producer.Manifest.ProducerId)},
   FreshState=new(peers[0].Identity.Namespace,"SnapshotWorkflowResearchComparison.Resources.v1","NonExecuting","NoFinancialAccount",["StrategyConsumption","AuditProjection"],prep),
   Clock=new("SP15.Nov3.ModeledAvailability.Identity.v1","1","Original.ExchangeUTC.WithDeclaredAvailability","HistoricalModeledAvailability.UTC","Physical.Monotonic",N(0,"ns"),N(0,"ns"),N(1,"ratio"),N(1,"ratio")),EffectPolicy=effect,Snapshots=peers,CausalSourceManifests=[HistoricalScenarioProducer.Reference(producer,"producer.json"),source,..producer.Manifest.Inputs.Where(r=>r.Id is "availability" or "completed-history" or "implementation-owners" or "original-source-proof")],Scenario=[first],
   RequiredEvents=["EsDailyStrategySignalDecisionRecorded","EsDailyStrategyPipelineDecisionRecorded","EsDailyStrategyEvaluationFinalized"],RequiredProjections=["es_daily_strategy_signal_state","es_daily_strategy_operator_decision","es_daily_strategy_selection_group"],
   Completion=new(N(1800000000000,"ns"),N(30000000000,"ns"),N(30000000000,"ns"),["StrategyAuditSource","StrategyReadModels","EffectAudit","WorkerFinalization"],["WorkerJoined","ResourceRetired"])};
  var json=EsDailySnapshotJson.CreateOptions();return value with{ContentHash=EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(value,json),true),new(128,33554432,100000))};
 }
}
