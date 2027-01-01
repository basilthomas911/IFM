using System.Security.Cryptography;
using System.Text.Json;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.Control;
internal static partial class BacktestingResidentSavedQueries
{
 sealed partial class SavedReader
 {
  string ResolveConnection(BacktestingResidentSavedResult s)
  {
   var refs=s.DurableReferences;if(refs.SourceEpoch!=s.SourceEpoch||refs.FinancialDatabase!="ifm_ram_"+s.Run.RunId.ToString("N")||refs.EvaluationScopeId!=s.Run.RunId.ToString("D")&&refs.EvaluationScopeId!="Resident/"+s.Run.RunId.ToString("N")||string.IsNullOrWhiteSpace(refs.AuditNamespace)||refs.ResourceProfilePath is not{} path||!Path.IsPathFullyQualified(path)||refs.ResourceProfileSha256 is not{Length:64})throw new InvalidDataException("BACKTEST.RESIDENT.SAVED_SOURCE_REFERENCE_INVALID");
   var bytes=File.ReadAllBytes(path);if(bytes.Length>65536||Convert.ToHexStringLower(SHA256.HashData(bytes))!=refs.ResourceProfileSha256)throw new InvalidDataException("BACKTEST.RESIDENT.SAVED_PROFILE_PIN_MISMATCH");
   var old=JsonSerializer.Deserialize<BacktestingResidentFinancialResources.Profile>(bytes)??throw new InvalidDataException();
   var current=JsonSerializer.Deserialize<BacktestingResidentFinancialResources.Profile>(File.ReadAllBytes(options.FinancialResourcesPath??throw new InvalidDataException()))??throw new InvalidDataException();
   if(old.PostgresContainerId!=current.PostgresContainerId||!old.RuntimePrincipal.StartsWith("ifm_bt_",StringComparison.Ordinal)||!Path.IsPathFullyQualified(old.RuntimeCredentialsPath))throw new InvalidDataException("BACKTEST.RESIDENT.SAVED_OWNED_SOURCE_REQUIRED");
   using var credentials=JsonDocument.Parse(File.ReadAllBytes(old.RuntimeCredentialsPath));var user=credentials.RootElement.GetProperty("UserId").GetString();var password=credentials.RootElement.GetProperty("Password").GetString();if(user!=old.RuntimePrincipal||string.IsNullOrEmpty(password))throw new InvalidDataException("BACKTEST.RESIDENT.SAVED_SOURCE_CREDENTIAL_SCOPE");
   var setup=BacktestingResidentHost.ReadSavedFinancialSetup(File.ReadAllBytes(options.FinancialSetupPath??throw new InvalidDataException()));var connection=new NpgsqlConnectionStringBuilder(setup.Configuration(s.Run.RunId)["Storage:PostgresConnection"]);
   if(connection.Host!="127.0.0.1"||connection.Port!=64082)throw new InvalidDataException("BACKTEST.RESIDENT.SAVED_OWNED_ENDPOINT_REQUIRED");
   connection.Database=refs.FinancialDatabase;connection.Username=user;connection.Password=password;connection.Pooling=false;connection.Timeout=5;connection.CommandTimeout=15;return connection.ConnectionString;
  }
 }
}
