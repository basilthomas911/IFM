using System.Collections.Immutable;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
namespace TomasAI.IFM.Application.Backtesting.Control;

/// <summary>Saved data only, using an API-owned dedicated data source.</summary>
public sealed partial class BacktestingPreparedStore : IBacktestingPreparedStore
{
 readonly NpgsqlDataSource source;
 internal const long SelectionLock=0x49464D4253503032L;
 internal const int MaximumDocumentBytes=1024*1024;
 public BacktestingPreparedStore(NpgsqlDataSource source)
 {BacktestingPreparedStoreSchema.RequireDedicatedDatabase(source);this.source=source;}
 async Task<BacktestingPreparedStoreSelection?> LoadSelectedCoreAsync(CancellationToken token=default)
 {await using var c=await source.OpenConnectionAsync(token);return await ReadSelectedAsync(c,null,token);}
 async Task<IReadOnlyList<BacktestingPreparedSavedConfiguration>> ListCoreAsync(CancellationToken token=default)
 {
  await using var c=await source.OpenConnectionAsync(token);
  await using var q=new NpgsqlCommand("SELECT document::text FROM backtesting_setup.backtesting_configuration ORDER BY profile_name,profile_id,saved_revision",c);
  await using var r=await q.ExecuteReaderAsync(token);var rows=new List<BacktestingPreparedSavedConfiguration>();
  while(await r.ReadAsync(token))rows.Add(DecodeConfiguration(r.GetString(0)));return rows;
 }
 static async Task LockAsync(NpgsqlConnection c,NpgsqlTransaction t,CancellationToken token)
 {await using var q=new NpgsqlCommand("SELECT pg_advisory_xact_lock(@key)",c,t);q.Parameters.AddWithValue("key",SelectionLock);await q.ExecuteNonQueryAsync(token);}
 static async Task<BacktestingPreparedStoreSelection?> ReadSelectedAsync(NpgsqlConnection c,NpgsqlTransaction? t,CancellationToken token)
 {
  await using var q=new NpgsqlCommand("SELECT selection_version,document::text FROM backtesting_setup.backtesting_configuration WHERE is_selected",c,t);
  await using var r=await q.ExecuteReaderAsync(token);if(!await r.ReadAsync(token))return null;
  var result=new BacktestingPreparedStoreSelection(r.GetInt64(0),DecodeConfiguration(r.GetString(1)));
  if(await r.ReadAsync(token))throw Failure(503,"BACKTEST.SETUP.MULTIPLE_SELECTIONS");return result;
 }
 static async Task<BacktestingPreparedSavedConfiguration?> ReadConfigurationAsync(NpgsqlConnection c,NpgsqlTransaction? t,Guid id,long revision,CancellationToken token)
 {
  await using var q=new NpgsqlCommand("SELECT document::text FROM backtesting_setup.backtesting_configuration WHERE profile_id=@id AND saved_revision=@rev",c,t);
  q.Parameters.AddWithValue("id",id);q.Parameters.AddWithValue("rev",revision);
  return await q.ExecuteScalarAsync(token) is string json?DecodeConfiguration(json):null;
 }
 static BacktestingPreparedSavedConfiguration DecodeConfiguration(string json)
 {
  if(System.Text.Encoding.UTF8.GetByteCount(json)>MaximumDocumentBytes)throw Failure(503,"BACKTEST.SETUP.CONFIGURATION_LIMIT");
  BacktestingPreparedSavedConfiguration result;
  try{result=JsonSerializer.Deserialize<BacktestingPreparedSavedConfiguration>(json)??throw Failure(503,"BACKTEST.SETUP.CONFIGURATION_UNREADABLE");}
  catch(JsonException){throw Failure(503,"BACKTEST.SETUP.CONFIGURATION_UNREADABLE");}
  if(result.Definition is null||result.Sessions.IsDefaultOrEmpty||result.SelectedStrategies.IsDefaultOrEmpty)throw Failure(503,"BACKTEST.SETUP.CONFIGURATION_UNREADABLE");
  if(result.Definition.PayloadContractVersion is not(1 or 2))throw Failure(503,"BACKTEST.SETUP.PAYLOAD_CONTRACT_UNSUPPORTED");return result;
 }
 static BacktestingControlFailure Failure(int status,string code)=>new(status,code);
}

