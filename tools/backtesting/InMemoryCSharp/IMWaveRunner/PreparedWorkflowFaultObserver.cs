#if IM_CANDIDATE_POLICY
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
namespace Ifm.InMemoryCSharp;
/// <summary>Hooks the actual five-stage consumer, retaining real decisions and separately observed faults.</summary>
public sealed class PreparedWorkflowFaultObserver(FaultScriptDispatcher script,PreparedWave prepared):IEsDailySnapshotWorkflowObserver
{
 readonly object gate=new();readonly Dictionary<(string,EsDailyOperator,string),string> pending=[];
 public ValueTask BeforeAsync(EsDailyStrategySnapshot snapshot,EsDailyOperator stage,CancellationToken token)=>Hit(snapshot,stage,"Before",FaultBoundaryTiming.Before);
 public ValueTask AfterAsync(EsDailyStrategySnapshot snapshot,EsDailyOperatorResult actual,CancellationToken token)=>Hit(snapshot,actual.Operator,"After",FaultBoundaryTiming.After);
 ValueTask Hit(EsDailyStrategySnapshot snapshot,EsDailyOperator stage,string label,FaultBoundaryTiming timing)
 {
  if(ReferenceEquals(script,FaultScriptDispatcher.NoFault))return ValueTask.CompletedTask;
  var hash=snapshot.Trigger.Value?.PayloadSha256.Value??throw new InvalidDataException("IM.FAULT.ORIGINAL_RAW_IDENTITY_REQUIRED");
  var ordinal=prepared.SourceByHash[hash].Ordinal;
  try{var effect=script.Hit(new(FaultBoundaryPoint.Operator,timing,ordinal,Enum.Parse<FaultOperator>(stage.ToString()),Enum.Parse<FaultTarget>(snapshot.Identity.StrategyCode.ToString())));if(effect is not null)throw new NotSupportedException("This operator hook supports exception faults; missing-input faults belong before immutable capture.");}
  catch(InjectedHarnessException error){lock(gate)pending[(snapshot.Identity.EvaluationId,stage,label)]=error.FaultName;throw;}
  return ValueTask.CompletedTask;
 }
 public void ObserveActual(EsDailyOperatorResult actual)
 {
  lock(gate)if(actual.ExecutionStatus==EsDailyExecutionStatus.Failed&&actual.ReasonCode=="PIPELINE.TECHNICAL_FAILURE"&&pending.TryGetValue((actual.Identity.EvaluationId,actual.Operator,"Before"),out var name))
   script.Observe(name,FaultObservedOutcome.TechnicalFailure,"ActualWorkflowResult/"+actual.Identity.EvaluationId+"/"+actual.Operator);
 }
 public void ObserveFailures(IEnumerable<EsDailySnapshotObserverFailure> actual)
 {lock(gate)foreach(var failure in actual)if(failure.Boundary=="After"&&pending.TryGetValue((failure.Identity.EvaluationId,failure.Operator,"After"),out var name))script.Observe(name,FaultObservedOutcome.TechnicalFailure,"ActualWorkflowObserverFailure/"+failure.Identity.EvaluationId+"/"+failure.Operator);}
}
#endif
