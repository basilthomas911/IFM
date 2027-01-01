using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
internal static partial class BacktestingResidentSavedQueries
{
 sealed partial class SavedReader(BacktestingHostOptions options,IBacktestingResidentSavedResultStore store,BacktestingPreparedResidentLoader resident,IBacktestingPreparedStore? prepared)
 {
  readonly BacktestingControlHttpAccess access=new(File.ReadAllText(options.ControlTokenPath).Trim());
  static readonly JsonSerializerOptions Json=EsDailySnapshotJson.CreateOptions();
  readonly SemaphoreSlim gate=new(1,1);CaseScope? selected;
  sealed record CaseScope(BacktestingResidentSavedResult Saved,string Connection,int Total,IReadOnlyDictionary<Guid,string> Risks);
  public bool Allows(HttpContext h)=>access.Allows(h);
  public Task<IReadOnlyList<BacktestingResidentSavedResult>> ListAsync(int limit,CancellationToken t)=>limit is<1 or>100?throw new BacktestingControlFailure(400,"BACKTEST.RESIDENT.SAVED_LIMIT_INVALID"):store.ListAsync(limit,t);
  static BacktestingResidentOutput Output(BacktestingResidentSavedResult s)=>s.ToOutput(null!);
  async Task<CaseScope> LoadAsync(Guid id,long generation,CancellationToken t)
  {
   await gate.WaitAsync(t);try{
    if(selected is{} prior&&prior.Saved.Run.RunId==id&&prior.Saved.Run.Generation==generation)return prior;
    var s=await store.LoadAsync(id,generation,t)??throw new BacktestingControlFailure(404,"BACKTEST.RESIDENT.SAVED_RUN_NOT_FOUND");
    if(s.Run.RunId!=id||s.Run.Generation!=generation)throw new InvalidDataException("BACKTEST.RESIDENT.SAVED_RECORD_KEY_CONFLICT");
    var c=ResolveConnection(s);await using var db=new NpgsqlConnection(c);await db.OpenAsync(t);await using var tx=await db.BeginTransactionAsync(t);await ReadOnly(db,tx,t);
    var refs=s.DurableReferences;
    if(IsBinary(s)){var binary=new TomasAI.IFM.Application.Storage.EsDailySnapshot.Binary.EsDailyBinaryAuditReader(c);var scope=BinaryScope(s);var counts=await binary.CountsAsync(scope,t);if(counts.Snapshots!=refs.ExpectedSnapshots||counts.Finalized!=refs.ExpectedFinalized||counts.Decisions!=refs.ExpectedDecisions||counts.RoutingRecords!=refs.ExpectedRoutingRecords||counts.SourceEvents!=checked(2*refs.ExpectedSnapshots+refs.ExpectedDecisions+refs.ExpectedRoutingRecords))throw new InvalidDataException("BACKTEST.RESIDENT.SAVED_AUDIT_COUNTS_MISMATCH");var binaryRisks=await binary.RiskStrategiesAsync(scope,t);var binaryTotal=await binary.CountStrategiesAsync(scope,s.Strategies,t);await tx.CommitAsync(t);return selected=new(s,c,checked((int)binaryTotal),binaryRisks);}
    if(refs.AuditEncodingVersion!="LegacyJson.v1")throw new InvalidDataException("BACKTEST.RESIDENT.SAVED_AUDIT_ENCODING_UNSUPPORTED");
    await using var q=new NpgsqlCommand("SELECT count(*),count(*) FILTER(WHERE finalized_data IS NOT NULL),count(*) FILTER(WHERE signal_display_data IS NULL),count(*) FILTER(WHERE source_epoch IS DISTINCT FROM $3),(SELECT count(*) FROM trade.es_daily_strategy_operator_decision d JOIN trade.es_daily_strategy_signal_state p USING(evaluation_id) WHERE p.namespace=$1 AND p.scope_id=$2) FROM trade.es_daily_strategy_signal_state WHERE namespace=$1 AND scope_id=$2",db,tx);Scope(q,s);q.Parameters.AddWithValue(s.SourceEpoch.ToString("D"));
    await using(var r=await q.ExecuteReaderAsync(t)){await r.ReadAsync(t);if(r.GetInt64(0)!=refs.ExpectedSnapshots||r.GetInt64(1)!=refs.ExpectedFinalized||r.GetInt64(4)!=refs.ExpectedDecisions||r.GetInt64(3)!=0)throw new InvalidDataException("BACKTEST.RESIDENT.SAVED_AUDIT_COUNTS_MISMATCH");if(r.GetInt64(2)!=0)throw new BacktestingControlFailure(503,"BACKTEST.RESIDENT.SAVED_PROJECTION_UPGRADE_REQUIRED");}
    await using var risk=new NpgsqlCommand("SELECT d.decision_id,p.strategy_code FROM trade.es_daily_strategy_operator_decision d JOIN trade.es_daily_strategy_signal_state p USING(evaluation_id) WHERE p.namespace=$1 AND p.scope_id=$2 AND d.operator_name='RiskManagement' AND d.execution_status='Evaluated' AND d.business_decision='RiskApproved'",db,tx);Scope(risk,s);var risks=new Dictionary<Guid,string>();await using(var r=await risk.ExecuteReaderAsync(t))while(await r.ReadAsync(t)){if(!Guid.TryParse(r.GetString(0),out var decision))throw new InvalidDataException("BACKTEST.RESIDENT.SAVED_DECISION_ID_INVALID");risks.Add(decision,r.GetString(1));}
    await using var count=new NpgsqlCommand("SELECT count(*) FROM trade.es_daily_strategy_signal_state WHERE namespace=$1 AND scope_id=$2 AND strategy_code=ANY($3)",db,tx);Scope(count,s);count.Parameters.AddWithValue(s.Strategies.ToArray());var total=checked((int)(long)(await count.ExecuteScalarAsync(t))!);await tx.CommitAsync(t);
    return selected=new(s,c,total,risks);
   }finally{gate.Release();}
  }
  static void Scope(NpgsqlCommand q,BacktestingResidentSavedResult s){q.CommandTimeout=15;q.Parameters.AddWithValue(s.DurableReferences.AuditNamespace);q.Parameters.AddWithValue(s.DurableReferences.EvaluationScopeId);}
  static async Task ReadOnly(NpgsqlConnection db,NpgsqlTransaction tx,CancellationToken t){await using var q=new NpgsqlCommand("SET TRANSACTION READ ONLY",db,tx);await q.ExecuteNonQueryAsync(t);}
  static Guid RowId(string snapshot){var h=snapshot[(snapshot.IndexOf(':')+1)..];if(h.Length!=64||!h.All(char.IsAsciiHexDigitLower))throw new InvalidDataException("BACKTEST.RESIDENT.SAVED_SNAPSHOT_ID_INVALID");return Guid.ParseExact(h[..32],"N");}
 }
}
