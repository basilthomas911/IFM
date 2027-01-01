using System.Collections.Immutable;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.ParameterSets.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;
using TomasAI.IFM.Shared.MarketData.Contracts.Historical;
public sealed class Sp04PreparationOwnerTests
{
 internal sealed class Clock:TimeProvider{public DateTimeOffset Now=new(2026,11,4,16,30,0,TimeSpan.Zero);public override DateTimeOffset GetUtcNow()=>Now;public long Ns=>(Now.UtcTicks-DateTime.UnixEpoch.Ticks)*100;}
 internal sealed class Fixture:IDisposable
 {
  internal readonly Clock Clock=new();internal readonly EsDailySnapshotPreparationMemory Memory=new();
  internal readonly IParameterSetsApi Parameters=Substitute.For<IParameterSetsApi>();internal readonly IEventSourceActorDbContext Source=Substitute.For<IEventSourceActorDbContext>();
  internal readonly IMarketDataQueryApi Market=Substitute.For<IMarketDataQueryApi>();internal readonly IConfigurationDbContext Database=Substitute.For<IConfigurationDbContext>();
  internal readonly IMarketSessionCalendar Calendar=new TomasAI.IFM.Application.MarketData.Databento.Historical.CmeFuturesMarketSessionCalendar();internal readonly ServiceProvider Services;
  internal readonly EsDailySnapshotPreparationOwner Owner;internal readonly ParameterSetVersion Root;internal readonly string Lineage="RawWithInitialBarCalibration.v1";
  internal AssignedEsDailyPublicationBundle Bundle=default!;
  internal readonly TomasAI.IFM.Application.Strategy.StrategyCatalog.IStrategyDeploymentReader DeploymentReader=Substitute.For<TomasAI.IFM.Application.Strategy.StrategyCatalog.IStrategyDeploymentReader>();
  internal EsDailyHistoryDefinition? History;internal string Front="ES20261218";
  static ParameterSetVersion Published(ParameterSetValue value){Assert.Empty(new EsDailyParameterModel(value.ComponentCode).ValidateTyped(value,value.SchemaVersion));return new(new(value.SetId,value.Version,value.ComponentCode,ParameterValueCodec.Hash(value)),"Controlled published owner fixture","No financial authority",1,ParameterVersionStatus.Published,"",new DateTime(2026,11,1,0,0,0,DateTimeKind.Utc),"test",new DateTime(2026,11,1,0,0,0,DateTimeKind.Utc)){Parameters=value};}
  internal Fixture(bool withWorkflow=false,Action<IServiceCollection>? configureServices=null)
  {
   var drafts=withWorkflow?Enum.GetValues<EsDailyStrategyKind>().ToDictionary(k=>k,k=>EsDailyExecutionCatalog.Create(k,1,stopRiskPolicy:new(1,.05m,2m,2),catalogVersion:2)):new Dictionary<EsDailyStrategyKind,EsDailyExecutionDraft>();
   var children=Enum.GetValues<EsDailyStrategyKind>().Select(k=>Published(ParameterSetValue.From(EsDailyStrategyParameterSet.Create(k) with{ParameterSetId=Guid.NewGuid(),Version=1,Workflow=withWorkflow?drafts[k].Reference:null}))).ToList();
   var guard=Published(ParameterSetValue.From(new EsDailyMorningGuardParameterSet{ParameterSetId=Guid.NewGuid(),Version=1,SourceLineage=Lineage,ForecastMonth=new(2026,11,1),HistoryStart=new(2026,5,1),HistoryEndExclusive=new(2026,11,1),HistoryFenceHash=new string('a',64),CalculationEventId=Guid.NewGuid(),HistoryWaves=20,Signal15Samples=19,MaximumEvidenceNs=1793404800000000000,AtrQ40=.6,EfficiencyQ40=.1,VwapQ80=.5,RthReturnQ80=1,DownsideQ60=.15}));children.Add(guard);var filter=Published(ParameterSetValue.From(new EsDailyFailureFilterParameterSet{ParameterSetId=Guid.NewGuid(),Version=1}));children.Add(filter);
   var portfolio=new EsDailyPortfolioParameterSet{ParameterSetId=Guid.NewGuid(),Version=1,Enabled=true,AccountAlias="Owner.Controlled",PortfolioId=10,FundId=20,Strategies=children.Take(4).Select(c=>c.Reference).ToArray(),Guard=guard.Reference,Filter=filter.Reference};Root=Published(ParameterSetValue.From(portfolio));
   var scope=EsDailyParameterScopeModel.Create(portfolio.AccountAlias,20,10);var assignment=new ParameterAssignmentRevision(EsDailyParameterScopeModel.AssignmentId(scope),scope,1,Root.Reference,true,ParameterApplicationPolicy.NextOperation,Clock.Now.UtcDateTime.AddDays(-1),"test");
   Bundle=new(assignment,Root,children.ToArray());Parameters.AssignedEsDailyBundleAsync(scope,Arg.Any<CancellationToken>()).Returns(_=>new ServiceOk<AssignedEsDailyPublicationBundle>(Bundle));
   var broker=Substitute.For<ITradeBroker>();broker.AccountAlias.Returns(portfolio.AccountAlias);
   Market.GetOnTheRunFuturesContractAsync("ES").Returns(_=>new ServiceOk<FuturesContractV3ReadModel>(Definition(Front)));
   Market.GetFuturesContractAsync(Arg.Any<string>()).Returns(c=>new ServiceOk<FuturesContractV3ReadModel>(Definition((string)c[0])));
   Source.GetEventStreamIdFromDbAsync(Arg.Any<string>()).Returns(c=>new EventStreamIdReadModel(101,(string)c[0]));
   Source.MapReduceActorEventStreamFromCreationWithCheckpointAsync<EsDailyHistoryCommandState,EsDailyHistoryStateSnapshottedEvent>(101,Arg.Any<Action<IEnumerable<EventStreamReadModel>>>(),Arg.Any<CancellationToken>()).Returns(c=>{
    if(History is {} h){var fact=new EsDailyHistoryStateSnapshottedEvent{Id=Guid.NewGuid(),EntityId=h.Id,CommandId=Guid.NewGuid(),Subject=new(ActorType.Event,EsDailyHistoryStateSnapshottedEvent.Actor,EsDailyHistoryStateSnapshottedEvent.Verb,h.Id.Format()),Definition=h};((Action<IEnumerable<EventStreamReadModel>>)c[1])([new(){EventVersion=71,StreamVersion=9,EventTypeName=typeof(EsDailyHistoryStateSnapshottedEvent).AssemblyQualifiedName!,EventData=EventLogMessagePackCodec.Shared.Serialize(fact)}]);}return ValueTask.CompletedTask;});
   var cfg=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"AppSettings:IntrinsicTimeStrategyWorkflow:PortfolioId","10"},{"AppSettings:IntrinsicTimeStrategyWorkflow:FundId","20"}}).Build();
   var services=new ServiceCollection();services.AddSingleton(new EsDailyConfiguredAccountScope(portfolio.AccountAlias));services.AddSingleton(Parameters);services.AddSingleton(new EsDailySourceReadStore(Source));services.AddSingleton(broker);services.AddSingleton(Market);services.AddSingleton(Database);services.AddSingleton(DeploymentReader);if(withWorkflow)Sp04PublishedGraphFixture.Configure(Database,DeploymentReader,Root,Clock.Now.UtcDateTime,drafts);services.AddSingleton(new TomasAI.IFM.Application.MarketData.Pricing.PricingSourceClockPolicy(0));services.AddSingleton(new EsDailyCanonicalLimits(128,4*1024*1024,100000));configureServices?.Invoke(services);Services=services.BuildServiceProvider();
   Owner=new(Services,cfg,Calendar,Clock,NullLogger<EsDailySnapshotPreparationOwner>.Instance,Memory);History=Complete(new(2026,11,4));
  }
  internal void PublishNewDeclaredGraph()
  {
   var drafts=Enum.GetValues<EsDailyStrategyKind>().ToDictionary(k=>k,k=>{
    var d=EsDailyExecutionCatalog.Create(k,1,stopRiskPolicy:new(1,.06m,4m,3),catalogVersion:3);var risk=d.Risk with{Version=3};
    return d with{Risk=risk,Definitions=d.Definitions.Select(n=>n.Key.Kind==TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.StrategyCatalogKind.Deployment?n with{PipelineParameters=n.PipelineParameters.Select(p=>p.Kind==TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.CatalogPipelineParameterKind.RiskManagement?p with{Version=3,Hash=risk.Hash()}:p).ToArray()}:n).ToArray()};
   });
   var children=Bundle.Children.Select(c=>c.Parameters is EsDailyStrategyParameterValue v?Published(ParameterSetValue.From(v.Value with{Version=2,Workflow=drafts[v.Value.Kind].Reference})):c).ToArray();
   var prior=((EsDailyPortfolioParameterValue)Bundle.Root!.Parameters!).Value;var root=Published(ParameterSetValue.From(prior with{Version=2,Strategies=children.Where(c=>c.Parameters is EsDailyStrategyParameterValue).Select(c=>c.Reference).ToArray()}));
   var scope=Bundle.Assignment!.Scope;Bundle=new(new(EsDailyParameterScopeModel.AssignmentId(scope),scope,2,root.Reference,true,ParameterApplicationPolicy.NextOperation,Clock.Now.UtcDateTime,"test"),root,children);
   Sp04PublishedGraphFixture.Configure(Database,DeploymentReader,root,Clock.Now.UtcDateTime,drafts);
  }
  static FuturesContractV3ReadModel Definition(string contract)=>new(contract,contract,"ES",contract,"FUT","USD","CME","50",new(2026,12,18),true);
  internal EsDailyHistoryDefinition Complete(DateOnly target)
  {
   var begin=new DateOnly(target.Year,target.Month,1).AddMonths(-6);var sessions=Enumerable.Range(0,target.DayNumber-begin.DayNumber).Select(i=>begin.AddDays(i)).Where(d=>d.DayOfWeek is not(DayOfWeek.Saturday or DayOfWeek.Sunday)).Select(d=>new EsDailyHistorySession{Date=d,Contract="ES20261218",Eligible=true,EligibilityReason="ControlledCompleteSource",SourceLineage=Lineage,SourceResolution="RawTrades.v1",CompletionEventId=Guid.NewGuid(),CompletionEventLogId=71,CompletionStreamVersion=9,SourceOrdinal=1000,CompletedThroughNs=(d.ToDateTime(new TimeOnly(22,0),DateTimeKind.Utc).Ticks-DateTime.UnixEpoch.Ticks)*100,MorningRows=[new(1,1,.5,.1,.2,.1)],Waves=[]}).ToArray();
   return new(new(Root.Reference.SetId,Lineage),1,sessions,[new(Guid.NewGuid(),new string('a',64))]);
  }
  internal Task Refresh(string contract="ES20261218",DateOnly? day=null)=>Owner.RefreshAsync(contract,day??new(2026,11,4),default);
  internal EsDailyAuthorizedSnapshotProjection Read(string contract="ES20261218",DateOnly? day=null,long? cut=null)=>Memory.Read(contract,day??new(2026,11,4),cut??Clock.Ns)!;
  public void Dispose(){Owner.Dispose();Services.Dispose();}
 }
 [Fact]public async Task MidSessionOwnerUsesFreshBundleAndCommittedCheckpointWithoutActivationOrReadiness()
 {
  using var f=new Fixture();var checkpoint=await new EsDailySourceReadStore(f.Source).HistorySnapshotAsync(f.History!.Id);Assert.NotNull(checkpoint);await f.Refresh();var result=f.Read();Assert.True(result.History is not null,result.Diagnostic);Assert.All(result.History!.Targets.Where(t=>t.Target!=EsDailyStrategyCode.MorningBear),t=>Assert.Equal("Ready",t.State));Assert.Equal("NotRequired",result.History.Targets.Single(t=>t.Target==EsDailyStrategyCode.MorningBear).State);Assert.Equal(1,f.Owner.CalculationCount);
  await f.Refresh();Assert.Equal(1,f.Owner.CalculationCount);Assert.All(f.Parameters.ReceivedCalls(),c=>Assert.Equal(nameof(IParameterSetsApi.AssignedEsDailyBundleAsync),c.GetMethodInfo().Name));
  // These real strategy publications deliberately omit workflow refs: no catalog/config defaults are fabricated.
  Assert.All(result.WorkflowTargets!.Values,t=>Assert.Equal(EsDailyFieldStatus.NotCaptured,t.Configuration!.Status));Assert.Empty(f.Database.ReceivedCalls());
 }
 [Fact]public async Task ActualScheduledCycleDiscoversMidSessionAndNewMonthFrontContract()
 {
  using var f=new Fixture();Assert.Empty(f.Memory.Requests());await f.Owner.RefreshScheduledAsync(default);Assert.Contains(("ES20261218",new DateOnly(2026,11,4)),f.Memory.Requests());Assert.NotNull(f.Read());
  f.Clock.Now=new(2026,12,1,16,30,0,TimeSpan.Zero);f.Front="ES20270319";f.History=f.Complete(new(2026,12,1));await f.Owner.RefreshScheduledAsync(default);Assert.Contains(("ES20270319",new DateOnly(2026,12,1)),f.Memory.Requests());Assert.NotNull(f.Read("ES20270319",new(2026,12,1)).History);
 }
 [Fact]public async Task ActualPublishedCatalogRiskComposerAndMarketProfilesReachOwnerPublication()
 {
  using var f=new Fixture(withWorkflow:true);await f.Refresh();var value=f.Read();Assert.True(value.History is not null,value.Diagnostic);
  Assert.All(value.WorkflowTargets!,pair=>{Assert.True(pair.Value.Configuration?.Status==EsDailyFieldStatus.Present,pair.Value.Configuration?.Reason);Assert.Equal("2",pair.Value.Configuration!.Value!.RiskSettings.Value!.Items.Single(p=>p.Name=="FuturesExecutionAllowanceTicks").Value.Value!.ExactText);Assert.True(pair.Value.Extensions.ContainsKey("ES.Daily.ResolvedPortfolioParameters.v1"));Assert.True(pair.Value.Extensions.ContainsKey("ES.Daily.ResolvedProduct.v1"));Assert.NotNull(pair.Value.Catalog!.Value);var cfg=pair.Value.Configuration.Value;Assert.Null(cfg.RequiredCapitalPerContract.Value);Assert.Equal(f.Clock.Ns.ToString(),cfg.EffectiveStartNs.Value!.ExactText);Assert.Equal((f.Clock.Ns+60_000_000_000L).ToString(),cfg.EffectiveEndNs.Value!.ExactText);Assert.Equal("0",cfg.ConstructionSettings.Value!.Items.Single(v=>v.Name=="MaximumSourceClockLeadMilliseconds").Value.Value!.ExactText);Assert.Equal("0.05",cfg.ConstructionSettings.Value.Items.Single(v=>v.Name=="VariantBalanceTolerance").Value.Value!.ExactText);Assert.True(pair.Value.Extensions.ContainsKey("ES.Daily.CapturedWorkflowBindingValidity.v1"));});
 }
 [Fact]public async Task ChangedExactPublishedGraphTakesEffectOnlyAtItsNewObservedCut()
 {
  using var f=new Fixture(withWorkflow:true);await f.Refresh();var first=f.Read();var cut=f.Clock.Ns;f.Clock.Now=f.Clock.Now.AddSeconds(10);f.PublishNewDeclaredGraph();await f.Refresh();var changed=f.Read();Assert.NotEqual(first.AuthorityHash,changed.AuthorityHash);Assert.Same(first,f.Read(cut:cut));
  Assert.Null(changed.History);Assert.Equal("IncompatibleBindingStagedAwaitingQualifiedSession",changed.Correction!.Disposition);
  foreach(var target in Enum.GetValues<EsDailyStrategyCode>()){var cfg=changed.WorkflowTargets![target].Configuration;if(target!=EsDailyStrategyCode.MorningBear){Assert.Equal(EsDailyFieldStatus.NotCaptured,cfg!.Status);continue;}Assert.True(cfg!.Status==EsDailyFieldStatus.Present,cfg.Reason);Assert.NotEqual(first.WorkflowTargets![target].Configuration!.Value!.RiskPolicy.Value,cfg.Value!.RiskPolicy.Value);Assert.Equal("3",cfg.Value.RiskSettings.Value!.Items.Single(p=>p.Name=="FuturesExecutionAllowanceTicks").Value.Value!.ExactText);}
  var next=new DateOnly(2026,11,5);f.Clock.Now=f.Clock.Now.AddDays(1);f.History=f.Complete(next);await f.Refresh(day:next);Assert.All(f.Read(day:next).WorkflowTargets!.Values,t=>Assert.Equal(EsDailyFieldStatus.Present,t.Configuration!.Status));
 }
 [Theory][InlineData(true)][InlineData(false)]
 public async Task InitialLateFamilyReadyDoesNotGetMistakenForCorrectionOfAnotherReadyFamily(bool missingGuard)
 {
  using var f=new Fixture();var complete=f.History!;f.History=complete with{Sessions=missingGuard?complete.Sessions.Skip(1).ToArray():complete.Sessions.SkipLast(1).ToArray()};await f.Refresh();var first=f.Read();Assert.Equal("Incomplete",first.History!.Targets.Single(t=>t.Target==EsDailyStrategyCode.MorningBull).State);
  f.Clock.Now=f.Clock.Now.AddSeconds(10);f.History=complete;await f.Refresh();var ready=f.Read();Assert.Null(ready.Correction);Assert.Equal("Ready",ready.History!.Targets.Single(t=>t.Target==EsDailyStrategyCode.MorningBull).State);Assert.NotNull(ready.AppliedGuardHistory);Assert.NotNull(ready.AppliedH2History);
  Assert.Equal(first.AvailableNs,missingGuard?ready.AppliedH2History!.AvailableNs:ready.AppliedGuardHistory!.AvailableNs);Assert.True((missingGuard?ready.AppliedGuardHistory!.AvailableNs:ready.AppliedH2History!.AvailableNs)>first.AvailableNs);
 }
 [Theory][InlineData("recipe")][InlineData("lineage")][InlineData("reference")]
 public async Task IncompatibleReadyBindingsStayStagedEvenAfterRepeatedRefresh(string change)
 {
  using var f=new Fixture(withWorkflow:true);await f.Refresh();var original=f.Read();var h=original.History!;var key=change switch{"recipe"=>h.Key with{RecipeHash="different-recipe"},"lineage"=>h.Key with{SourceLineage="CompletedSecondBars.v1"},_=>h.Key with{ReferenceHash="different-reference"}};
  var candidate=original with{AvailableNs=original.AvailableNs+10,AuthorityHash="changed-binding",History=h with{Key=key}};f.Memory.Publish(candidate);f.Memory.Publish(candidate with{AvailableNs=candidate.AvailableNs+10});var actual=f.Memory.Read(candidate.Contract,candidate.Session,candidate.AvailableNs+10)!;
  Assert.Null(actual.History);Assert.Equal("IncompatibleBindingStagedAwaitingQualifiedSession",actual.Correction!.Disposition);Assert.NotEqual(actual.Correction.AppliedPreparationIdentity,actual.Correction.StagedPreparationIdentity);Assert.NotNull(f.Memory.ReadStaged(candidate.Contract,candidate.Session));Assert.Same(original,f.Memory.Read(candidate.Contract,candidate.Session,original.AvailableNs));Assert.All(actual.WorkflowTargets!.Where(p=>p.Key!=EsDailyStrategyCode.MorningBear),p=>Assert.Equal(EsDailyFieldStatus.NotCaptured,p.Value.Configuration!.Status));Assert.Equal(EsDailyFieldStatus.Present,actual.WorkflowTargets[EsDailyStrategyCode.MorningBear].Configuration!.Status);
 }
 [Fact]public async Task MissingThenLateReadyAndCorrectionDoNotRewriteEarlierKnowledgeCuts()
 {
  using var f=new Fixture();var history=f.History!;f.History=null;await f.Refresh();var original=f.Read();var early=f.Clock.Ns;Assert.Null(original.History);
  f.Clock.Now=f.Clock.Now.AddSeconds(10);f.History=history;await f.Refresh();var ready=f.Read();Assert.True(ready.History is not null,ready.Diagnostic);Assert.Same(original,f.Read(cut:early));
  f.Clock.Now=f.Clock.Now.AddSeconds(10);f.History=history with{Sessions=history.Sessions.Select((s,i)=>i==0?s with{MorningRows=[new(2,1,.5,.1,.2,.1)]}:s).ToArray()};await f.Refresh();var corrected=f.Read();Assert.Equal(ready.History!.HistoryBytesHash,corrected.History!.HistoryBytesHash);Assert.Same(ready,f.Read(cut:ready.AvailableNs));Assert.True(corrected.AvailableNs>ready.AvailableNs);Assert.Equal("StagedAwaitingFutureQualifiedSession",corrected.Correction!.Disposition);Assert.NotEqual(ready.History.HistoryBytesHash,f.Memory.ReadStaged("ES20261218",new(2026,11,4))!.History!.HistoryBytesHash);
  var next=new DateOnly(2026,11,5);f.Clock.Now=f.Clock.Now.AddDays(1);f.History=f.Complete(next);f.History=f.History with{Sessions=f.History.Sessions.Select((s,i)=>i==0?s with{MorningRows=[new(2,1,.5,.1,.2,.1)]}:s).ToArray()};await f.Refresh(day:next);var future=f.Read(day:next);Assert.Null(future.Correction);Assert.Equal(next,future.History!.Key.Session);Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(MessagePack.MessagePackSerializer.Serialize(f.History))),future.History.HistoryBytesHash);
 }
 [Fact]public async Task ActualPreparedRosterAndNativeClockAreConsumedByActualSelectionRules()
 {
  using var f=new Fixture(withWorkflow:true);f.Clock.Now=new(2026,11,4,15,30,0,TimeSpan.Zero);
  f.History=f.History! with{Sessions=f.History.Sessions.Select(h=>h with{Waves=[new(EsDailyHistoryClock.Bull,1,h.CompletedThroughNs-100,h.CompletedThroughNs,true,true)]}).ToArray()};await f.Refresh();var published=f.Read();
  var epoch=Guid.NewGuid();var state=new EsDailySessionDefinition{Id=new(f.Root.Reference.SetId,new(2026,11,4),"ES20261218",f.Lineage),Activation=new(){SourceEpoch=epoch,CaptureOnly=true,RthOpenUtc=new(2026,11,4,14,30,0,DateTimeKind.Utc),FlattenUtc=new(2026,11,4,20,55,0,DateTimeKind.Utc),CalendarVersion="ControlledActualNativeInputs"}};
  var source=new EsDailySourceFactStore(8);var detector=new TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model.EsDailyOriginalAsymmetricDetector();var prices=new[]{6000m,5985m,6000m,6001.5m};
  var bar=(f.Clock.Ns/300_000_000_000L-1)*300_000_000_000L;var indicators=new EsDailyIndicatorEvidence{EmaEventId=Guid.NewGuid(),AtrEventId=Guid.NewGuid(),EmaEventLogId=71,AtrEventLogId=72,BarEndNs=bar,PublishedNs=bar+1_000_000_000,Ema20=6020,Ema50=6010,Ema200=6000,Atr14=10};
  for(var i=0;i<prices.Length;i++){var frame=new EsDailySourceFrame(i+1,f.Clock.Ns-(3-i)*1_000_000_000L,prices[i],1,indicators){OriginalSourceOrdinal=1404+i};var before=state;state=TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session.EsDailySessionCalculation.Observe(state,frame,detector);source.Record(epoch,frame,state.BullWave,state.BearWave,before.BullWave,before.BearWave,f.Clock.Ns);}
  Assert.Empty(state.Decisions);Assert.True(source.TryGet(epoch,1407,out var facts));var limits=new EsDailyCanonicalLimits(128,4*1024*1024,100000);
  var trigger=new TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture.EsDailySnapshotCaptureTrigger("Controlled.OwnerInterop","source.scope",Guid.NewGuid(),epoch.ToString("D"),1407,f.Clock.Ns,f.Clock.Ns,InstrumentFacts:published.InstrumentSession,SignalCreatedNs:f.Clock.Ns);
  var native=TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture.EsDailyRetainedFactsSnapshotAdapter.Create(facts!,trigger,f.Clock.Ns,limits);
  var aux=EsDailySnapshotPreparationProjection.CreateIndependent(published,trigger);var snapshot=TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture.EsDailySnapshotCapture.Capture(trigger,native,limits,aux).Single(s=>s.Identity.StrategyCode==EsDailyStrategyCode.MorningBull);
  var payload=snapshot.MorningBull.Value!;EsDailyField<T> P<T>(T value)where T:class=>EsDailyField<T>.Present(value);EsDailyField<EsDailyNumber> F(double value)=>P(new EsDailyNumber(EsDailyNumericType.Float64,"ratio","ControlledNativeFeatureInput.v1",BitsHex:BitConverter.DoubleToUInt64Bits(value).ToString("x16")));
  // Independently controlled feature/pressure/prior inputs; the H2/guard/roster/native tuples above are actual owning projections.
  snapshot=snapshot with{MorningBull=P(payload with{Features=P(new EsDailyMorningBullFeatures{AtrRatio=F(1),ReversalEfficiency=F(1),VwapDistanceT=F(0),RthReturnT=F(0),First15DownsideT=F(0)}),Pressure=P(new EsDailyPressureFacts{Qualification=P("Qualified"),Activity=F(1),Efficiency=F(1)})}),PriorContext=P(new EsDailyPriorContext{KnownConsumed=P(new EsDailyFlag(false))}),SnapshotHash=null};snapshot=snapshot with{SnapshotHash=EsDailySnapshotWire.Hash(snapshot,limits)};
  var h2=snapshot.MorningBull.Value!.History.Value!;Assert.Equal(EsDailyNativeClockIdentity.Bull,h2.ClockId.Value);Assert.Equal(h2.ClockId.Value,snapshot.MorningBull.Value.Wave.Value!.ClockId.Value);Assert.All(h2.ExpectedSessions.Value!.Items,session=>{Assert.NotNull(session.SessionId.Value);Assert.True(session.Complete.Value!.Value);Assert.True(session.Receipt.Value!.LogId.Value is not null);});
  var selection=TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.EsDailySnapshotEconomicRules.Assess(snapshot);Assert.True(selection.Candidate,selection.Explanation);Assert.Equal(.15m,selection.EntryFraction);Assert.Contains(selection.Checks,c=>c.RuleCode=="TS.PRESSURE_INPUTS"&&c.State=="Performed");
 }
 [Fact]public async Task MissingOriginalCompletionMetadataCannotPublishInventedSessionIdentityOrComplete()
 {
  using var f=new Fixture();f.History=f.History! with{Sessions=f.History.Sessions.Select(s=>s with{CompletionEventLogId=0}).ToArray()};await f.Refresh();var value=f.Read();Assert.Equal("Incomplete",value.History!.Targets.Single(t=>t.Target==EsDailyStrategyCode.MorningBull).State);Assert.All(value.History.SourceSessions,s=>{Assert.Null(s.SessionId);Assert.Null(s.Complete);});
 }
 [Fact]public async Task ActualCaptureAdmitsIndependentViewsByKnowledgeCutAndSessionNotPhysicalPublicationAsEffectivity()
 {
  using var f=new Fixture();await f.Refresh();var first=f.Read();var start=f.Clock.Ns;f.Clock.Now=f.Clock.Now.AddSeconds(10);f.History=f.History! with{Sessions=f.History.Sessions.Select((s,i)=>i==0?s with{MorningRows=[new(2,1,.5,.1,.2,.1)]}:s).ToArray()};await f.Refresh();
  var limits=new EsDailyCanonicalLimits(128,4*1024*1024,100000);var reader=new EsDailyPreparedSnapshotSourceReader(new TomasAI.IFM.Application.Api.Server.Core.DependencyInjection.EsDailyRetainedSnapshotSourceReader(new EsDailySourceFactStore(4),limits),f.Memory,new EsDailySnapshotFinancialMemory());
  var instrument=EsDailyField<EsDailyInstrumentSession>.Present(new(){Contract=EsDailyField<string>.Present("ES20261218"),ValueDate=EsDailyField<string>.Present("2026-11-04")});
  var trigger=new TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture.EsDailySnapshotCaptureTrigger("Synthetic.Controlled","owner.scope",Guid.NewGuid(),Guid.NewGuid().ToString("D"),1,start+1,f.Clock.Ns,InstrumentFacts:instrument,SignalCreatedNs:start+1);
  var views=reader.ReadAuxiliary(trigger);Assert.Contains(views,v=>v.SourceId.StartsWith("CommittedPreparation/",StringComparison.Ordinal));Assert.All(views,v=>Assert.Equal(0,v.EffectiveFromNs));
  var group=TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture.EsDailySnapshotCapture.Capture(trigger,null,limits,views);Assert.Equal(4,group.Length);var bull=group.Single(s=>s.Identity.StrategyCode==EsDailyStrategyCode.MorningBull);Assert.Equal(first.History!.HistoryBytesHash,bull.Preparation.Value!.ContentSha256.Value);Assert.True(bull.Extensions.ContainsKey("ES.Daily.StagedPreparationCorrection.v1"));
  var oldViews=reader.ReadAuxiliary(trigger with{KnowledgeCutNs=start});Assert.DoesNotContain(oldViews,v=>v.SourceId.StartsWith("StagedPreparationCorrection/",StringComparison.Ordinal));Assert.All(oldViews,v=>Assert.True(v.AvailableNs<=start));
 }
 [Fact]public async Task OwnerMonthAndContractRollUseFreshRosterIdentityAndRetainOldPublication()
 {
  using var f=new Fixture();await f.Refresh();var old=f.Read();var next=new DateOnly(2026,12,1);f.Clock.Now=new(2026,12,1,16,30,0,TimeSpan.Zero);f.Front="ES20270319";f.History=f.Complete(next);await f.Refresh("ES20270319",next);var rolled=f.Read("ES20270319",next);
  Assert.Equal("ES20270319",rolled.History!.Key.Contract);Assert.Equal(next,rolled.History.Key.Session);Assert.NotEqual(old.History!.Key,rolled.History.Key);Assert.Same(old,f.Read());Assert.All(rolled.History.GuardRoster,d=>Assert.InRange(d,new DateOnly(2026,6,1),new DateOnly(2026,11,30)));
 }
 [Fact]public async Task MissingExpectedSessionStaysUnavailableAndChangedLineageCannotReuseHistory()
 {
  using var f=new Fixture();f.History=f.History! with{Sessions=f.History.Sessions.SkipLast(1).ToArray()};await f.Refresh();Assert.Equal("Incomplete",f.Read().History!.Targets.Single(t=>t.Target==EsDailyStrategyCode.MorningBull).State);
  f.Clock.Now=f.Clock.Now.AddSeconds(10);f.History=f.Complete(new(2026,11,4)) with{Id=new(f.Root.Reference.SetId,"CompletedSecondBars.v1")};await f.Refresh();Assert.Null(f.Read().History);Assert.Contains("HistoryUnavailable",f.Read().Diagnostic);
 }
}
