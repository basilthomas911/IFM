using System.Diagnostics;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing;
using System.Text.Json;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using static TomasAI.IFM.Application.Backtesting.Resident.Runner.BacktestingPreparedWorkflowRunner;
namespace TomasAI.IFM.Application.Backtesting.Resident.Runner;
public sealed partial class BacktestingTypedPreparedWorkflowRunner
{
 public Task<BacktestingResidentRunResult> RunAsync(BacktestingResidentRunContext run,CancellationToken token)=>RunCoreAsync(run,null,token);
 public Task<BacktestingResidentRunResult> RunFinancialAsync(BacktestingResidentRunContext run,IBacktestingResidentFinancialReplay financial,CancellationToken token)
 {ArgumentNullException.ThrowIfNull(financial);return RunCoreAsync(run,financial,token);}
 async Task<BacktestingResidentRunResult> RunCoreAsync(BacktestingResidentRunContext run,IBacktestingResidentFinancialReplay? financial,CancellationToken token)
 {
  if(run.RunId==Guid.Empty||run.SourceEpoch==Guid.Empty||run.PreparedSessionId!=prepared.PreparedSessionId||run.ConfigurationRevision!=prepared.Revision||run.Results is not IBacktestingRuntimeResultSink results)throw new InvalidOperationException("BACKTEST.RESIDENT.TYPED_RUN_BINDING_REQUIRED");
  var forbiddenAtStart=EsDailyRuntimeHotPathScope.ForbiddenCalls;var started=Stopwatch.GetTimestamp();var session=new EsDailyTypedWorkflowSession(context,policies,PhysicalNs);
  var sourceTrades=new SourceTrades(rows,prepared.Payload.EsBarHistory,prepared.Payload.PresentationHistory);results.BindSourceTrades(run.RunId,run.SourceEpoch,sourceTrades);
  var native=new HistoricalNativeSnapshotAdapter(new(run.RunId,prepared.SessionDate,contract,"SavedTypedRuntime.v1"),new(){CaptureOnly=true,SourceEpoch=run.SourceEpoch,RthOpenUtc=open,FlattenUtc=flatten,SourceResolution="RawTrades.v1"},Limits,32,prepared.Payload.CausalSource?.Seed);
  var reader=new ResidentPreparedSourceView(sourceBindings,native,run.Strategies);var auditFailures=0;var snapshots=0;var routingNone=0;var routingErrors=0;var blockedEntries=0;var groups=0;var itis=0;var milestones=0;var trades=0;var processedDecisions=0;var outsideEntryWindow=0;long last=0;double? first=null;var cancelled=false;var failed=false;
  var entryWindow=new TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry.EsDailyEntryWorkflowWindow();
  var scope=financial?.EvaluationScope??"Resident/"+run.RunId.ToString("N");var snapshotNamespace=financial?.SnapshotNamespace??"ResidentPrepared";var epoch=run.SourceEpoch.ToString("D");var materializer=new EsDailyRuntimePayloadMaterializer();
  var selected=new bool[4];var enabledStrategies=EsDailyEnabledStrategies.None;foreach(var name in run.Strategies){var code=Enum.Parse<EsDailyStrategyCode>(name);selected[(int)code]=true;enabledStrategies|=(EsDailyEnabledStrategies)(1<<(int)code);}
  var noStrategyLog=new Queue<EsDailyRoutingObservation>(512);var noStrategyLogDropped=0;
  var counts=new Dictionary<string,int>(StringComparer.Ordinal);var reasons=new Dictionary<string,int>(StringComparer.Ordinal);var firstDecisions=new List<object>();
  var cohortIndex=-1;var unavailableIndicators=new EsDailyIndicatorEvidence();var unavailablePresence=new HistoricalIndicatorPresence(false,false,false,false);
    async ValueTask Evaluate(DecodedRow row,long ordinal,FuturesItiSignalV2ReadModel? signal,EsDailyNativeMilestoneObservation? milestone)
    {
     if(token.IsCancellationRequested){cancelled=true;return;}
     // Historical generation is explicitly modeled availability. Admission uses the replay
     // clock, not this PC's wall clock; all source ticks and independent exits still run.
     if(entryWindow.Rejection(row.AvailableNs,financial?.KnowledgeCutNs??row.AvailableNs) is not null){outsideEntryWindow++;return;}
     var capturedRow=row.Materialize();reader.Set(capturedRow,milestone);
     var knowledgeCut=financial?.KnowledgeCutNs??row.AvailableNs;
     if(financial is not null&&(knowledgeCut<row.AvailableNs||knowledgeCut-row.AvailableNs>99))throw new InvalidDataException("BACKTEST.FINANCIAL.TIM03_KNOWLEDGE_CUT_MISMATCH");
     var trigger=new EsDailySnapshotCaptureTrigger(snapshotNamespace,scope,Guid.NewGuid(),epoch,ordinal,row.EventNs,knowledgeCut,financial is null?row.AvailableNs:row.ReceiveNs,knowledgeCut,PublicationKind:milestone?.SourceKind??"Prepared.ExistingAsymmetricIti.v1",PublicationId:milestone?.TechnicalIdentity,PayloadSha256:row.OriginalRowSha256,
      TriggerFacts:EsDailyField<EsDailyTrigger>.Present(new(){Price=EsDailyField<EsDailyNumber>.Present(capturedRow.TradePrice!),Size=N(row.TradeQuantity!.Value,"contracts"),Mode=signal is null?new():Text(signal.IntrinsicTimeMode.ToString()),Trend=signal is null?new():Text(signal.IntrinsicTimeTrend.ToString())}),InstrumentFacts:reader.InstrumentAt(capturedRow),SignalCreatedNs:row.AvailableNs,OriginalCreatedOnNs:row.EventNs,GeneratedNs:row.AvailableNs,ClockDomain:"UTC");
     EsDailyTypedPreparedSourceCoordinate? rawSource=null;EsDailyTypedOriginCapture? bound=null;
     if(financial is not null)
     {
      rawSource=new(run.SourceEpoch,row.Ordinal,row.OriginalSequence,row.EventNs,row.ReceiveNs,row.AvailableNs,row.Price,row.Provenance.SourceSha256,row.OriginalRowSha256);
      try{bound=financial.BindOrigin(trigger,rawSource);}
      catch(Exception error)when(!token.IsCancellationRequested){bound=new(trigger,null,null,"Native source association binding failed: "+error.GetType().Name);}
      trigger=bound.Trigger;
     }
     EsDailyTypedSnapshotInputs inputs;using(EsDailyRuntimeHotPathScope.Enter())inputs=new(
      bound is{FinancialBlockReason:not null,NativePublication:null}&&financial?.SourceKind!=EsDailyRamSourceKind.PreparedHistorical?reader.ReadUnavailableNativeRuntime(trigger,bound.FinancialBlockReason):reader.ReadRuntime(trigger,bound?.NativePublication,financial is not null),[])
      {PreparedSource=rawSource,NativeOrigin=bound?.Origin,RamOrigin=bound?.RamOrigin,FinancialBlockReason=bound?.FinancialBlockReason,FinancialExecutionDisabled=financial is null,EnabledStrategies=enabledStrategies};
     var capturedMilestone=bound?.NativePublication is{} actualPublication?actualPublication.MilestoneObservation:milestone;
     var sourceAudit=capturedMilestone is null?null:new RuntimeNativeMilestoneAudit(capturedMilestone);
     EsDailyRuntimeGroupResult evaluated;
     if(financial is null)evaluated=session.Evaluate(trigger,inputs,token,sourceAudit:sourceAudit).Runtime;
     else{EsDailyTypedApplicationResult actual;try{actual=await financial.EvaluateAsync(trigger,inputs,token,sourceAudit).ConfigureAwait(false);}catch(OperationCanceledException)when(token.IsCancellationRequested){cancelled=true;return;}evaluated=actual.Evaluation.Runtime;if(actual.RecordingState==EsDailyTypedRecordingState.Failed)auditFailures++;failed|=actual.FinancialInputFailure is not null||actual.FinancialHandoff?.Phase is "Unknown" or "Failed";}
     if(evaluated.Group.Routing is{Kind:EsDailyRouteKind.None} none){routingNone++;if(noStrategyLog.Count==512){noStrategyLog.Dequeue();noStrategyLogDropped++;}noStrategyLog.Enqueue(EsDailyRoutingObservation.Capture(evaluated.Group.GroupId,trigger,none));return;}
     if(evaluated.Group.Routing?.Kind==EsDailyRouteKind.Error){routingErrors++;failed=true;}
     if(evaluated.Group.Routing?.Kind==EsDailyRouteKind.BlockedNoTrade)blockedEntries++;
     snapshots+=evaluated.SnapshotCount;
     results.PublishRuntime(new(groups+1,evaluated){PayloadMaterializer=materializer});groups++;processedDecisions+=evaluated.Decisions.Length;first??=Stopwatch.GetElapsedTime(started).TotalMilliseconds;
     foreach(var d in evaluated.Decisions)
     {
      failed|=d.ExecutionStatus==EsDailyExecutionStatus.Failed;
      if(!selected[(int)d.Snapshot.Strategy])continue;
      var key=d.BusinessDecision?.ToString()??d.ExecutionStatus.ToString();counts[key]=counts.GetValueOrDefault(key)+1;reasons[d.ReasonCode]=reasons.GetValueOrDefault(d.ReasonCode)+1;
      if(groups==1)firstDecisions.Add(new{Strategy=d.Snapshot.Strategy.ToString(),Operator=d.Operator.ToString(),BusinessDecision=d.BusinessDecision?.ToString(),d.ReasonCode,d.Explanation});
     }
    }
  financial?.SetSubmissionProgressObserver(pending=>results.PublishRuntime(new(groups+1,pending){PayloadMaterializer=materializer}));
  try
  {
   foreach(var decoded in rows)
   {
    if(token.IsCancellationRequested){cancelled=true;if(financial is null||!financial.RequiresSourceContinuation)break;}
    var sourceToken=financial?.MaterialLifetime??token;sourceToken.ThrowIfCancellationRequested();
    var row=decoded;last=row.Ordinal;
    if(row.Kind!=BacktestingPreparedReplayKind.Trade)
    {if(financial is not null){var book=row.Materialize();await financial.BeforeSourceAsync(book,sourceToken).ConfigureAwait(false);await financial.AfterSourceAsync(book,sourceToken).ConfigureAwait(false);}sourceTrades.ConsumedOne();continue;}
    BacktestingPreparedReplayRecord? financialRow=financial is null?null:row.Materialize();
    if(financial is not null)await financial.BeforeSourceAsync(financialRow!,sourceToken).ConfigureAwait(false);
    trades++;var ordinal=prepared.Payload.Classification==BacktestingPreparedSourceClassification.IndependentHistoricalDerivation?row.OriginalSequence:trades;
    var causal=prepared.Payload.CausalSource is not null;var sourceCut=causal?row.EventNs:row.AvailableNs;
    while(cohortIndex+1<cohorts.Length&&cohorts[cohortIndex+1].AvailableNs<=sourceCut)cohortIndex++;
    var cohort=cohortIndex<0?null:cohorts[cohortIndex];
    var ready=cohort is not null&&(!causal||cohort.Evidence.BarEndNs==(row.EventNs-1_000_000_000)/EsDailyCompletedCohortPolicy.IntervalNs*EsDailyCompletedCohortPolicy.IntervalNs);
    using(EsDailyRuntimeHotPathScope.Enter())native.Observe(new(native.LastSessionOrdinal+1,row.EventNs,decoded.Price,row.TradeQuantity!.Value,ready?cohort!.Evidence:unavailableIndicators){OriginalSourceOrdinal=ordinal},new(row.Provenance.AvailabilityModel,"1",availabilityModelHashes[row.Provenance.AvailabilityModel],row.Provenance.SourceSha256,row.AvailableNs),ready?cohort!.Presence:unavailablePresence);
    if(financial is not null)await financial.CommitSourceAsync(native.CurrentSourceUpdate,sourceToken).ConfigureAwait(false);
    sourceTrades.ConsumedOne();
    if(!causal&&row.Ordinal<=prepared.Payload.InitialSeed.PrefixLastOrdinal){if(financial is not null)await financial.AfterSourceAsync(financialRow!,sourceToken).ConfigureAwait(false);continue;}
    var update=native.CurrentSourceUpdate;var price=RuntimeNativeMilestones.Extract(update.Facts,update.OriginalPrefixComplete,update.BullSignal is not null||update.BearSignal is not null);
    if(update.BullSignal is{} bull){sourceTrades.Signal(ordinal,row.AvailableNs,bull.SequenceId,"Bull",bull.IntrinsicPrice,bull.IntrinsicTimeMode.ToString(),bull.IntrinsicTimeTrend.ToString());itis++;await Evaluate(row,ordinal,bull,null).ConfigureAwait(false);}if(update.BearSignal is{} bear){sourceTrades.Signal(ordinal,row.AvailableNs,bear.SequenceId,"Bear",bear.IntrinsicPrice,bear.IntrinsicTimeMode.ToString(),bear.IntrinsicTimeTrend.ToString());itis++;await Evaluate(row,ordinal,bear,null).ConfigureAwait(false);}if(price is{CoveredByActualIti:false}){milestones++;await Evaluate(row,ordinal,null,price).ConfigureAwait(false);}
    if(financial is not null)await financial.AfterSourceAsync(financialRow!,sourceToken).ConfigureAwait(false);
   }
  }
  catch(OperationCanceledException)when(token.IsCancellationRequested){cancelled=true;}
  finally{financial?.SetSubmissionProgressObserver(null);}
  if(financial is null&&EsDailyRuntimeHotPathScope.ForbiddenCalls!=forbiddenAtStart)throw new InvalidOperationException("BACKTEST.RESIDENT.RUNTIME_BOUNDARY_ATTEMPT");
  // Summary encoding is after the capture/evaluation loop; full evidence is explicit export only.
  var data=JsonSerializer.SerializeToElement(new{run.RunId,run.SourceEpoch,prepared.PreparedSessionId,prepared.ProfileId,prepared.Revision,prepared.SessionDate,Classification=prepared.Payload.Classification.ToString(),FinancialExecutionEnabled=financial is not null,AuditRecordingFailures=auditFailures,SourceRows=rows.Length,ProcessedSourceRows=last,TradeRows=trades,ItiTriggers=itis,PriceMilestoneTriggers=milestones,Groups=groups,Snapshots=snapshots,RoutingNone=routingNone,OperationalRoutingLogTail=noStrategyLog.ToArray(),OperationalRoutingLogDropped=noStrategyLogDropped,RoutingErrors=routingErrors,BlockedEntryTriggers=blockedEntries,Decisions=processedDecisions,OutsideEntryWindowTriggers=outsideEntryWindow,RunToFirstDecisionMilliseconds=first,ReplayMilliseconds=Stopwatch.GetElapsedTime(started).TotalMilliseconds,BusinessDecisionCounts=counts,ReasonCounts=reasons,FirstSelectedStrategyDecisions=firstDecisions,ExecutionDisabled=financial is null,InputUnavailableIsNoTrade=false,RuntimeRepresentation="TypedImmutable.SinglePass.v1",ForbiddenBoundaryCalls=financial is null?(long?)(EsDailyRuntimeHotPathScope.ForbiddenCalls-forbiddenAtStart):null,MaximumRetainedResultBytes=run.MaximumRetainedResultBytes,MaximumExportBytes=run.MaximumResultBytes});
  return new BacktestingResidentRunResult(failed?BacktestingResidentOutcome.Error:BacktestingResidentOutcome.Completed,cancelled?"Cancelled; completed typed groups retained without replay.":financial is null?"Typed single-pass C# evaluation completed; financial execution disabled.":"Typed single-pass evaluation completed; actual financial scope still owns completion.",data,cancelled);
 }
}

