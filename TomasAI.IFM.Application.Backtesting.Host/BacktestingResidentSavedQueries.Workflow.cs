using System.Collections.Immutable;
using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
internal static partial class BacktestingResidentSavedQueries
{
 sealed partial class SavedReader
 {
  public async Task<object> WorkflowAsync(Guid id,long gen,Guid rowId,string? strategy,CancellationToken t)
  {
   var c=await LoadAsync(id,gen,t);var output=await SourceOutputAsync(c.Saved,t);
   if(c.Saved.FinancialView?.Receipts.Any(r=>r.OperationId==rowId&&r.Effect=="ClosingOrderFilled")==true)return BacktestingResidentSavedDisplayProjection.FinancialWorkflow(output,rowId,c.Risks);
   if(IsBinary(c.Saved))return await BinaryWorkflowAsync(c,output,rowId,strategy,t);
   await using var db=new NpgsqlConnection(c.Connection);await db.OpenAsync(t);await using var tx=await db.BeginTransactionAsync(t);await ReadOnly(db,tx,t);
   await using var q=new NpgsqlCommand("SELECT p.snapshot_data::text,p.snapshot_hash,p.finalized_data::text,coalesce((SELECT jsonb_agg(jsonb_build_object('result',d.result_data,'hash',d.content_hash,'canonical',encode(d.result_canonical,'base64')) ORDER BY d.operator_ordinal) FROM trade.es_daily_strategy_operator_decision d WHERE d.evaluation_id=p.evaluation_id),'[]')::text FROM trade.es_daily_strategy_signal_state p WHERE p.namespace=$1 AND p.scope_id=$2 AND left(split_part(p.snapshot_id,':',2),32)=$3 AND p.strategy_code=ANY($4) LIMIT 2",db,tx);Scope(q,c.Saved);q.Parameters.AddWithValue(rowId.ToString("N"));q.Parameters.AddWithValue(c.Saved.Strategies.ToArray());
   EsDailyStrategySnapshot snapshot;ImmutableArray<EsDailyOperatorResult> decisions;EsDailyStrategyEvaluationFinalized finalized;
   await using(var r=await q.ExecuteReaderAsync(t)){
    if(!await r.ReadAsync(t))throw new BacktestingControlFailure(404,"BACKTEST.RESIDENT.SAVED_WORKFLOW_NOT_FOUND");var raw=r.GetString(0);var dr=r.GetString(3);if(raw.Length>2097152||dr.Length>4194304)throw new BacktestingControlFailure(413,"BACKTEST.RESIDENT.SAVED_DETAIL_SOURCE_LIMIT");
    var limits=new EsDailyCanonicalLimits(128,2097152,100000);snapshot=EsDailySnapshotWire.Deserialize(Encoding.UTF8.GetBytes(raw),limits);using var source=JsonDocument.Parse(dr);if(source.RootElement.GetArrayLength()>5)throw new InvalidDataException("BACKTEST.RESIDENT.SAVED_DETAIL_OPERATOR_LIMIT");var parsed=ImmutableArray.CreateBuilder<EsDailyOperatorResult>();var hashes=new List<string>();foreach(var entry in source.RootElement.EnumerateArray()){var element=entry.GetProperty("result");var canonical=EsDailyCanonical.Encode(EsDailyCanonical.FromJson(element),limits);var hash=entry.GetProperty("hash").GetString()!;if(Convert.ToHexStringLower(SHA256.HashData(canonical))!=hash||!canonical.AsSpan().SequenceEqual(Convert.FromBase64String(entry.GetProperty("canonical").GetString()!)))throw new InvalidDataException("BACKTEST.RESIDENT.SAVED_OPERATOR_CANONICAL_CONFLICT");parsed.Add(element.Deserialize<EsDailyOperatorResult>(Json)??throw new InvalidDataException());hashes.Add(hash);}decisions=parsed.ToImmutable();finalized=JsonSerializer.Deserialize<EsDailyStrategyEvaluationFinalized>(r.GetString(2),Json)??throw new InvalidDataException();
    if(snapshot.SnapshotHash!=r.GetString(1)||snapshot.Identity.Namespace!=c.Saved.DurableReferences.AuditNamespace||snapshot.Identity.EvaluationScopeId!=c.Saved.DurableReferences.EvaluationScopeId||RowId(snapshot.Identity.SnapshotId)!=rowId||strategy is not null&&snapshot.Identity.StrategyCode.ToString()!=strategy||finalized.Identity!=snapshot.Identity||finalized.SnapshotHash!=snapshot.SnapshotHash||decisions.Any(d=>d.Identity!=snapshot.Identity||d.SnapshotHash!=snapshot.SnapshotHash)||!EsDailyProcessedDecisionSequence.Valid(decisions,legacyFiveSlots:finalized.Schema.Major<2,workflowFailure:finalized.WorkflowFailure))throw new InvalidDataException("BACKTEST.RESIDENT.SAVED_DETAIL_SCOPE_CONFLICT");
    if(!finalized.Aggregate.Finalized||!EsDailyProcessedDecisionSequence.SupportsFinalization(finalized.Schema)||finalized.TerminalResults.Length!=decisions.Length)throw new InvalidDataException("BACKTEST.RESIDENT.SAVED_FINAL_REFERENCE_CONFLICT");
    for(var i=0;i<decisions.Length;i++){var d=decisions[i];var f=finalized.TerminalResults[i];if(f.DecisionId!=d.DecisionId||f.Operator!=d.Operator||f.ContentSha256!=hashes[i]||d.PreviousResults.Length!=i||!EsDailyContractStructure.ValidateTerminalResult(d,limits).IsEmpty)throw new InvalidDataException("BACKTEST.RESIDENT.SAVED_FINAL_REFERENCE_CONFLICT");for(var n=0;n<i;n++){var p=d.PreviousResults[n];if(p.DecisionId!=decisions[n].DecisionId||p.Operator!=decisions[n].Operator||p.ContentSha256!=hashes[n])throw new InvalidDataException("BACKTEST.RESIDENT.SAVED_UPSTREAM_REFERENCE_CONFLICT");}}
    if(await r.ReadAsync(t))throw new InvalidDataException("BACKTEST.RESIDENT.SAVED_ROW_ID_CONFLICT");
   }await tx.CommitAsync(t);return BacktestingResidentSavedDisplayProjection.Workflow(output,rowId,strategy,snapshot,decisions,finalized.WorkflowFailure);
  }
 }
}
