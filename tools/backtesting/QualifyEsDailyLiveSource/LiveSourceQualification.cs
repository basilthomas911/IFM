using System.Diagnostics;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Framework.MarketData.DataBento;
using TomasAI.IFM.Framework.MarketData.DataBento.Interop;
using TomasAI.IFM.Shared.MarketData.Definitions;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
namespace IFM.Qualification.EsDailyLiveSource;
public sealed record LiveSourceRequest(string PreparationRequestPath,string PreparationRequestSha256,string OutputDirectory,int ObserveMilliseconds=45000,int DeadlineMilliseconds=120000)
{
 public void Validate(){if(!Path.IsPathFullyQualified(PreparationRequestPath)||!File.Exists(PreparationRequestPath)||PreparationRequestSha256.Length!=64||!Path.IsPathFullyQualified(OutputDirectory)||Directory.Exists(OutputDirectory)||File.Exists(OutputDirectory)||ObserveMilliseconds is<1000 or>70000||DeadlineMilliseconds is<1000 or>120000||ObserveMilliseconds+50000>DeadlineMilliseconds)throw new InvalidDataException("LIVE.EXPLICIT_PINNED_PREPARATION_FRESH_OUTPUT_AND_FINITE_BUDGET_REQUIRED");}
}
public static class LiveSourceQualification
{
 public static async Task<int> RunAsync(string requestPath)
 {
  var q=JsonSerializer.Deserialize<LiveSourceRequest>(File.ReadAllBytes(requestPath),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})??throw new InvalidDataException("LIVE.REQUEST_REQUIRED");q.Validate();
  var cold=Stopwatch.StartNew();var clock=TimeProvider.System;var p=LivePreparedSession.Load(q.PreparationRequestPath,clock,q.PreparationRequestSha256);RequirePreparedRth(p,clock,TimeSpan.FromMilliseconds(q.ObserveMilliseconds+30000));
  p.RequireObservationWindow(clock.GetUtcNow(),TimeSpan.FromMilliseconds(q.ObserveMilliseconds+30000));
  if(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DATABENTO_API_KEY")))throw new InvalidDataException("LIVE.EXISTING_LICENSED_CREDENTIAL_UNAVAILABLE");
  using var r=new LiveSourceRuntime(p,clock);cold.Stop();
  var subscription=LiveTradeReplaySubscription.LiveObservation(p.RawSymbol,r.Boundary.ReplayStartNs);
  using var feed=new DatabentoFeedFactory().CreateTickerFeed(subscription.Options);ISynchronousBatchReader<MarketDataBatch64>? reader=null;Task? pump=null;
  using var cancel=new CancellationTokenSource();using var deadline=new CancellationTokenSource(q.DeadlineMilliseconds);var watch=Stopwatch.StartNew();string? failure=null;var stopped=false;var joined=false;var forbidden=EsDailyRuntimeHotPathScope.ForbiddenCalls;
  try{
   await r.StartAsync(deadline.Token);RequirePreparedRth(p,clock,TimeSpan.FromMilliseconds(q.ObserveMilliseconds+30000));p.RequireObservationWindow(clock.GetUtcNow(),TimeSpan.FromMilliseconds(q.ObserveMilliseconds+30000));
   feed.Subscribe([subscription.Subscription],TimeSpan.FromSeconds(10));
   feed.Start(TimeSpan.FromSeconds(20),_=>{var rs=feed.GetInstruments();if(rs.Count!=1||rs[0].Instrument.InstrumentId!=p.InstrumentId||rs[0].Instrument.PublisherId!=0&&rs[0].Instrument.PublisherId!=p.PublisherId)throw new InvalidDataException("LIVE.CURRENT_INSTRUMENT_CONFLICT");reader=feed.GetReader(rs[0].Instrument);});
   pump=Task.Run(()=>{try{while(!cancel.IsCancellationRequested){MarketDataBatch64 b;try{b=reader!.Read(TimeSpan.FromMilliseconds(250));}catch(TimeoutException){continue;}catch(EndOfStreamException){return;}using(b)foreach(ref readonly var raw in b.Records){if(cancel.IsCancellationRequested)return;r.Observe(raw,feed.GetHealth(),cancel.Token);}}}catch(OperationCanceledException)when(cancel.IsCancellationRequested){}});
   var timeout=Task.Delay(q.ObserveMilliseconds,deadline.Token);await Task.WhenAny(pump,timeout);if(pump.IsCompleted)await pump;else await timeout;
  }catch(Exception e){failure=e.GetType().Name+": "+e.Message;}
  finally{cancel.Cancel();try{feed.Stop(TimeSpan.FromSeconds(15));if(pump is not null)await pump.WaitAsync(TimeSpan.FromSeconds(5));stopped=true;}catch(Exception e){failure??="NormalFeedStop:"+e.GetType().Name;}using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(5));try{await r.StopAsync(stop.Token);joined=true;}catch(Exception e){failure??="NormalHostStop:"+e.GetType().Name;}watch.Stop();}
  return await Save(q,p,r,feed.GetHealth(),failure,joined,stopped,cold.Elapsed,watch.Elapsed,forbidden);
 }
 static async Task<int> Save(LiveSourceRequest q,LivePreparedSession p,LiveSourceRuntime r,FeedHealthSnapshot health,string? failure,bool joined,bool stopped,TimeSpan cold,TimeSpan elapsed,long forbidden)
 {
  var outcomes=r.Recorder.Snapshot();var errors=outcomes.Sum(x=>x.Decisions.Count(QualificationOutcomeSemantics.IsError));var selected=outcomes.Count(x=>x.Snapshots==1);
  var structural=failure is null&&joined&&stopped&&elapsed.TotalMilliseconds<=q.DeadlineMilliseconds&&r.Boundary.ReplayComplete&&r.Boundary.Attestation is{BoundaryIdentityModel:LiveSourceBoundary.IdentityModel}&&r.BootstrapStrategyDispatches==0&&r.Trades>0&&r.Quotes>0&&r.SourceFailures==0&&r.MilestoneFailures==0&&r.ObserverFailures==0&&health.State==FeedState.Stopped&&health.TerminalStatus==DatabentoFeedStatus.Ok&&outcomes.All(x=>x.RouteKind!="Error"&&x.Snapshots<=1&&!x.AnySnapshotHasContentHash)&&EsDailyRuntimeHotPathScope.ForbiddenCalls==forbidden;
  var passed=structural&&selected>0&&errors==0;
  var sourcePassed=structural&&selected>0&&outcomes.All(o=>o.Decisions.All(d=>!QualificationOutcomeSemantics.IsError(d))||ExpectedDisabledFinancialBoundary(o));Directory.CreateDirectory(q.OutputDirectory);
  await File.WriteAllBytesAsync(Path.Combine(q.OutputDirectory,"live-source-qualification.json"),JsonSerializer.SerializeToUtf8Bytes(new{Schema="IFM.IN04.IsolatedGenuineLiveSourceQualification.v1",Passed=passed,SourceBindingPassed=sourcePassed,InWindowLiveSourceBindingQualified=sourcePassed,PreparationRequestSha256=q.PreparationRequestSha256,PreparationManifest=p.Manifest,BootstrapProvenance=p.Bootstrap,Status=passed?"Qualified":structural&&selected==0?"InconclusiveNoSelectedSnapshot":"Failed",Failure=failure,SourceClassification="IsolatedLiveNative.NormalDetector.DirectPublication",DurableActorReceiptClaimed=false,FullWorkflowQualified=passed,InWindowLiveWorkflowQualified=passed,FinancialExecutionEnabled=false,DevelopmentStarted=false,BrokerConstructed=false,DatabaseConnected=false,NatsConnected=false,ListeningPorts=Array.Empty<int>(),TradeSourceReplayRequested=true,StrategyReplayRequested=false,r.BootstrapStrategyDispatches,ColdMilliseconds=cold.TotalMilliseconds,SourceMilliseconds=elapsed.TotalMilliseconds,q.DeadlineMilliseconds,p.Contract,p.SessionDate,p.Epoch,p.Scope,BoundaryIdentityModel=LiveSourceBoundary.IdentityModel,BoundaryAttestation=r.Boundary.Attestation,r.Boundary.TailMatched,r.Boundary.ReplayComplete,r.Quotes,r.Trades,r.BootstrapTrades,r.ItiEvents,SelectedSnapshots=selected,SemanticErrors=errors,r.Dispositions,r.CoveredByActualIti,r.ForwardedMilestones,r.SourceFailures,r.MilestoneFailures,r.ObserverFailures,HostNormallyJoined=joined,FeedNormallyStopped=stopped,FeedHealth=health},new JsonSerializerOptions{WriteIndented=true}));
  await File.WriteAllBytesAsync(Path.Combine(q.OutputDirectory,"outcomes.json"),JsonSerializer.SerializeToUtf8Bytes(outcomes,new JsonSerializerOptions{WriteIndented=true}));return passed?0:structural&&selected==0?3:2;
 }
 public static void RequireRth(DateOnly date,TimeProvider clock){if(!LiveSourceWindow.IsRth(clock.GetUtcNow(),date))throw new InvalidDataException("LIVE.ACTUAL_RTH_WINDOW_REQUIRED");}
 public static bool ExpectedDisabledFinancialBoundary(ObservedOutcome o)
 {
  if(o.Decisions.Length!=5)return false;var r=o.Decisions[4];
  return o.Decisions[0] is{Operator:"RegimeDiscovery",BusinessDecision:"Eligible"}&&o.Decisions[1] is{Operator:"MarketCondition",BusinessDecision:"Eligible"}&&
   o.Decisions[2] is{Operator:"TradeSelection",BusinessDecision:"Selected"}&&o.Decisions[3] is{Operator:"OrderComposition",BusinessDecision:"Composed"}&&
   r is{Operator:"RiskManagement",Status:"Evaluated",BusinessDecision:"InputUnavailable",ReasonCode:"RM.INPUT_UNAVAILABLE"}&&r.Explanation=="Strategy Error: Risk Management cannot verify Financial.CapturedRiskSizingAuthority: the required captured input is missing, invalid or inconsistent with this order. No risk approval was issued by this evaluation."&&
   o.Decisions.Take(4).All(d=>!QualificationOutcomeSemantics.IsError(d));
 }
 static void RequirePreparedRth(LivePreparedSession p,TimeProvider clock,TimeSpan duration)
 {
  if(!p.Calendar.IsTradingDate(p.SessionDate))throw new InvalidDataException("LIVE.CLOSED_SESSION");
  foreach(var template in p.Templates){var i=template.InstrumentSession.Value!;
   if(!long.TryParse(i.RthStartNs.Value?.ExactText,out var open)||!long.TryParse(i.FlattenNs.Value?.ExactText,out var flatten)||!LiveSourceWindow.IsPreparedRth(clock.GetUtcNow(),p.SessionDate,open,flatten,i.IsTradingSession.Value?.Value==true,duration))throw new InvalidDataException("LIVE.PREPARED_RTH_WINDOW_REQUIRED");}
 }
}


