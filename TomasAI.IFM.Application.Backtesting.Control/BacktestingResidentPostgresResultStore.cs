using Npgsql;
using NpgsqlTypes;
using System.Security.Cryptography;
namespace TomasAI.IFM.Application.Backtesting.Control;
/// <summary>Dedicated control DB run index; immutable compact MessagePack metadata, no result re-export.</summary>
public sealed class BacktestingResidentPostgresResultStore:IBacktestingResidentResultStore,IBacktestingResidentSavedResultStore
{
 readonly NpgsqlDataSource source;
 public string? ResourceProfilePath{get;init;}
 public string? ResourceProfileSha256{get;init;}
 public BacktestingResidentPostgresResultStore(NpgsqlDataSource source){BacktestingPreparedStoreSchema.RequireDedicatedDatabase(source);this.source=source;}
 public Task InitializeAsync(CancellationToken token=default)=>BacktestingResidentResultStoreSchema.InstallAsync(source,token);
 public Task<BacktestingResidentSavedArtifact> SaveAsync(BacktestingResidentSaveSnapshot snapshot,CancellationToken token)
 {var result=BacktestingResidentSavedResultCapture.Capture(snapshot);if(ResourceProfilePath is not null)result=result with{DurableReferences=result.DurableReferences with{ResourceProfilePath=ResourceProfilePath,ResourceProfileSha256=ResourceProfileSha256}};return RegisterAsync(result,token);}
 public async Task<BacktestingResidentSavedArtifact> RegisterAsync(BacktestingResidentSavedResult result,CancellationToken token=default)
 {
  var bytes=BacktestingResidentSavedResultCodec.Encode(result);var hash=Convert.ToHexStringLower(SHA256.HashData(bytes));
  await using var c=await source.OpenConnectionAsync(token);await using var tx=await c.BeginTransactionAsync(token);
  await using(var q=new NpgsqlCommand("INSERT INTO backtesting_results.resident_result(run_id,generation,source_epoch,prepared_session_id,configuration_revision,prepared_profile_id,session_date,execution_outcome,metadata_version,metadata_sha256,metadata) VALUES(@run,@gen,@epoch,@prepared,@rev,@profile,@date,@outcome,@version,@hash,@bytes) ON CONFLICT(run_id,generation) DO NOTHING",c,tx)){
   q.Parameters.AddWithValue("run",result.Run.RunId);q.Parameters.AddWithValue("gen",result.Run.Generation);q.Parameters.AddWithValue("epoch",result.SourceEpoch);q.Parameters.AddWithValue("prepared",result.PreparedSessionId);q.Parameters.AddWithValue("rev",result.ConfigurationRevision);q.Parameters.AddWithValue("profile",NpgsqlDbType.Uuid,(object?)result.PreparedProfileId??DBNull.Value);q.Parameters.AddWithValue("date",result.Input.StartDate);q.Parameters.AddWithValue("outcome",result.ExecutionOutcome);q.Parameters.AddWithValue("version",BacktestingResidentSavedResult.Version);q.Parameters.AddWithValue("hash",hash);q.Parameters.AddWithValue("bytes",bytes);await q.ExecuteNonQueryAsync(token);
  }
  await using(var q=new NpgsqlCommand("SELECT metadata_sha256,metadata FROM backtesting_results.resident_result WHERE run_id=@run AND generation=@gen",c,tx)){
   q.Parameters.AddWithValue("run",result.Run.RunId);q.Parameters.AddWithValue("gen",result.Run.Generation);await using var r=await q.ExecuteReaderAsync(token);if(!await r.ReadAsync(token)||r.GetString(0)!=hash||!r.GetFieldValue<byte[]>(1).AsSpan().SequenceEqual(bytes))throw new InvalidDataException("BACKTEST.RESIDENT.RESULT_IMMUTABLE_CONFLICT");
  }
  await tx.CommitAsync(token);return Artifact(result,bytes.Length,hash);
 }
 public static BacktestingResidentSavedArtifact Artifact(BacktestingResidentSavedResult result,long bytes,string hash)=>new(hash,bytes,hash){StorageKind="PostgreSQL",ResultId=$"{result.Run.RunId:D}/{result.Run.Generation}"};
 public async Task<BacktestingResidentSavedResult?> LoadAsync(Guid runId,long generation,CancellationToken token=default)
 {await using var c=await source.OpenConnectionAsync(token);await using var q=new NpgsqlCommand("SELECT metadata_sha256,metadata FROM backtesting_results.resident_result WHERE run_id=@run AND generation=@gen",c);q.Parameters.AddWithValue("run",runId);q.Parameters.AddWithValue("gen",generation);await using var r=await q.ExecuteReaderAsync(token);return await r.ReadAsync(token)?Read(r):null;}
 public async Task<IReadOnlyList<BacktestingResidentSavedResult>> ListAsync(int limit=100,CancellationToken token=default)
 {if(limit is<1 or>1000)throw new ArgumentOutOfRangeException(nameof(limit));await using var c=await source.OpenConnectionAsync(token);await using var q=new NpgsqlCommand("SELECT metadata_sha256,metadata FROM backtesting_results.resident_result ORDER BY saved_at_utc DESC,run_id,generation LIMIT @limit",c);q.Parameters.AddWithValue("limit",limit);await using var r=await q.ExecuteReaderAsync(token);var result=new List<BacktestingResidentSavedResult>();while(await r.ReadAsync(token))result.Add(Read(r));return result;}
 static BacktestingResidentSavedResult Read(NpgsqlDataReader r){var bytes=r.GetFieldValue<byte[]>(1);if(Convert.ToHexStringLower(SHA256.HashData(bytes))!=r.GetString(0))throw new InvalidDataException("BACKTEST.RESIDENT.RESULT_METADATA_CHANGED");return BacktestingResidentSavedResultCodec.Decode(bytes);}
}