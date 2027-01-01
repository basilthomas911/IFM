using Npgsql;
using NpgsqlTypes;
namespace TomasAI.IFM.Application.Backtesting.Control;
public sealed partial class BacktestingPreparedStore
{
 static async Task PutPayloadAsync(NpgsqlConnection c,NpgsqlTransaction t,BacktestingPreparedSessionPayload payload,byte[] bytes,string sha,CancellationToken token)
 {
  await using(var q=new NpgsqlCommand("INSERT INTO backtesting_setup.backtesting_prepared_data(payload_sha256,contract_version,session_date,payload) VALUES(@sha,@v,@date,@bytes) ON CONFLICT(payload_sha256) DO NOTHING",c,t))
  {q.Parameters.AddWithValue("sha",sha);q.Parameters.AddWithValue("v",payload.Version);q.Parameters.AddWithValue("date",payload.SessionDate);q.Parameters.AddWithValue("bytes",bytes);await q.ExecuteNonQueryAsync(token);}
  await using var check=new NpgsqlCommand("SELECT contract_version,session_date,payload FROM backtesting_setup.backtesting_prepared_data WHERE payload_sha256=@sha",c,t);check.Parameters.AddWithValue("sha",sha);
  await using var r=await check.ExecuteReaderAsync(token);
  if(!await r.ReadAsync(token)||r.GetInt32(0)!=payload.Version||r.GetFieldValue<DateOnly>(1)!=payload.SessionDate||!r.GetFieldValue<byte[]>(2).AsSpan().SequenceEqual(bytes))throw Failure(409,"BACKTEST.SETUP.IMMUTABLE_PAYLOAD_CONFLICT");
 }
 static async Task RequireReferenceAsync(NpgsqlConnection c,NpgsqlTransaction t,BacktestingPreparedSessionReference reference,int version,CancellationToken token)
 {
  await using var q=new NpgsqlCommand("SELECT contract_version,session_date FROM backtesting_setup.backtesting_prepared_data WHERE payload_sha256=@sha",c,t);q.Parameters.AddWithValue("sha",reference.PayloadSha256);
  await using var r=await q.ExecuteReaderAsync(token);
  if(!await r.ReadAsync(token)||r.GetInt32(0)!=version||r.GetFieldValue<DateOnly>(1)!=reference.SessionDate)throw Failure(422,"BACKTEST.SETUP.PREPARED_REFERENCE_UNAVAILABLE");
 }
 static async Task RequireNextRevisionAsync(NpgsqlConnection c,NpgsqlTransaction t,BacktestingPreparedSavedConfiguration saved,CancellationToken token)
 {
  await using var q=new NpgsqlCommand("SELECT COALESCE(MAX(saved_revision),0) FROM backtesting_setup.backtesting_configuration WHERE profile_id=@id",c,t);q.Parameters.AddWithValue("id",saved.Definition.ProfileId);
  var previous=Convert.ToInt64(await q.ExecuteScalarAsync(token));if(saved.Definition.Revision!=checked(previous+1))throw Failure(409,"BACKTEST.SETUP.SAVED_REVISION_CONFLICT");
 }
 static void AddConfiguration(NpgsqlCommand q,BacktestingPreparedSavedConfiguration s)
 {
  q.Parameters.AddWithValue("id",s.Definition.ProfileId);q.Parameters.AddWithValue("rev",s.Definition.Revision);q.Parameters.AddWithValue("name",s.Definition.Name);
  q.Parameters.AddWithValue("start",s.Definition.StartDate);q.Parameters.AddWithValue("end",s.Definition.EndDateInclusive);q.Parameters.AddWithValue("v",s.Definition.PayloadContractVersion);
  q.Parameters.AddWithValue("json",NpgsqlDbType.Jsonb,System.Text.Json.JsonSerializer.Serialize(s));q.Parameters.AddWithValue("session",s.SelectedSessionDate);q.Parameters.AddWithValue("strategies",s.SelectedStrategies.ToArray());
 }
 static async Task InsertConfigurationAsync(NpgsqlConnection c,NpgsqlTransaction t,BacktestingPreparedSavedConfiguration saved,CancellationToken token)
 {
  await using var q=new NpgsqlCommand("INSERT INTO backtesting_setup.backtesting_configuration(profile_id,saved_revision,profile_name,start_date,end_date,contract_version,document,selected_session,selected_strategies) VALUES(@id,@rev,@name,@start,@end,@v,@json,@session,@strategies)",c,t);AddConfiguration(q,saved);await q.ExecuteNonQueryAsync(token);
 }
 static async Task<BacktestingPreparedStoreSelection> WriteSelectionAsync(NpgsqlConnection c,NpgsqlTransaction t,BacktestingPreparedStoreSelection? current,BacktestingPreparedSavedConfiguration saved,CancellationToken token)
 {
  var next=NextSelectionVersion(current);
  await using(var clear=new NpgsqlCommand("UPDATE backtesting_setup.backtesting_configuration SET is_selected=false WHERE is_selected",c,t))await clear.ExecuteNonQueryAsync(token);
  await using var q=new NpgsqlCommand("UPDATE backtesting_setup.backtesting_configuration SET is_selected=true,selection_version=@selection,profile_name=@name,document=@json,selected_session=@session,selected_strategies=@strategies WHERE profile_id=@id AND saved_revision=@rev",c,t);
  AddConfiguration(q,saved);q.Parameters.AddWithValue("selection",next);
  if(await q.ExecuteNonQueryAsync(token)!=1)throw Failure(409,"BACKTEST.SETUP.SELECTION_TARGET_MISSING");return new(next,saved);
 }
}
