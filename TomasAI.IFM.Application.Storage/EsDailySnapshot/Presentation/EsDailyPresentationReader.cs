using System.Collections.Immutable;
using System.Data.Common;
using System.Text.Json;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Presentation;
namespace TomasAI.IFM.Application.Storage.EsDailySnapshot.Presentation;

/// <summary>One owned readonly transaction. Grid reads projected scalars only; canonical bodies are lazy detail/source operations.</summary>
public sealed partial class EsDailyPresentationReader(IPostgresEventTransaction transactions,EsDailyPresentationScope scope,string schema="trade"):IEsDailyPresentationReader
{
 readonly string prefix=EsDailySnapshotSchema.Name(schema);
 const string Cursor="original signal nanoseconds descending nulls last; evaluation_id ordinal descending tie-break; missing source time is never substituted";
 public async Task<EsDailyPresentationEnvelope> ReadAsync(GetEsDailyPresentationQuery query,CancellationToken token=default)
 {
  scope.Validate(query);
  if(query.Kind==EsDailyPresentationKind.Capabilities)return EsDailyPresentationEncoding.Envelope(new EsDailyPresentationCapabilities(EsDailyPresentationContract.Version,"Capabilities",scope.Namespace,scope.EvaluationScopeId,"ES","Daily",EsDailyPresentationContract.MaximumPage,EsDailyPresentationContract.MaximumGridBytes,EsDailyPresentationContract.MaximumDetailBytes),"Capabilities",8192);
  using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(scope.TimeoutMilliseconds);
  return await transactions.ExecuteReadOnlySnapshotAsync((tx,ct)=>ReadProjectionAsync(tx,query,ct),deadline.Token).ConfigureAwait(false);
 }
 /// <summary>Existing source owners can provide their already-owned readonly transaction; this method issues SELECT only.</summary>
 public Task<EsDailyPresentationEnvelope> ReadProjectionAsync(IEnlistedPostgresTransaction tx,GetEsDailyPresentationQuery query,CancellationToken token)
 {
  scope.Validate(query);token.ThrowIfCancellationRequested();
  return query.Kind==EsDailyPresentationKind.Session?Grid(tx,query,token):query.Kind is EsDailyPresentationKind.Evaluation or EsDailyPresentationKind.Snapshot?Detail(tx,query,token):throw new ArgumentException("Projection query kind required.");
 }
 sealed record GridRow(string Evaluation,string Snapshot,string Hash,string Group,string Strategy,string Trigger,string Horizon,string? Contract,string? Date,string? Mode,string? Trend,string? Price,
  string? Signal,string? Status,string? Unit,string? Type,string? Clock,string Recording,bool Finalized,string? Financial,string? Handoff,int Receipts,
  int? Ordinal,string? Operator,string? DecisionId,string? ResultHash,string? Execution,string? Business,string? Reason,string? Explanation){public string? WorkflowFailureJson{get;init;}}
 async Task<EsDailyPresentationEnvelope> Grid(IEnlistedPostgresTransaction tx,GetEsDailyPresentationQuery query,CancellationToken token)
 {
  string? anchor=null;
  if(!string.IsNullOrEmpty(query.AfterEvaluationId))
  {
   var anchors=await tx.QueryAsync($"SELECT signal_created_sort_ns::text FROM {prefix}.es_daily_strategy_signal_state WHERE namespace=$1 AND scope_id=$2 AND contract=$3 AND value_date=$4 AND evaluation_id=$5 LIMIT 2",
    [query.Namespace,query.EvaluationScopeId,query.Contract,query.ValueDate,query.AfterEvaluationId],r=>Text(r,0),token,new(TimeSpan.FromMilliseconds(scope.TimeoutMilliseconds))).ConfigureAwait(false);
   if(anchors.Count!=1)throw new InvalidOperationException("Snapshot cursor was not observed in the requested source scope.");anchor=anchors[0];
  }
  var rows=await tx.QueryAsync(EsDailyPresentationGridSql.Select(prefix),[query.Namespace,query.EvaluationScopeId,query.Contract,query.ValueDate,query.AfterEvaluationId,
   EsDailyPresentationScope.Ns(query.FromEventNs),EsDailyPresentationScope.Ns(query.ThroughEventNs),query.Limit+1,anchor],r=>new GridRow(
    Required(r,0),Required(r,1),Required(r,2),Required(r,3),Required(r,4),Required(r,5),Required(r,6),Text(r,7),Text(r,8),Text(r,9),Text(r,10),Text(r,11),Text(r,12),Text(r,13),Text(r,14),Text(r,15),Text(r,16),Required(r,17),r.GetBoolean(18),Text(r,19),Text(r,20),r.GetInt32(21),r.IsDBNull(22)?null:r.GetInt32(22),Text(r,23),Text(r,24),Text(r,25),Text(r,26),Text(r,27),Text(r,28),Text(r,29,65536)){WorkflowFailureJson=Text(r,30,8192)},token,new(TimeSpan.FromMilliseconds(scope.TimeoutMilliseconds))).ConfigureAwait(false);
  if(rows.Count>105)throw new InvalidDataException("Snapshot summary projection exceeded row bound.");
  var groups=rows.GroupBy(r=>r.Evaluation,StringComparer.Ordinal).ToArray();if(groups.Length>query.Limit+1)throw new InvalidDataException("Snapshot summary exceeded parent bound.");
  var values=groups.Take(query.Limit).Select(group=>Summary(group.ToArray())).ToImmutableArray();
  return EsDailyPresentationEncoding.Envelope(new EsDailyPresentationPage(EsDailyPresentationContract.Version,"SummaryPage",Cursor,groups.Length>query.Limit,values.Length==0?null:values[^1].EvaluationId,values,values.Length==0?"NoRecordedEvaluations":"ObservedProjectedRows"),"SummaryPage",EsDailyPresentationContract.MaximumGridBytes);
 }
 static EsDailyPresentationEvaluation Summary(GridRow[] rows)
 {
  var parent=rows[0];if(!EsDailyPresentationScope.Evaluation(parent.Evaluation)||parent.Hash.Length!=64||!Enum.TryParse<EsDailyStrategyCode>(parent.Strategy,out _))throw new InvalidDataException("Invalid snapshot summary identity.");
  var observed=rows.Where(r=>r.Ordinal is not null).ToDictionary(r=>r.Ordinal!.Value);if(observed.Keys.Any(k=>k is <1 or >5))throw new InvalidDataException("Invalid projected operator ordinal.");
  var stages=Enumerable.Range(1,5).Select(i=>observed.TryGetValue(i,out var row)?new EsDailyPresentationStage(i,((EsDailyOperator)i).ToString(),"Observed",row.DecisionId,row.ResultHash,row.Execution,row.Business,row.Reason,row.Explanation,"NotFetched",[],[]):new EsDailyPresentationStage(i,((EsDailyOperator)i).ToString(),parent.Finalized&&i>observed.Count?"NotRun":"NotObserved",null,null,null,null,null,null,"NotObserved",[],[])).ToImmutableArray();
  if(parent.Finalized&&(observed.Count==0||!Enumerable.Range(1,observed.Count).All(observed.ContainsKey)))throw new InvalidDataException("Finalized snapshot projection is missing processed prefix rows.");
  foreach(var stage in stages.Where(s=>s.ProjectionState=="Observed"))if(stage.Operator!=observed[stage.Ordinal].Operator||stage.DecisionId is null||stage.ContentSha256 is not{Length:64}||stage.Explanation is null)throw new InvalidDataException("Malformed operator summary projection.");
  var failure=parent.WorkflowFailureJson is null?null:JsonSerializer.Deserialize<EsDailyWorkflowFailure>(parent.WorkflowFailureJson,EsDailyPresentationContract.Json());
  if(failure is not null&&(!parent.Finalized||failure.Operator!=(EsDailyOperator)observed.Count||failure.Boundary is not("Before" or "After")||string.IsNullOrWhiteSpace(failure.Category)||failure.Category.Length>128||string.IsNullOrWhiteSpace(failure.Explanation)||failure.Explanation.Length>512))throw new InvalidDataException("Malformed workflow failure summary projection.");
  var risk=stages[4];return new(parent.Evaluation,parent.Snapshot,parent.Hash,parent.Group,parent.Strategy,parent.Trigger,parent.Horizon,parent.Contract,parent.Date,parent.Mode,parent.Trend,parent.Price,
   EsDailyPresentationEncoding.Time(parent.Status,parent.Signal,parent.Type,parent.Unit,parent.Clock),stages,
   new(parent.Recording,parent.Finalized?"Finalized":"Partial",observed.Count==5,parent.Finalized,"NotObserved","ProjectedColumns"){ProcessedDecisionPrefixComplete=parent.Finalized,ProcessedOperatorCount=observed.Count,WorkflowFailure=failure,WorkflowTerminalOutcome=failure is null?null:"StrategyError"},
   new(parent.Receipts==0?"NotObserved":"RecordedReceipts",parent.Financial,parent.Handoff,parent.Receipts,"NotFetched",[]),
   risk.ExecutionStatus=="Evaluated"&&risk.BusinessDecision=="RiskApproved");
 }
 static string Required(DbDataReader r,int i)=>Text(r,i)??throw new InvalidDataException("Required snapshot projection value is absent.");
 static string? Text(DbDataReader r,int i,int maximum=1024){if(r.IsDBNull(i))return null;var value=r.GetString(i);if(value.Length>maximum)throw new InvalidDataException("Projection scalar bound exceeded.");return value;}
}
