using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Morning;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Framework.MarketData.DataBento;
namespace IFM.Qualification.EsDailyLiveSource;

/// <summary>Isolated real source owner, not a durable actor/projector receipt.</summary>
public sealed class LiveSourceRuntime : IDisposable
{
 readonly LivePreparedSession prepared;readonly TimeProvider clock;readonly IHost host;
 readonly EsDailyFactOnlyNativeIntake facts;readonly IEsDailyOrderedSourceConsumer consumer;
 readonly LiveMilestoneCoalescer coalescer;readonly IEsDailyLiveCompletionIngress completions;
 readonly EsMorningDetectorStream detector;readonly EsDailySnapshotMarketMemory market;readonly EsDailyTypedLiveOutcomeMemory outcomes;
 long detectorOrdinal,originalOrdinal,lastEventNs,publication;
 FuturesMarketQuoteSnapshot? quote;FuturesMarketTradeSnapshot? tradeSnapshot;
 public LiveSourceBoundary Boundary{get;}
 public OutcomeRecorder Recorder{get;}=new();
 public long Quotes{get;private set;}public long Trades{get;private set;}public long BootstrapTrades{get;private set;}public long ItiEvents{get;private set;}
 public long BootstrapStrategyDispatches{get;private set;}
 public long SourceFailures=>facts.SourceFailures;public long ObserverFailures=>outcomes.ObserverFailures;public long MilestoneFailures=>facts.PriceObservationDeliveryFailures;
 public int CoveredByActualIti=>coalescer.CoveredByActualIti;public int ForwardedMilestones=>coalescer.ForwardedMilestones;
 public Dictionary<string,int> Dispositions{get;}=new(StringComparer.Ordinal);
 public LiveSourceRuntime(LivePreparedSession prepared,TimeProvider clock):this(prepared,clock,prepared.CreateResident(clock)){}
 internal LiveSourceRuntime(LivePreparedSession prepared,TimeProvider clock,EsDailyTypedWorkflowSession offlineQualifiedSession)
 {
  this.prepared=prepared;this.clock=clock;Boundary=new(prepared.PrefixTrades,prepared.PrefixTail);
  var b=Host.CreateApplicationBuilder(new HostApplicationBuilderSettings{EnvironmentName="IN04LiveQualification",DisableDefaults=true});b.Logging.ClearProviders();
  b.Configuration.AddInMemoryCollection(new Dictionary<string,string?>{
   ["AppSettings:EsDailySnapshot:Namespace"]=prepared.Namespace,["AppSettings:EsDailySnapshot:EvaluationScopeId"]=prepared.EvaluationScope,
   ["AppSettings:EsDailySnapshot:FinancialExecutionEnabled"]="false",["AppSettings:IntrinsicTimeStrategyWorkflow:ExecuteDevelopmentOpenings"]="false"});
  b.Services.AddSingleton<TimeProvider>(clock);b.Services.AddSingleton<IMarketSessionCalendar>(prepared.Calendar);
  b.Services.AddEsDailyNonfinancialLiveSource(b.Configuration,"IN04LiveQualification");
  b.Services.AddSingleton(sp=>new LiveMilestoneCoalescer(new EsDailyLivePriceObservationIngress(sp.GetRequiredService<IEsDailyRealtimeSnapshotIngress>(),clock,prepared.Namespace,prepared.EvaluationScope)));
  b.Services.Replace(ServiceDescriptor.Singleton<IEsDailyNativePriceObservationIngress>(sp=>sp.GetRequiredService<LiveMilestoneCoalescer>()));
  EsDailyNonfinancialLiveCompositionGuard.RequireSourceOnly(b.Services);host=b.Build();
  host.Services.GetRequiredService<EsDailyNonfinancialLiveRuntimeProvider>().Install(prepared.Contract,prepared.SessionDate,offlineQualifiedSession);
  host.Services.GetRequiredService<EsDailyLiveAuxiliaryMemory>().Publish(prepared.Auxiliary);
  var ema=host.Services.GetRequiredService<EsDailyEmaProvenanceMemory>();foreach(var p in prepared.EmaPublications)ema.Observe(p);
  market=host.Services.GetRequiredService<EsDailySnapshotMarketMemory>();foreach(var p in prepared.AtrPublications)market.Observe(p);
  facts=host.Services.GetRequiredService<EsDailyFactOnlyNativeIntake>();consumer=host.Services.GetRequiredService<IEsDailyOrderedSourceConsumer>();
  coalescer=host.Services.GetRequiredService<LiveMilestoneCoalescer>();completions=host.Services.GetRequiredService<IEsDailyLiveCompletionIngress>();
  outcomes=host.Services.GetRequiredService<EsDailyTypedLiveOutcomeMemory>();outcomes.Reported+=Recorder.Observe;
  detector=new(EsMorningDetectorKind.AtrFloor10,prepared.Contract,prepared.SessionDate);
  foreach(var c in prepared.WarmupCommands){facts.ConsumeAsync([c],default).GetAwaiter().GetResult();var d=detector.Advance(++detectorOrdinal,c.CommandId,c.MorningObservation!.EventTimestampNanoseconds,c.FuturesPrice,c.DailyAtr);if(d.UnavailableReason is not null)throw new InvalidDataException(d.UnavailableReason);}
  if(facts.SourceFailures!=0)throw new InvalidDataException("LIVE.COLD_NATIVE_PREFIX_INVALID:"+facts.LastSourceFailure);
  originalOrdinal=Boundary.LastPrefixOrdinal;lastEventNs=Boundary.ReplayStartNs;
 }
 public Task StartAsync(CancellationToken token)=>host.StartAsync(token);
 public Task StopAsync(CancellationToken token)=>host.StopAsync(token);
 public void Observe(in MarketRecord64 raw,FeedHealthSnapshot health,CancellationToken token)
 {
  token.ThrowIfCancellationRequested();
  if(raw.Header.RecordKind==MarketRecordKind.TradeReplayComplete){if(health.State!=FeedState.Running||health.TerminalStatus!=DatabentoFeedStatus.Ok)throw new InvalidDataException("LIVE.REPLAY_COMPLETION_UNHEALTHY");BootstrapStrategyDispatches=Recorder.Count;Boundary.CompleteReplay();return;}
  if(raw.Header.RecordKind is not(MarketRecordKind.Quote or MarketRecordKind.Trade))return;
  if(raw.Header.PublisherId!=prepared.PublisherId||raw.Header.InstrumentId!=prepared.InstrumentId)throw new InvalidDataException("LIVE.WIRE_INSTRUMENT_CONFLICT");
  var now=clock.GetUtcNow();prepared.RequireObservationWindow(now,TimeSpan.FromTicks(1));
  if(raw.Header.RecordKind==MarketRecordKind.Quote){
   if(!Boundary.ReplayComplete)return;var q=raw.Quote;if(q.BidPrice<=0||q.AskPrice<=0||q.BidPrice>q.AskPrice)throw new InvalidDataException("LIVE.QUOTE_INVALID");
   quote=new(q.BidPrice/1_000_000_000m,q.BidSize,q.AskPrice/1_000_000_000m,q.AskSize,q.BidCount,q.AskCount,q.Header.Sequence,At(q.Header.EventTimestampNanoseconds),At(q.Header.ReceiveTimestampNanoseconds));Quotes++;PublishMarket(now,health);return;
  }
  var t=raw.Trade;if(!Boundary.AcceptTrade(t))return;
  if(t.Header.EventTimestampNanoseconds<lastEventNs||t.Price<=0||t.Size==0||t.Price%250_000_000!=0||!LiveWireTradeRules.IsUsableNewTrade(t))throw new InvalidDataException("LIVE.TRADE_ORDER_OR_TICK_INVALID");
  lastEventNs=t.Header.EventTimestampNanoseconds;var eventAt=At(lastEventNs).UtcDateTime;
  if(!prepared.LatestAtr.IsUsableAt(prepared.Contract,eventAt))throw new InvalidDataException("LIVE.GENUINE_COMPLETED_COHORT_UNAVAILABLE");
  var id=Guid.NewGuid();var o=prepared.LatestFrozenInputs.Observation with{SourceId=id,EventTimestampNanoseconds=lastEventNs,Size=t.Size,TradeUsable=true,ContractVerified=true};
  var c=new GenerateFuturesItiSignalCommand(prepared.Contract,prepared.SessionDate,TimeFrameType.Daily,eventAt,(double)(t.Price/1_000_000_000m),0){CommandId=id,DailyAtr=prepared.LatestAtr,RequireDailyAtr=true,InputsFrozen=true,
   SourceCursor=new("GLBX.MDP3",prepared.PublisherId,prepared.InstrumentId,prepared.Epoch,++originalOrdinal,t.Header.Sequence,eventAt,At(t.Header.ReceiveTimestampNanoseconds).UtcDateTime),MorningObservation=o,EsDailyInputs=new(o,prepared.LatestAtr,prepared.LatestFrozenInputs.AtrValueDate),StrategyDelivery=FuturesItiDeliveryOrigin.LiveIntake,VerifiedEpochStart=false};
  var d=detector.Advance(++detectorOrdinal,id,lastEventNs,c.FuturesPrice,c.DailyAtr);if(d.UnavailableReason is not null)throw new InvalidDataException(d.UnavailableReason);
  var executable=Boundary.ReplayComplete&&LiveSourceWindow.IsFresh(lastEventNs,now)&&LiveSourceWindow.IsRth(now,prepared.SessionDate);
  using(EsDailyRuntimeHotPathScope.Enter()){
   if(!executable){facts.ConsumeAsync([c],token).GetAwaiter().GetResult();BootstrapTrades++;return;}
   tradeSnapshot=new((decimal)c.FuturesPrice,t.Size,t.Header.Sequence,At(lastEventNs),At(t.Header.ReceiveTimestampNanoseconds),StreamEpochId:prepared.Epoch,TradeOrdinal:originalOrdinal);
   PublishMarket(now,health);consumer.ConsumeAsync([c],token).GetAwaiter().GetResult();Trades++;
   if(d.Published&&!d.Bootstrap&&d.Native is not null){ItiEvents++;var completion=new FuturesItiSignalGeneratedCompleteEvent{Id=Guid.NewGuid(),CommandId=id,EntityId=c.EntityId,SourceCursor=c.SourceCursor,FuturesItiSignal=d.Native,CreatedOn=eventAt,ReceivedOn=At(t.Header.ReceiveTimestampNanoseconds).UtcDateTime,GeneratedOnUtc=clock.GetUtcNow().UtcDateTime,StrategyDelivery=FuturesItiDeliveryOrigin.LiveIntake,EventSource="IN04.IsolatedLive.NormalDetector.DirectPublication.v1"};
    coalescer.CompleteRow(true,true,token);var r=completions.ReceiveAsync(completion,token).GetAwaiter().GetResult();Dispositions[r.Disposition]=Dispositions.GetValueOrDefault(r.Disposition)+1;
   }else coalescer.CompleteRow(false,true,token);
  }
 }
 void PublishMarket(DateTimeOffset now,FeedHealthSnapshot h){var valid=h.State==FeedState.Running&&h.TerminalStatus==DatabentoFeedStatus.Ok;
  market.Observe(new TomasAI.IFM.Application.MarketData.Contracts.FuturesMarketSourceObservation(prepared.Contract,prepared.SessionDate,prepared.Epoch.ToString("D"),++publication,now,now,new FuturesMarketPriceSnapshot(prepared.Contract,prepared.InstrumentId,prepared.PublisherId,AssetTypeId.Futures,prepared.SessionDate,quote,tradeSnapshot),new(true,valid,prepared.Epoch.ToString("D"),prepared.SessionDate,now,publication),"IN04.ActualLiveSdk.AcceptedSource.v1"));}
 static DateTimeOffset At(long ns)=>DateTimeOffset.UnixEpoch.AddTicks(ns/100);
 public void Dispose(){outcomes.Reported-=Recorder.Observe;host.Dispose();}
}

