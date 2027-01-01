using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Storage.EsDailySnapshot.Binary;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using System.Collections.Immutable;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using IFM.Qualification.EsDailyLiveSource;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Resident.Runner;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Framework.MarketData.DataBento;
using Xunit;
public sealed class LiveSourceIntegrationTests
{
 [Fact]public Task Offline_historical_fixture_exercises_new_live_runtime_through_composition_without_feed_or_finance()=>Exercise(false);
 [Fact]public Task Independently_decoded_policy_graphs_are_prepared_before_actual_typed_ingress_and_market_composition()=>Exercise(true);
 static async Task Exercise(bool independentBinaryArtifacts)
 {
  var path=Environment.GetEnvironmentVariable("IFM_IN04_PAYLOAD")??throw new InvalidOperationException("Pinned fixture required");
  var csv=Environment.GetEnvironmentVariable("IFM_IN04_PREFIX")??throw new InvalidOperationException("Pinned fixture prefix required");
  var payload=JsonSerializer.Deserialize<BacktestingPreparedSessionPayload>(File.ReadAllBytes(path),BacktestingPreparedConfigurationValidation.Json)!;
  var p=new PreparedCaseFeed(payload,32768,csv);var entry=p.Rows.Single(r=>r.Trade.OriginalSourceOrdinal==192674);
  var before=p.WarmupRows.Concat(p.Rows).TakeWhile(r=>r.Trade.OriginalSourceOrdinal<192674).ToArray();
  var clock=new CaseFeedClock();clock.Advance(entry.Trade.AvailableNs);
  var cohorts=new List<LivePrefixCohort>();var keys=new Dictionary<(Guid,long),int>();EsDailyFrozenInputs? last=null;
  var first=Array.FindIndex(before,r=>r.Command.EsDailyInputs is not null);Assert.True(first>=0);Assert.True(before[first].Trade.EventNs<p.Payload.Calendar.SessionOpenNs);
  // Explicit isolated fixture owner starts at the first causal warm input. Later gaps in the archive's
  // "newest completed cohort" adapter retain the already-published hot-cache value without refreshing it.
  var compact=before.Skip(first).Select((r,index)=>{var f=r.Command.EsDailyInputs??last!;last=f;Assert.True(f.Atr.IsUsableAt(p.Source.Contract,r.Command.Timestamp));var key=(f.Observation.EmaObservationId,f.Atr.SourceSequence);if(!keys.TryGetValue(key,out var i)){i=cohorts.Count;keys.Add(key,i);cohorts.Add(new(f,r.Trade.EventNs));}return new LivePrefixTrade(index+1,r.Trade.EventNs,r.Trade.ReceiveNs,r.Command.SourceCursor!.SourceSequence,r.Trade.Price,r.Trade.Quantity,r.Command.CommandId,i,index==0);}).ToImmutableArray();
  var projection=new BacktestingPreparedMarketProjection(new(p.Scope,p.Scope,1,payload.SessionDate,"OfflineFixture",payload,1),p.Rows[0].MarketRow);
  var trigger=new EsDailySnapshotCaptureTrigger(p.Namespace,p.EvaluationScope,Guid.NewGuid(),p.Epoch.ToString("D"),192674,entry.Trade.EventNs,clock.Nanoseconds,InstrumentFacts:p.Templates[0].InstrumentSession);
  var market=projection.Read(trigger,entry.MarketRow);
  var aux=p.Auxiliary with{Targets=p.Auxiliary.Targets.ToImmutableDictionary(x=>x.Key,x=>x.Value with{InstrumentSession=market.Targets[x.Key].InstrumentSession,Market=market.Targets[x.Key].Market})};
  var atr=cohorts.Select(c=>OfflineAtr(c.Inputs,payload.SessionDate)).ToImmutableArray();
  var dummy=new LivePreparationArtifact("OfflineFixture","", "OfflineFixture", "OfflineFixture");
  var manifest=new LiveSessionPreparationManifest(LivePreparedSession.Version,p.Source.Contract,"OFFLINE_FIXTURE",1,checked((uint)p.Source.InstrumentId),payload.SessionDate,p.Epoch,p.Scope,p.Namespace,p.EvaluationScope,clock.Nanoseconds,clock.Nanoseconds+100_000_000_000,dummy,[],dummy,[],[],[],dummy,dummy);
  var templates=p.Templates;
  if(independentBinaryArtifacts){templates=EsDailyBinaryAuditCodec.Decode<ImmutableArray<EsDailyStrategySnapshot>>(EsDailyBinaryAuditCodec.Encode(templates));aux=EsDailyBinaryAuditCodec.Decode<EsDailySnapshotAuxiliaryPublication>(EsDailyBinaryAuditCodec.Encode(aux));Assert.NotSame(templates[0].Configuration.Value!.CoverageLimits.Value,aux.Targets[templates[0].Identity.StrategyCode].Configuration!.Value!.CoverageLimits.Value);templates=LivePreparedSession.PrepareResidentTemplates(manifest,templates,aux);}
  // Explicit test-only construction. This historical fixture is deliberately NOT accepted by the genuine preparation loader.
  var prepared=(LivePreparedSession)Activator.CreateInstance(typeof(LivePreparedSession),BindingFlags.Instance|BindingFlags.NonPublic,null,[manifest,templates,aux,compact,cohorts.ToImmutableArray(),p.ModeledEmaPublications,atr,entry.Command.EsDailyInputs!],null)!;
  var module=typeof(EsDailyRuntimePreparedPolicies).Assembly;using var bytes=File.OpenRead(module.Location);
  var current=Convert.ToHexStringLower(SHA256.HashData(bytes));
  var compatibility=new EsDailyRuntimeImplementationCompatibility(Environment.GetEnvironmentVariable("IFM_IN04_CAPTURED_MODULE")!,"0ced6c7a948141cd449a2f1bf06981586ed2b2a6b74432d9619b4f8b8034530b",Guid.Parse("77fa86fd-f94e-4bf9-a7f9-a191d7c7dfc2"),current,module.ManifestModule.ModuleVersionId,"IN04.ExplicitOfflineFixture.NewLiveRuntime",true);
  var context=new EsDailyRuntimePreparedContext(templates);
  var resident=independentBinaryArtifacts?new EsDailyTypedWorkflowSession(context,new EsDailyRuntimePreparedPolicies(context,compatibility),()=>clock.Nanoseconds,"Offline.BinaryRoundtrip"):p.CreateResident(clock,compatibility);
  using var runtime=new LiveSourceRuntime(prepared,clock,resident);
  using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(10));await runtime.StartAsync(stop.Token);
  try{await ObserveAndAssert(runtime,prepared,entry,market,clock,stop.Token);}finally{await runtime.StopAsync(stop.Token);}
 }
 static FuturesAtrSourceObservation OfflineAtr(EsDailyFrozenInputs f,DateOnly date)
 {
  var a=f.Atr;var received=f.Observation.EmaPublishedAtUtc!.Value;
  return new(Guid.NewGuid(),0,new FuturesAtrSignalReadModel{ContractId=a.ContractId,ValueDate=date,TimePeriod=TimeFrameType.FiveMinutes,PeriodLength=14,AtrValue=a.Value,IsWarm=true,
   Metadata=new(){ContractId=a.ContractId,ValueDate=date,SchemaVersion=1,IsValid=true,CalculationVersion="IN04.OfflineFixture.HistoricalModeledATR.v1",ObservationId=new(f.Observation.EmaObservationId),SourceSequence=a.SourceSequence,StreamEpochId=Guid.NewGuid(),MarketDataAsOfUtc=a.ObservedAtUtc,CalculatedAtUtc=a.CalculatedAtUtc}},
   f.Observation.EmaBarEndUtc,received,received,received,received);
 }
 static async Task ObserveAndAssert(LiveSourceRuntime runtime,LivePreparedSession p,PreparedSourceRow entry,EsDailySnapshotAuxiliaryPublication market,CaseFeedClock clock,CancellationToken token)
 {
  var health=new FeedHealthSnapshot(FeedState.Running,DatabentoFeedStatus.Ok,4096,0,0,0,0,0,0,0,0,null);
  var tail=p.PrefixTail;
  runtime.Observe(new MarketRecord64(new TradeRecord64(new(tail.InstrumentId,tail.PublisherId,MarketRecordKind.Trade,0,tail.EventNs,tail.ReceiveNs,(uint)tail.Sequence),(long)(tail.Price*1_000_000_000m),(uint)tail.Size,(byte)'T',0,0)),health,token);
  runtime.Observe(new MarketRecord64(new QuoteRecord64(new(p.InstrumentId,p.PublisherId,MarketRecordKind.TradeReplayComplete,0,tail.EventNs,tail.ReceiveNs,0),0,0,0,0,0,0)),health,token);
  var m=market.Targets[EsDailyStrategyCode.MorningBull].Market!.Value!;var receipt=m.QuoteReceipt.Value!;
  runtime.Observe(new MarketRecord64(new QuoteRecord64(new(p.InstrumentId,p.PublisherId,MarketRecordKind.Quote,0,Long(receipt.EventNs),Long(receipt.ObservedNs),(uint)Long(receipt.SourceOrdinal)),
   (long)(Decimal(m.Bid)*1_000_000_000m),(long)(Decimal(m.Ask)*1_000_000_000m),checked((uint)Decimal(m.BidSize)),checked((uint)Decimal(m.AskSize)),0,0)),health,token);
  var t=entry.Trade;
  runtime.Observe(new MarketRecord64(new TradeRecord64(new(p.InstrumentId,p.PublisherId,MarketRecordKind.Trade,0,t.EventNs,t.ReceiveNs,(uint)entry.Command.SourceCursor!.SourceSequence),(long)(t.Price*1_000_000_000m),(uint)t.Quantity,(byte)'T',0,0)),health,token);
  await runtime.Recorder.WaitForChangeAsync(0,token);
  var observed=Assert.Single(runtime.Recorder.Snapshot());Assert.Equal(1,observed.Snapshots);Assert.Equal(p.PrefixTrades.Length+1,observed.OriginalOrdinal);Assert.Equal(entry.Trade.EventNs,observed.EventNs);
  Assert.Contains(observed.Decisions,d=>d.Operator=="RegimeDiscovery"&&d.BusinessDecision=="Eligible");
  Assert.Contains(observed.Decisions,d=>d.Operator=="MarketCondition"&&d.BusinessDecision=="Eligible");
  Assert.Contains(observed.Decisions,d=>d.Operator=="TradeSelection"&&d.BusinessDecision=="Selected");
  Assert.Contains(observed.Decisions,d=>d.Operator=="OrderComposition"&&d.BusinessDecision=="Composed");
  Assert.Contains(observed.Decisions,d=>d.Operator=="RiskManagement"&&d.BusinessDecision=="InputUnavailable"&&d.Explanation.Contains("Financial.CapturedRiskSizingAuthority",StringComparison.Ordinal));
  Assert.True(LiveSourceQualification.ExpectedDisabledFinancialBoundary(observed));
  Assert.False(LiveSourceQualification.ExpectedDisabledFinancialBoundary(observed with{Decisions=observed.Decisions.SetItem(4,observed.Decisions[4] with{Explanation="Other financial input missing."})}));
  Assert.Equal(0,runtime.SourceFailures);Assert.Equal(0,runtime.ObserverFailures);Assert.Equal(0,runtime.BootstrapStrategyDispatches);Assert.Equal(1,runtime.Trades);Assert.True(runtime.Boundary.TailMatched);Assert.True(runtime.Boundary.ReplayComplete);Assert.False(observed.AnySnapshotHasContentHash);
 }
 static long Long(EsDailyField<EsDailyNumber> n)=>long.Parse(n.Value!.ExactText!,System.Globalization.CultureInfo.InvariantCulture);
 static decimal Decimal(EsDailyField<EsDailyNumber> n)=>decimal.Parse(n.Value!.ExactText!,System.Globalization.CultureInfo.InvariantCulture);
}

