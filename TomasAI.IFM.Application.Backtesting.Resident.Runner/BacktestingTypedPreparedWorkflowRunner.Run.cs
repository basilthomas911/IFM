using System.Diagnostics;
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
 public Task<BacktestingResidentRunResult> RunAsync(BacktestingResidentRunContext run,CancellationToken token)
 {
  if(run.RunId==Guid.Empty||run.SourceEpoch==Guid.Empty||run.PreparedSessionId!=prepared.PreparedSessionId||run.ConfigurationRevision!=prepared.Revision||run.Results is not IBacktestingRuntimeResultSink results)throw new InvalidOperationException("BACKTEST.RESIDENT.TYPED_RUN_BINDING_REQUIRED");
  var forbiddenAtStart=EsDailyRuntimeHotPathScope.ForbiddenCalls;var started=Stopwatch.GetTimestamp();var owner=new EsDailyRuntimeCaptureOwner();var evaluator=new EsDailyRuntimeWorkflow(policies,PhysicalNs);
  var native=new HistoricalNativeSnapshotAdapter(new(run.RunId,prepared.SessionDate,contract,"SavedTypedRuntime.v1"),new(){CaptureOnly=true,SourceEpoch=run.SourceEpoch,RthOpenUtc=open,FlattenUtc=flatten,SourceResolution="RawTrades.v1"},Limits,32,prepared.Payload.CausalSource?.Seed);
  var reader=new ResidentPreparedSourceView(sourceBindings,native,run.Strategies);var groups=0;var itis=0;var milestones=0;var trades=0;long last=0;double? first=null;var cancelled=false;var failed=false;
  var scope="Resident/"+run.RunId.ToString("N");var epoch=run.SourceEpoch.ToString("D");var materializer=new EsDailyRuntimePayloadMaterializer();
  var selected=new bool[4];foreach(var name in run.Strategies)selected[(int)Enum.Parse<EsDailyStrategyCode>(name)]=true;
  var counts=new Dictionary<string,int>(StringComparer.Ordinal);var reasons=new Dictionary<string,int>(StringComparer.Ordinal);var firstDecisions=new List<object>();
  var cohortIndex=-1;var unavailableIndicators=new EsDailyIndicatorEvidence();var unavailablePresence=new HistoricalIndicatorPresence(false,false,false,false);
  try
  {
   foreach(var decoded in rows)
   {
    token.ThrowIfCancellationRequested();var row=decoded;last=row.Ordinal;if(row.Kind!=BacktestingPreparedReplayKind.Trade)continue;
    using var rowHot=EsDailyRuntimeHotPathScope.Enter();trades++;var ordinal=prepared.Payload.Classification==BacktestingPreparedSourceClassification.IndependentHistoricalDerivation?row.OriginalSequence:trades;
    var causal=prepared.Payload.CausalSource is not null;var sourceCut=causal?row.EventNs:row.AvailableNs;
    while(cohortIndex+1<cohorts.Length&&cohorts[cohortIndex+1].AvailableNs<=sourceCut)cohortIndex++;
    var cohort=cohortIndex<0?null:cohorts[cohortIndex];
    var ready=cohort is not null&&(!causal||cohort.Evidence.BarEndNs==(row.EventNs-1_000_000_000)/EsDailyCompletedCohortPolicy.IntervalNs*EsDailyCompletedCohortPolicy.IntervalNs);
    native.Observe(new(native.LastSessionOrdinal+1,row.EventNs,decoded.Price,row.TradeQuantity!.Value,ready?cohort!.Evidence:unavailableIndicators){OriginalSourceOrdinal=ordinal},new(row.Provenance.AvailabilityModel,"1",availabilityModelHashes[row.Provenance.AvailabilityModel],row.Provenance.SourceSha256,row.AvailableNs),ready?cohort!.Presence:unavailablePresence);
    if(!causal&&row.Ordinal<=prepared.Payload.InitialSeed.PrefixLastOrdinal)continue;
    var update=native.CurrentSourceUpdate;var price=RuntimeNativeMilestones.Extract(update.Facts,update.OriginalPrefixComplete,update.BullSignal is not null||update.BearSignal is not null);
    void Evaluate(FuturesItiSignalV2ReadModel? signal,EsDailyNativeMilestoneObservation? milestone)
    {
     token.ThrowIfCancellationRequested();var capturedRow=row.Materialize();reader.Set(capturedRow,milestone);
     using var hot=EsDailyRuntimeHotPathScope.Enter();
     var trigger=new EsDailySnapshotCaptureTrigger("ResidentPrepared",scope,Guid.NewGuid(),epoch,ordinal,row.EventNs,row.AvailableNs,row.AvailableNs,row.AvailableNs,PublicationKind:milestone?.SourceKind??"Prepared.ExistingAsymmetricIti.v1",PublicationId:milestone?.TechnicalIdentity,PayloadSha256:row.OriginalRowSha256,
      TriggerFacts:EsDailyField<EsDailyTrigger>.Present(new(){Price=EsDailyField<EsDailyNumber>.Present(capturedRow.TradePrice!),Size=N(row.TradeQuantity!.Value,"contracts"),Mode=signal is null?new():Text(signal.IntrinsicTimeMode.ToString()),Trend=signal is null?new():Text(signal.IntrinsicTimeTrend.ToString())}),InstrumentFacts:reader.InstrumentAt(capturedRow),SignalCreatedNs:row.AvailableNs,OriginalCreatedOnNs:row.EventNs,GeneratedNs:row.AvailableNs,ClockDomain:"UTC");
     var group=owner.Capture(trigger,reader.ReadRuntime(trigger),context,sourceAudit:milestone is null?null:new RuntimeNativeMilestoneAudit(milestone));
     if(!group.TryAdmit(owner)||!group.TryDispatch(owner))throw new InvalidOperationException("BACKTEST.RESIDENT.RUNTIME_OWNERSHIP_FAILED");
     var evaluated=evaluator.Evaluate(group,token);results.PublishRuntime(new(groups+1,evaluated){PayloadMaterializer=materializer});groups++;first??=Stopwatch.GetElapsedTime(started).TotalMilliseconds;
     foreach(var d in evaluated.Decisions)
     {
      failed|=d.ExecutionStatus==EsDailyExecutionStatus.Failed;
      if(!selected[(int)d.Snapshot.Strategy])continue;
      var key=d.BusinessDecision?.ToString()??d.ExecutionStatus.ToString();counts[key]=counts.GetValueOrDefault(key)+1;reasons[d.ReasonCode]=reasons.GetValueOrDefault(d.ReasonCode)+1;
      if(groups==1)firstDecisions.Add(new{Strategy=d.Snapshot.Strategy.ToString(),Operator=d.Operator.ToString(),BusinessDecision=d.BusinessDecision?.ToString(),d.ReasonCode,d.Explanation});
     }
    }
    if(update.BullSignal is{} bull){itis++;Evaluate(bull,null);}if(update.BearSignal is{} bear){itis++;Evaluate(bear,null);}if(price is{CoveredByActualIti:false}){milestones++;Evaluate(null,price);}
   }
  }
  catch(OperationCanceledException)when(token.IsCancellationRequested){cancelled=true;}
  if(EsDailyRuntimeHotPathScope.ForbiddenCalls!=forbiddenAtStart)throw new InvalidOperationException("BACKTEST.RESIDENT.RUNTIME_BOUNDARY_ATTEMPT");
  // Summary encoding is after the capture/evaluation loop; full evidence is explicit export only.
  var data=JsonSerializer.SerializeToElement(new{run.RunId,run.SourceEpoch,prepared.PreparedSessionId,prepared.ProfileId,prepared.Revision,prepared.SessionDate,Classification=prepared.Payload.Classification.ToString(),FinancialExecutionEnabled=false,SourceRows=rows.Length,ProcessedSourceRows=last,TradeRows=trades,ItiTriggers=itis,PriceMilestoneTriggers=milestones,Groups=groups,Snapshots=groups*4,Decisions=groups*20,RunToFirstDecisionMilliseconds=first,ReplayMilliseconds=Stopwatch.GetElapsedTime(started).TotalMilliseconds,BusinessDecisionCounts=counts,ReasonCounts=reasons,FirstSelectedStrategyDecisions=firstDecisions,ExecutionDisabled=true,InputUnavailableIsNoTrade=false,RuntimeRepresentation="TypedImmutable.SinglePass.v1",ForbiddenBoundaryCalls=EsDailyRuntimeHotPathScope.ForbiddenCalls-forbiddenAtStart,MaximumRetainedResultBytes=run.MaximumRetainedResultBytes,MaximumExportBytes=run.MaximumResultBytes});
  return Task.FromResult(new BacktestingResidentRunResult(failed?BacktestingResidentOutcome.Error:BacktestingResidentOutcome.Completed,cancelled?"Cancelled; completed typed groups retained without replay.":"Typed single-pass C# evaluation completed; financial execution disabled.",data,cancelled));
 }
}

