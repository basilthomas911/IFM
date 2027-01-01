using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Backtesting.Control;
/// <summary>Small source-owned projection facts, not a reconstructed strategy snapshot.</summary>
public sealed record BacktestingResidentSavedDisplayDecision(string Operator,string ExecutionStatus,string? BusinessDecision,string ReasonCode,string Explanation,Guid DecisionId);
public sealed record BacktestingResidentSavedDisplayFact(string RowId,string SnapshotId,string GroupId,string Strategy,Guid OriginalTriggerId,string Contract,EsDailyTrigger? Trigger,EsDailyField<EsDailyNumber>? GeneratedNs,EsDailyField<EsDailyNumber>? SignalCreatedNs,string[] MilestoneKinds,BacktestingResidentSavedDisplayDecision[] Decisions,EsDailyWorkflowFailure? WorkflowFailure)
{
 public EsDailyRoutingObservation? Routing{get;init;}
 public string EventLabel {get{if(Routing?.IsVisibleException==true)return Routing.Result.Kind==EsDailyRouteKind.Error?"Routing":"Financial Admission";if(Trigger?.PublicationKind.Value!="ES.Daily.NativePriceMilestone.v1")return Trigger?.Mode.Value??"Strategy Event";var expected=Strategy switch{"MorningBull"=>"Bull.First25Crossing","MorningBear"=>"Bear.FirstHalfCrossing","AfternoonBullFade"=>"Bull.FirstExtension","AfternoonBearExtension"=>"Bear.FirstExtension",_=>""};return MilestoneKinds.Contains(expected)?Strategy+"-Entry":"Price Milestone";}}
}
public static class BacktestingResidentSavedDisplayProjection
{
 public static object Display(BacktestingResidentOutput output,IReadOnlyList<BacktestingResidentSavedDisplayFact> facts,long afterRow,int total,IReadOnlyDictionary<Guid,string> risks)=>BacktestingResidentDisplayProjection.SavedDisplay(output,facts,afterRow,total,risks);
 public static object Workflow(BacktestingResidentOutput output,Guid rowId,string? strategy,EsDailyStrategySnapshot snapshot,ImmutableArray<EsDailyOperatorResult> decisions,EsDailyWorkflowFailure? failure)=>BacktestingResidentDisplayProjection.SavedWorkflow(output,rowId,strategy,snapshot,decisions,failure);
 public static object RoutingWorkflow(BacktestingResidentOutput output,EsDailyRoutingObservation routing)=>BacktestingResidentDisplayProjection.RoutingWorkflow(output,routing);
 public static object FinancialWorkflow(BacktestingResidentOutput output,Guid rowId,IReadOnlyDictionary<Guid,string> risks)=>BacktestingResidentDisplayProjection.SavedFinancialWorkflow(output,rowId,risks);
 public static object Charts(BacktestingResidentOutput output,string? date,string? after,int limit)=>BacktestingResidentDisplayProjection.Charts(output,date,after,limit);
}
internal static partial class BacktestingResidentDisplayProjection
{
 internal static object SavedDisplay(BacktestingResidentOutput output,IReadOnlyList<BacktestingResidentSavedDisplayFact> facts,long afterRow,int total,IReadOnlyDictionary<Guid,string> risks)
 {
  Scope(output);var rows=facts.Select((f,i)=>f.Routing?.IsVisibleException==true?RoutingRow(afterRow+i+1,f.Routing):Row(afterRow+i+1,f.RowId,f.GroupId,f.Strategy,Utc(f.GeneratedNs)??Utc(f.SignalCreatedNs),f.Decisions.Select(d=>new DisplayOperatorRow(d.Operator,d.ExecutionStatus,d.BusinessDecision,d.ReasonCode,d.Explanation)).ToArray(),f.OriginalTriggerId,output,f.Decisions.FirstOrDefault(d=>d.Operator=="RiskManagement"&&d.BusinessDecision=="RiskApproved")?.DecisionId??Guid.Empty,null,f.WorkflowFailure) with{PublicationKind=f.Trigger?.PublicationKind.Value,Mode=f.Trigger?.Mode.Value,Trend=f.Trigger?.Trend.Value}).ToArray();
  var more=afterRow+rows.Length<total;var lookup=facts.ToDictionary(f=>f.RowId,StringComparer.Ordinal);
  return Bound(new{Schema="Backtesting.ResidentDisplay.v1",output.Run.RunId,output.Run.Generation,output.Run.Revision,output.SourceEpoch,output.ExecutionOutcome,output.SaveState,output.SaveError,output.SavedArtifact,output.ExportState,output.ExportError,output.ExportArtifact,output.SessionDate,Summary=output.Result?.Data,output.Measurements,FinancialEvents=FinancialEvents(output,risks),FinancialView=CurrentFinancial(output),output.FinancialViewError,output.FinancialStatus,output.AuditStatus,Rows=rows,Snapshot=SharedSnapshot(output,rows,total,more,lookup,risks,facts.FirstOrDefault()?.Contract),StatusRows=DisplayStatuses(output,rows).Select(s=>new{s.Id,Time=s.CreatedAtUtc,s.Phase,s.Message}).ToArray(),TotalRows=total,NextAfterRow=more?(long?)(afterRow+rows.Length):null,DisplayTruncated=false,HasMore=more,Complete=Complete(output),RunComplete=output.Run.IsTerminal,IsPartial=Partial(output),ProjectionState=ProjectionState(output,total)},"BACKTEST.RESIDENT.DISPLAY_METADATA_LIMIT");
 }
 internal static object SavedWorkflow(BacktestingResidentOutput output,Guid rowId,string? strategy,EsDailyStrategySnapshot snapshot,ImmutableArray<EsDailyOperatorResult> decisions,EsDailyWorkflowFailure? failure)
 {
  if(strategy is not null&&strategy!=snapshot.Identity.StrategyCode.ToString())throw new BacktestingControlFailure(404,"BACKTEST.RESIDENT.SAVED_WORKFLOW_NOT_FOUND");
  var row=Row(1,rowId.ToString("D"),snapshot.Identity.GroupId,snapshot.Identity.StrategyCode.ToString(),Utc(snapshot.ObservationCut.Value?.GeneratedNs)??Utc(snapshot.ObservationCut.Value?.SignalCreatedNs),decisions.Select(d=>new DisplayOperatorRow(d.Operator.ToString(),d.ExecutionStatus.ToString(),d.BusinessDecision?.ToString(),d.ReasonCode,d.Explanation)).ToArray(),snapshot.Identity.OriginalTriggerId,output,RiskDecision(decisions,snapshot.Identity.SnapshotId),null,failure);
  return Bound(new{WorkflowId=rowId,output.Run.RunId,output.Run.Generation,output.Run.Revision,output.SourceEpoch,OriginalTriggerId=snapshot.Identity.OriginalTriggerId,Strategy=row.Strategy,Operators=row.Operators,row.TerminalState,row.TerminalExplanation,row.FinancialEffects,FinancialView=CurrentFinancial(output),Roots=DetailsRoots(snapshot,row),ProjectionState=ProjectionState(output,1),IsPartial=Partial(output),Rows=new[]{row},Snapshots=new[]{snapshot},Decisions=decisions},"BACKTEST.RESIDENT.WORKFLOW_LIMIT_SELECT_STRATEGY");
 }
 internal static object SavedFinancialWorkflow(BacktestingResidentOutput output,Guid rowId,IReadOnlyDictionary<Guid,string> risks)
 {
  var e=FinancialEvents(output,risks).SingleOrDefault(e=>e.RowId==rowId.ToString("D"))??throw new BacktestingControlFailure(404,"BACKTEST.RESIDENT.SAVED_WORKFLOW_NOT_FOUND");
  return Bound(new{WorkflowId=rowId,output.Run.RunId,output.Run.Generation,output.Run.Revision,output.SourceEpoch,Strategy=e.Strategy,EventKind=e.EventKind,Roots=FinancialEventRoots(e),Operators=Array.Empty<object>(),ActualFinancialEvent=e},"BACKTEST.RESIDENT.WORKFLOW_LIMIT_SELECT_STRATEGY");
 }
}
