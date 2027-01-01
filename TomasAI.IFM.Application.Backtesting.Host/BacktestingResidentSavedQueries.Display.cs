using System.Text.Json;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
internal static partial class BacktestingResidentSavedQueries
{
 sealed partial class SavedReader
 {
  public async Task<object> DisplayAsync(Guid id,long gen,int after,int limit,CancellationToken t)
  {
   if(after<0||limit is<1 or>128)throw new BacktestingControlFailure(400,"BACKTEST.RESIDENT.DISPLAY_CURSOR_INVALID");var c=await LoadAsync(id,gen,t);if(after>c.Total)throw new BacktestingControlFailure(409,"BACKTEST.RESIDENT.DISPLAY_CURSOR_AHEAD");
   if(IsBinary(c.Saved))return await BinaryDisplayAsync(c,after,limit,t);
   await using var db=new NpgsqlConnection(c.Connection);await db.OpenAsync(t);await using var tx=await db.BeginTransactionAsync(t);await ReadOnly(db,tx,t);
   await using var q=new NpgsqlCommand("SELECT p.snapshot_id,p.group_id,p.strategy_code,p.trigger_id,p.contract,p.signal_display_data::text,(p.finalized_data->'workflowFailure')::text,coalesce((SELECT jsonb_agg(jsonb_build_object('operator',d.operator_name,'executionStatus',d.execution_status,'businessDecision',d.business_decision,'reasonCode',d.reason_code,'explanation',d.explanation,'decisionId',d.decision_id) ORDER BY d.operator_ordinal) FROM trade.es_daily_strategy_operator_decision d WHERE d.evaluation_id=p.evaluation_id),'[]')::text FROM trade.es_daily_strategy_signal_state p WHERE p.namespace=$1 AND p.scope_id=$2 AND p.strategy_code=ANY($3) ORDER BY p.source_ordinal,p.trigger_id,p.strategy_code OFFSET $4 LIMIT $5",db,tx);Scope(q,c.Saved);q.Parameters.AddWithValue(c.Saved.Strategies.ToArray());q.Parameters.AddWithValue(after);q.Parameters.AddWithValue(limit);var rows=new List<BacktestingResidentSavedDisplayFact>();
   await using(var r=await q.ExecuteReaderAsync(t))while(await r.ReadAsync(t)){
    var metadata=r.GetString(5);if(metadata.Length>65536)throw new InvalidDataException("BACKTEST.RESIDENT.SAVED_DISPLAY_METADATA_LIMIT");using var d=JsonDocument.Parse(metadata);var j=d.RootElement;if(j.GetProperty("version").GetInt32()!=1)throw new InvalidDataException();var snapshot=r.GetString(0);
    rows.Add(new(RowId(snapshot).ToString("D"),snapshot,r.IsDBNull(1)?"":r.GetString(1),r.GetString(2),r.GetGuid(3),r.IsDBNull(4)?"":r.GetString(4),j.GetProperty("trigger").Deserialize<EsDailyField<EsDailyTrigger>>(Json)?.Value,j.GetProperty("generatedNs").Deserialize<EsDailyField<EsDailyNumber>>(Json),j.GetProperty("signalCreatedNs").Deserialize<EsDailyField<EsDailyNumber>>(Json),j.GetProperty("milestoneKinds").Deserialize<string[]>(Json)??[],JsonSerializer.Deserialize<BacktestingResidentSavedDisplayDecision[]>(r.GetString(7),Json)??[],r.IsDBNull(6)?null:JsonSerializer.Deserialize<EsDailyWorkflowFailure>(r.GetString(6),Json)));
   }await tx.CommitAsync(t);return BacktestingResidentSavedDisplayProjection.Display(await SourceOutputAsync(c.Saved,t),rows,after,c.Total,c.Risks);
  }
 }
}
