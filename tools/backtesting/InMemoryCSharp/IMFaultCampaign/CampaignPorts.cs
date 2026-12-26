using System.Collections.Concurrent;
using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;
namespace Ifm.InMemoryCSharp;
sealed class CampaignSink:IEsDailySnapshotDecisionSink
{
 public readonly ConcurrentQueue<EsDailyStrategySnapshot> Snapshots=[];public readonly ConcurrentQueue<EsDailyOperatorResult> Decisions=[];
 public readonly TaskCompletionSource AllTargetsTerminal=new(TaskCreationOptions.RunContinuationsAsynchronously);int terminal;
 public PreparedWorkflowFaultObserver? Observer;
 public ValueTask RecordSnapshotAsync(EsDailyStrategySnapshot s,CancellationToken ct){Snapshots.Enqueue(s);return ValueTask.CompletedTask;}
 public ValueTask RecordAsync(EsDailyStrategySnapshot s,EsDailyOperatorResult r,CancellationToken ct){Decisions.Enqueue(r);Observer?.ObserveActual(r);if(r.Operator==EsDailyOperator.RiskManagement&&Interlocked.Increment(ref terminal)==4)AllTargetsTerminal.TrySetResult();return ValueTask.CompletedTask;}
}
sealed class CampaignDispatcher(EsDailySnapshotWorkflow workflow):IEsDailySnapshotCommandDispatcher
{public ValueTask DispatchAsync(EvaluateEsDailyStrategySnapshotCommand c,CancellationToken ct)=>workflow.EvaluateAsync(c,ct);}
sealed class CampaignSource(EsDailySnapshotSourceView original,FaultScriptDispatcher script,long rawOrdinal):IEsDailySnapshotSourceViewReader
{
 EsDailySnapshotSourceView current=original;public FaultEffect? Missing;
 public EsDailySnapshotSourceView? Read(EsDailySnapshotCaptureTrigger trigger)
 {
  var effect=script.Hit(new(FaultBoundaryPoint.Capture,FaultBoundaryTiming.Before,rawOrdinal));
  if(effect is{Action:FaultAction.MissingInput,MissingField:MissingInputField.Ema20}){
   Missing=effect;var target=current.Targets[EsDailyStrategyCode.MorningBull];var indicators=target.DcIndicators.Value??throw new InvalidDataException("IM.CAMPAIGN.COHORT_REQUIRED");
   target=target with{DcIndicators=target.DcIndicators with{Value=indicators with{Ema20=new(){Status=EsDailyFieldStatus.NotAvailableAtCapture,Reason="Injected typed missing EMA20 input."}}}};
   current=current with{Targets=current.Targets.SetItem(EsDailyStrategyCode.MorningBull,target)};
  }else if(effect is{Action:FaultAction.DuplicateTrigger})Duplicate=effect;
  else if(effect is not null)throw new NotSupportedException("Unsupported capture fault in this finite campaign.");
  return current;
 }
 public FaultEffect? Duplicate;
}
sealed class CampaignHandoff(FaultScriptDispatcher script,CampaignSink sink,long rawOrdinal,CancellationTokenSource cancellation):IEsDailySnapshotPostDecisionHandoff
{
 public int Calls;public string? Disposition;
 public async ValueTask DispatchAsync(EsDailyStrategySnapshot s,ImmutableArray<EsDailyOperatorResult> actual,CancellationToken ct)
 {
  Interlocked.Increment(ref Calls);await sink.AllTargetsTerminal.Task.WaitAsync(ct).ConfigureAwait(false);
  var effect=script.Hit(new(FaultBoundaryPoint.Handoff,FaultBoundaryTiming.Before,rawOrdinal,Target:FaultTarget.MorningBull));
  if(effect is{Action:FaultAction.KnownPrehandoffRejection}){Disposition="KnownPreHandoffRejected";script.Observe(effect.Value.Name,FaultObservedOutcome.Rejected,"ActualTestHandoff.RejectedBeforeExecutionAdapter");return;}
  if(effect is{Action:FaultAction.Cancel}){Disposition="CancelledBeforeExecutionAdapter";cancellation.Cancel();try{ct.ThrowIfCancellationRequested();}catch(OperationCanceledException){script.Observe(effect.Value.Name,FaultObservedOutcome.Cancelled,"ActualTestHandoff.CancellationBeforeExecutionAdapter");throw;}}
  if(effect is not null)throw new NotSupportedException("Unsupported handoff fault.");
  Disposition="ExecutionDisabled"; // There is intentionally no next financial adapter or service locator.
 }
}
