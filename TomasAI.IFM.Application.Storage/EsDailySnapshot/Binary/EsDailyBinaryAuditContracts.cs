using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
namespace TomasAI.IFM.Application.Storage.EsDailySnapshot.Binary;
public sealed record EsDailyBinaryAuditEvaluation(EsDailyStrategySnapshot? Snapshot,ImmutableArray<EsDailyOperatorResult> Decisions,EsDailyAggregateDimensions Aggregate,EsDailyWorkflowFailure? WorkflowFailure=null,EsDailyWaveHandoffOutcome? FinancialHandoff=null)
{public Guid RuntimeSnapshotId{get;init;} public Guid RuntimeGroupId{get;init;} public TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing.EsDailyRoutingObservation? Routing{get;init;}}
public sealed record EsDailyBinaryAuditAppendReceipt(bool Committed,int Snapshots,int Decisions,int Finalized,int SourceEvents,long EncodedBytes,double EncodeMilliseconds,double DatabaseMilliseconds){public int RoutingRecords{get;init;}};
public sealed record EsDailyBinaryAuditScope(string Namespace,string EvaluationScopeId,Guid SourceEpoch,long Generation=1);
public sealed record EsDailyBinaryAuditCounts(long Snapshots,long Decisions,long Finalized,long SourceEvents){public long RoutingRecords{get;init;}};
public sealed record EsDailyBinaryAuditDecision(string DecisionId,int OperatorOrdinal,string Operator,string ExecutionStatus,string? BusinessDecision,string ReasonCode,string Explanation);
public sealed record EsDailyBinaryAuditDisplayRow(string EvaluationId,string SnapshotId,string GroupId,Guid RuntimeSnapshotId,string Strategy,Guid OriginalTriggerId,string Contract,long? GeneratedNs,long? SignalCreatedNs,EsDailyTrigger? Trigger,ImmutableArray<string> MilestoneKinds,ImmutableArray<EsDailyBinaryAuditDecision> Decisions,EsDailyWorkflowFailure? WorkflowFailure){public TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing.EsDailyRoutingObservation? Routing{get;init;}};
public sealed record EsDailyBinaryAuditDetail(EsDailyStrategySnapshot Snapshot,ImmutableArray<EsDailyOperatorResult> Decisions,EsDailyAggregateDimensions Aggregate,EsDailyWorkflowFailure? WorkflowFailure,EsDailyWaveHandoffOutcome? FinancialHandoff){public Guid RuntimeSnapshotId{get;init;}}
public interface IEsDailyBinaryAuditWriter
{
 Task<EsDailyBinaryAuditAppendReceipt> AppendAsync(IReadOnlyList<EsDailyBinaryAuditEvaluation> evaluations,EsDailyBinaryAuditScope scope,CancellationToken token=default);
}
