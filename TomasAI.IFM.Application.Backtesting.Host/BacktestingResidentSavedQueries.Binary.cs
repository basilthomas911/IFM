using System.Globalization;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Storage.EsDailySnapshot.Binary;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
internal static partial class BacktestingResidentSavedQueries
{
 sealed partial class SavedReader
 {
  static bool IsBinary(BacktestingResidentSavedResult s)=>s.DurableReferences.AuditEncodingVersion=="EsDaily.BinaryAudit.MessagePack.v1";
  static EsDailyBinaryAuditScope BinaryScope(BacktestingResidentSavedResult s)=>new(s.DurableReferences.AuditNamespace,s.DurableReferences.EvaluationScopeId,s.SourceEpoch,s.Run.Generation);
  static EsDailyField<EsDailyNumber>? BinaryNs(long? ns)=>ns is{} value?EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,"ns","EsDaily.BinaryAudit.MessagePack.v1",value.ToString(CultureInfo.InvariantCulture))):null;
  async Task<object> BinaryDisplayAsync(CaseScope c,int after,int limit,CancellationToken t)
  {
   var source=await new EsDailyBinaryAuditReader(c.Connection).PageAsync(BinaryScope(c.Saved),c.Saved.Strategies,after,limit,t);
   var rows=source.Select(r=>new BacktestingResidentSavedDisplayFact(r.RuntimeSnapshotId.ToString("D"),r.SnapshotId,r.GroupId,r.Strategy,r.OriginalTriggerId,r.Contract,r.Trigger,BinaryNs(r.GeneratedNs),BinaryNs(r.SignalCreatedNs),r.MilestoneKinds.ToArray(),r.Decisions.Select(d=>new BacktestingResidentSavedDisplayDecision(d.Operator,d.ExecutionStatus,d.BusinessDecision,d.ReasonCode,d.Explanation,Guid.ParseExact(d.DecisionId,"D"))).ToArray(),r.WorkflowFailure){Routing=r.Routing}).ToArray();
   return BacktestingResidentSavedDisplayProjection.Display(await SourceOutputAsync(c.Saved,t),rows,after,c.Total,c.Risks);
  }
  async Task<object> BinaryWorkflowAsync(CaseScope c,BacktestingResidentOutput output,Guid rowId,string? strategy,CancellationToken t)
  {
   var route=await new EsDailyBinaryAuditReader(c.Connection).RoutingDetailAsync(BinaryScope(c.Saved),rowId,t);
   if(route is not null)return BacktestingResidentSavedDisplayProjection.RoutingWorkflow(output,route);
   var detail=await new EsDailyBinaryAuditReader(c.Connection).DetailAsync(BinaryScope(c.Saved),rowId,t)??throw new BacktestingControlFailure(404,"BACKTEST.RESIDENT.SAVED_WORKFLOW_NOT_FOUND");
   var snapshot=detail.Snapshot;
   if(snapshot.Identity.Namespace!=c.Saved.DurableReferences.AuditNamespace||snapshot.Identity.EvaluationScopeId!=c.Saved.DurableReferences.EvaluationScopeId||detail.RuntimeSnapshotId!=rowId||strategy is not null&&snapshot.Identity.StrategyCode.ToString()!=strategy||!detail.Aggregate.Finalized||!EsDailyProcessedDecisionSequence.Valid(detail.Decisions,workflowFailure:detail.WorkflowFailure)||detail.Decisions.Any(d=>d.Identity!=snapshot.Identity))throw new InvalidDataException("BACKTEST.RESIDENT.SAVED_BINARY_DETAIL_SCOPE_CONFLICT");
   return BacktestingResidentSavedDisplayProjection.Workflow(output,rowId,strategy,snapshot,detail.Decisions,detail.WorkflowFailure);
  }
 }
}
