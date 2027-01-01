using System.Text.Json;
using Npgsql;
namespace TomasAI.IFM.Application.Backtesting.Control;
public sealed partial class BacktestingPreparedStore
{
 async Task<BacktestingPreparedSessionPayload> LoadSessionCoreAsync(Guid profileId,long revision,DateOnly session,CancellationToken token=default)
 {
  await using var c=await source.OpenConnectionAsync(token);
  var config=await ReadConfigurationAsync(c,null,profileId,revision,token)??throw Failure(404,"BACKTEST.SETUP.CONFIGURATION_NOT_FOUND");
  var reference=config.Sessions.SingleOrDefault(x=>x.SessionDate==session)??throw Failure(422,"BACKTEST.SETUP.SESSION_NOT_PREPARED");
  await using var q=new NpgsqlCommand("SELECT contract_version,session_date,payload FROM backtesting_setup.backtesting_prepared_data WHERE payload_sha256=@sha",c);
  q.Parameters.AddWithValue("sha",reference.PayloadSha256);await using var r=await q.ExecuteReaderAsync(token);
  if(!await r.ReadAsync(token))throw Failure(503,"BACKTEST.SETUP.PREPARED_PAYLOAD_MISSING");
  if(r.GetInt32(0)!=config.Definition.PayloadContractVersion||r.GetFieldValue<DateOnly>(1)!=session)throw Failure(503,"BACKTEST.SETUP.PREPARED_PAYLOAD_UNSUPPORTED");
  var bytes=r.GetFieldValue<byte[]>(2);if(bytes.Length is<1 or>BacktestingPreparedLimits.MaximumSupportedPreparedBytes||bytes.LongLength>config.Definition.Limits.MaximumPreparedBytes)throw Failure(503,"BACKTEST.SETUP.PREPARED_PAYLOAD_LIMIT");
  // Loading decodes persisted typed values; it never rehashes/requalifies source archives or repairs data.
  BacktestingPreparedSessionPayload payload;
  try{payload=JsonSerializer.Deserialize<BacktestingPreparedSessionPayload>(bytes)??throw Failure(503,"BACKTEST.SETUP.PREPARED_PAYLOAD_UNREADABLE");}
  catch(JsonException){throw Failure(503,"BACKTEST.SETUP.PREPARED_PAYLOAD_UNREADABLE");}
  if(payload.Calendar is null||payload.InitialSeed is null||payload.ReplayRecords.IsDefault||payload.StrategyTemplates.IsDefault)throw Failure(503,"BACKTEST.SETUP.PREPARED_PAYLOAD_UNREADABLE");
  if(payload.Version!=config.Definition.PayloadContractVersion||payload.SessionDate!=session)throw Failure(503,"BACKTEST.SETUP.PREPARED_PAYLOAD_UNSUPPORTED");return payload with{LoadedByteLength=bytes.LongLength};
 }
}
