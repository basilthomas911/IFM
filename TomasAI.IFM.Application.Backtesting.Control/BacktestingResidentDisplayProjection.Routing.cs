using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing;
namespace TomasAI.IFM.Application.Backtesting.Control;
internal static partial class BacktestingResidentDisplayProjection
{
 static DisplayRow RoutingRow(long sequence,EsDailyRoutingObservation routing)
 {
  if(!routing.IsVisibleException)throw new InvalidDataException("BACKTEST.RESIDENT.ROUTING_ROW_NOT_VISIBLE");
  return new(sequence,routing.GroupId.ToString("D"),routing.GroupId.ToString("D"),routing.Result.Strategy?.ToString()??"Routing",RuntimeUtc(routing.GeneratedNs),[],routing.OriginalTriggerId,routing.Result.Kind==EsDailyRouteKind.Error?"StrategyError":"NoTrade",routing.Result.Description,NoFinancialEffects,null){PublicationKind="StrategyRouting",Mode=routing.Result.Kind==EsDailyRouteKind.Error?"Routing":"Financial Admission"};
 }
 internal static object RoutingWorkflow(BacktestingResidentOutput output,EsDailyRoutingObservation routing)
 {
  var row=RoutingRow(1,routing);var id=routing.GroupId.ToString("D");
  DetailNode[] roots=[new(id+"/workflow","Workflow",[new("Boundary",routing.Result.Kind==EsDailyRouteKind.Error?"Strategy Router":"Financial Admission"),new("Contract",routing.Contract),new("Trigger Id",routing.OriginalTriggerId==Guid.Empty?"Not captured":routing.OriginalTriggerId.ToString("D")),new("Generated UTC",row.TimeUtc??"Not captured"),new("Reason Code",routing.Result.Code),new("Explanation",routing.Result.Description),new("Financial Revision",routing.Result.FinancialRevision?.ToString()??"Not available"),new("Operators Evaluated","None")],[])];
  return Bound(new{WorkflowId=routing.GroupId,output.Run.RunId,output.Run.Generation,output.Run.Revision,output.SourceEpoch,OriginalTriggerId=routing.OriginalTriggerId,Strategy=row.Strategy,Operators=row.Operators,row.TerminalState,row.TerminalExplanation,row.FinancialEffects,Roots=roots,Rows=new[]{row},Snapshots=Array.Empty<object>(),Decisions=Array.Empty<object>(),Routing=routing,ProjectionState=ProjectionState(output,1),IsPartial=Partial(output)},"BACKTEST.RESIDENT.WORKFLOW_LIMIT_SELECT_STRATEGY");
 }
 static IEnumerable<DisplayRow> RuntimeRows(BacktestingResidentOutput output)
 {
  long cursor=0;
  foreach(var entry in output.RuntimeView!.Batches){var batch=entry.Result;var group=batch.Group;
   if(group.Routing is{IsSelected:false} route){if(route.Kind is EsDailyRouteKind.Error or EsDailyRouteKind.BlockedNoTrade)yield return RoutingRow(++cursor,EsDailyRoutingObservation.Capture(group.GroupId,group.Trigger,route));continue;}
   foreach(var handle in group.Snapshots){if(group.Routing is null&&!output.Strategies.Contains(handle.Strategy.ToString()))continue;
    var stages=batch.Decisions.Where(d=>ReferenceEquals(d.Snapshot,handle)).Select(d=>new DisplayOperatorRow(d.Operator.ToString(),d.ExecutionStatus.ToString(),d.BusinessDecision?.ToString(),d.ReasonCode,d.Explanation)).ToArray();
    var risk=batch.Decisions.FirstOrDefault(d=>ReferenceEquals(d.Snapshot,handle)&&d.Operator==TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailyOperator.RiskManagement);
    yield return Row(++cursor,handle.Identity.SnapshotId.ToString("D"),group.GroupId.ToString("D"),handle.Strategy.ToString(),RuntimeUtc(group.Trigger.GeneratedNs??group.Trigger.SignalCreatedNs),stages,group.Trigger.OriginalTriggerId,output,risk?.BusinessDecision==TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailyBusinessDecision.RiskApproved?risk.DecisionId:Guid.Empty,batch.FinancialHandoff);
   }
  }
 }
}
