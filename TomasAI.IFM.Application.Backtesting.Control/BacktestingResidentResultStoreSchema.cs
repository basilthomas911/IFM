using Npgsql;
namespace TomasAI.IFM.Application.Backtesting.Control;
public static class BacktestingResidentResultStoreSchema
{
 internal const string InstallSql="""
 CREATE SCHEMA IF NOT EXISTS backtesting_results;
 CREATE TABLE IF NOT EXISTS backtesting_results.resident_result (
  run_id uuid NOT NULL,generation bigint NOT NULL CHECK(generation>0),source_epoch uuid NOT NULL,
  prepared_session_id uuid NOT NULL,configuration_revision bigint NOT NULL CHECK(configuration_revision>0),
  prepared_profile_id uuid NULL,session_date date NOT NULL,execution_outcome text NOT NULL,
  metadata_version text NOT NULL,metadata_sha256 text NOT NULL CHECK(metadata_sha256 ~ '^[0-9a-f]{64}$'),
  metadata bytea NOT NULL CHECK(octet_length(metadata) BETWEEN 1 AND 1048576),saved_at_utc timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY(run_id,generation));
 """;
 public static async Task InstallAsync(NpgsqlDataSource source,CancellationToken token=default)
 {BacktestingPreparedStoreSchema.RequireDedicatedDatabase(source);await using var c=await source.OpenConnectionAsync(token);await using var q=new NpgsqlCommand(InstallSql,c);await q.ExecuteNonQueryAsync(token);}
}