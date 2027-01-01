using System.Collections.Immutable;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.MarketCondition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.MarketCondition.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.MarketCondition.Model;
using TomasAI.IFM.Framework.Caching;

[Collection("CalendarSourcePublication")]
public sealed class RuntimeSourceAuxiliaryCacheTests
{
 const string Contract="ES20261218";
 static readonly DateOnly Day=new(2026,11,9);
 static readonly DateTime At=new(2026,11,9,14,30,0,DateTimeKind.Utc);
 static readonly EsDailyCanonicalLimits Limits=new(128,4*1024*1024,100000);
 static long Ns(DateTime value)=>checked((value.Ticks-DateTime.UnixEpoch.Ticks)*100);
 static EsDailySnapshotCaptureTrigger Trigger()=>new("IN04","source-role",Guid.NewGuid(),EventNs:Ns(At),KnowledgeCutNs:Ns(At),SignalCreatedNs:Ns(At),GeneratedNs:Ns(At));
 static EsDailyAuthorizedSnapshotProjection Projection(string tag,long at)=>new(Contract,Day,tag,at,EsDailyField<EsDailyResolvedConfiguration>.Missing(tag),null,tag);
 static MarketConditionEventRiskConfiguration Policy()=>new(){HighImpactBeforeMinutes=15,HighImpactAfterMinutes=10,RateDecisionBeforeMinutes=30,RateDecisionAfterMinutes=20};
 static EsDailyResolvedConfiguration Configuration()=>new(){CoverageLimits=EsDailyField<EsDailyPolicyScalars>.Present(new(){Items=[Scalar("HighImpactBeforeMinutes",15),Scalar("HighImpactAfterMinutes",10),Scalar("RateDecisionBeforeMinutes",30),Scalar("RateDecisionAfterMinutes",20)]})};
 static EsDailyPolicyScalar Scalar(string name,int value)=>new(name,EsDailySnapshotCapture.Number(value,"minutes"));
 static EsDailySnapshotAuxiliaryPublication[] Supplied(EsDailySnapshotCaptureTrigger trigger)=>[new(trigger.Namespace,trigger.EvaluationScopeId,Contract,"2026-11-09","configuration",Ns(At.AddHours(-1)),0,ImmutableDictionary<EsDailyStrategyCode,EsDailySnapshotAuxiliaryTarget>.Empty.Add(EsDailyStrategyCode.MorningBull,new(){Configuration=EsDailyField<EsDailyResolvedConfiguration>.Present(Configuration())}))];
 static MarketConditionPreparedCalendarFacts Facts()=>new(ReadCacheInvalidation.Calendar,Day,Day,30,20,At.AddHours(-1),At,At,"UTC",new MarketConditionCalendarDownloadEvidence{CoverageConfirmed=true,CheckedAtUtc=At,FromDate=Day,ToDate=Day,ValidUntilUtc=At.AddMinutes(30)},[new EconomicCalendarReadModel{CountryCode="US",EventName="FOMC rate decision",EventDate=At.AddHours(1),CreatedOn=At.AddHours(-1),Impact="High"}]);

 [Fact] public void Runtime_preparation_reads_reuse_payload_references_and_preserve_asof_scope()
 {
  var memory=new EsDailySnapshotPreparationMemory();var trigger=Trigger();memory.Publish(Projection("published",10));
  ImmutableArray<EsDailySnapshotAuxiliaryPublication> first,second;
  using(var hot=EsDailyRuntimeHotPathScope.Enter())
  {
   Assert.Empty(memory.ReadRuntimeAuxiliary(trigger,Contract,Day,9));
   first=memory.ReadRuntimeAuxiliary(trigger,Contract,Day,10);
   second=memory.ReadRuntimeAuxiliary(trigger with{Namespace="other",EvaluationScopeId="other-role"},Contract,Day,10);
  }
  Assert.Equal(6,first.Length);Assert.Equal(first.Length,second.Length);
  for(var index=0;index<first.Length;index++){Assert.Same(first[index].Targets,second[index].Targets);Assert.Equal("other",second[index].Namespace);Assert.Equal("other-role",second[index].EvaluationScopeId);}
  Assert.Equal("published",memory.ReadRetained(Contract,Day,10).Single().AuthorityHash);
 }
 [Fact] public void Runtime_preparation_cache_retains_eight_versions_and_retires_only_owned_partition()
 {
  var memory=new EsDailySnapshotPreparationMemory();var trigger=Trigger();memory.Publish(Projection("ordinary",1));var run=Guid.NewGuid();
  using(FinancialDecisionStateScope.Enter(run))
  {
   Assert.Empty(memory.ReadRuntimeAuxiliary(trigger,Contract,Day,100));
   for(var version=1;version<=10;version++)memory.Publish(Projection("v"+version,version));
   Assert.Equal(8*6,memory.ReadRuntimeAuxiliary(trigger,Contract,Day,100).Length);
  }
  memory.RetireRun(run);
  using(FinancialDecisionStateScope.Enter(run))Assert.Empty(memory.ReadRuntimeAuxiliary(trigger,Contract,Day,100));
  Assert.Equal(6,memory.ReadRuntimeAuxiliary(trigger,Contract,Day,100).Length);
 }
 [Fact] public void First_calendar_runtime_miss_does_not_prepare_or_encode_and_primed_reads_reuse_target()
 {
  var cache=new MarketConditionCalendarFactsCache();cache.Publish(Facts());var trigger=Trigger();var supplied=Supplied(trigger);
  using(var hot=EsDailyRuntimeHotPathScope.Enter())Assert.Null(EsDailySnapshotCalendarPublication.ReadRuntime(cache,trigger,Contract,Day,supplied));
  Assert.True(EsDailySnapshotCalendarPublication.PrimeRuntime(cache,Policy(),At,At,Limits));
  EsDailySnapshotAuxiliaryPublication? first,second;
  using(var hot=EsDailyRuntimeHotPathScope.Enter())
  {
   first=EsDailySnapshotCalendarPublication.ReadRuntime(cache,trigger,Contract,Day,supplied);
   second=EsDailySnapshotCalendarPublication.ReadRuntime(cache,trigger,Contract,Day,supplied);
  }
  Assert.NotNull(first);Assert.NotNull(second);Assert.Same(first.Targets[EsDailyStrategyCode.MorningBull],second.Targets[EsDailyStrategyCode.MorningBull]);
  Assert.Single(first.Targets[EsDailyStrategyCode.MorningBull].Market!.Value!.EconomicEvents.Value!.Items);
 }
 [Fact] public void Primed_calendar_preserves_knowledge_cut_expiry_and_configuration_scope()
 {
  var cache=new MarketConditionCalendarFactsCache();cache.Publish(Facts());var trigger=Trigger();var supplied=Supplied(trigger);Assert.True(EsDailySnapshotCalendarPublication.PrimeRuntime(cache,Policy(),At,At,Limits));
  using(var hot=EsDailyRuntimeHotPathScope.Enter())
  {
   Assert.Null(EsDailySnapshotCalendarPublication.ReadRuntime(cache,trigger with{KnowledgeCutNs=Ns(At)-1},Contract,Day,supplied));
   Assert.Null(EsDailySnapshotCalendarPublication.ReadRuntime(cache,trigger with{GeneratedNs=Ns(At.AddMinutes(30)),KnowledgeCutNs=Ns(At.AddMinutes(30))},Contract,Day,supplied));
   Assert.Null(EsDailySnapshotCalendarPublication.ReadRuntime(cache,trigger,Contract,Day,[supplied[0] with{EvaluationScopeId="foreign"}]));
  }
 }
 [Fact] public void Calendar_generation_invalidation_requires_background_reprime()
 {
  var cache=new MarketConditionCalendarFactsCache();cache.Publish(Facts());var trigger=Trigger();var supplied=Supplied(trigger);Assert.True(EsDailySnapshotCalendarPublication.PrimeRuntime(cache,Policy(),At,At,Limits));
  ReadCacheInvalidation.CalendarChanged();
  using(var hot=EsDailyRuntimeHotPathScope.Enter())Assert.Null(EsDailySnapshotCalendarPublication.ReadRuntime(cache,trigger,Contract,Day,supplied));
  Assert.False(EsDailySnapshotCalendarPublication.PrimeRuntime(cache,Policy(),At,At,Limits));
  cache.Publish(Facts());Assert.True(EsDailySnapshotCalendarPublication.PrimeRuntime(cache,Policy(),At,At,Limits));
  using(var hot=EsDailyRuntimeHotPathScope.Enter())Assert.NotNull(EsDailySnapshotCalendarPublication.ReadRuntime(cache,trigger,Contract,Day,supplied));
 }
 [Fact] public void Calendar_priming_cannot_be_called_by_the_strategy_hot_path()
 {
  var cache=new MarketConditionCalendarFactsCache();cache.Publish(Facts());
  using var hot=EsDailyRuntimeHotPathScope.Enter();
  var failure=Assert.Throws<InvalidOperationException>(()=>EsDailySnapshotCalendarPublication.PrimeRuntime(cache,Policy(),At,At,Limits));
  Assert.Contains("RUNTIME_BOUNDARY_ONLY:Calendar.PrimeRuntime",failure.Message);
 }
 [Theory][InlineData(false)][InlineData(true)]
 public void Newer_calendar_publication_cannot_fall_back_to_older_primed_payload(bool confirmed)
 {
  var cache=new MarketConditionCalendarFactsCache();var original=Facts();cache.Publish(original);var trigger=Trigger();var supplied=Supplied(trigger);Assert.True(EsDailySnapshotCalendarPublication.PrimeRuntime(cache,Policy(),At,At,Limits));
  var later=At.AddTicks(10);cache.Publish(original with{AvailableAtUtc=later,ValidatedAtUtc=later,Coverage=original.Coverage with{CoverageConfirmed=confirmed}});
  var next=trigger with{KnowledgeCutNs=Ns(later)};
  using(var hot=EsDailyRuntimeHotPathScope.Enter())Assert.Null(EsDailySnapshotCalendarPublication.ReadRuntime(cache,next,Contract,Day,supplied));
  Assert.Equal(confirmed,EsDailySnapshotCalendarPublication.PrimeRuntime(cache,Policy(),At,later,Limits));
  using(var hot=EsDailyRuntimeHotPathScope.Enter())Assert.Equal(confirmed,EsDailySnapshotCalendarPublication.ReadRuntime(cache,next,Contract,Day,supplied) is not null);
 }
 [Fact] public void Calendar_zero_copy_read_reuses_frozen_version_and_legacy_read_still_copies()
 {
  var cache=new MarketConditionCalendarFactsCache();cache.Publish(Facts());
  Assert.True(cache.TryReadRuntime(Policy(),At,At,out var first));Assert.True(cache.TryReadRuntime(Policy(),At,At,out var second));Assert.Same(first,second);
  Assert.True(cache.TryRead(Policy(),At,At,out var legacy));Assert.NotSame(first,legacy);Assert.NotSame(first!.Rows[0],legacy!.Rows[0]);
 }
}
