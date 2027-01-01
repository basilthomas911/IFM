using Npgsql;
using TomasAI.IFM.Application.Backtesting.Control;
internal sealed record BacktestingResidentStorageSetup(bool Configured,string? Error);
/// <summary>Trusted wiring only; no connection, schema install or prepared-file IO.</summary>
internal static class BacktestingResidentStorage
{
 internal static BacktestingResidentStorageSetup Configure(IServiceCollection services,BacktestingHostOptions options,Func<string,string?> environment)
 {
  if(options.PreparedImports is{Length:>0} imports)services.AddSingleton<IBacktestingPreparedInputPreparer>(new BacktestingPreparedTrustedFileCatalog(imports));
  if(options.PreparedStoreConnectionEnvironmentVariable is not{} variable)return new(false,null);
  var connection=environment(variable);if(string.IsNullOrWhiteSpace(connection))return new(false,"BACKTEST.PREPARED.STORE_CONNECTION_REQUIRED");
  try
  {
   var parsed=new NpgsqlConnectionStringBuilder(connection);
   if(parsed.Database!=BacktestingPreparedStoreSchema.Database)return new(false,"BACKTEST.PREPARED.DEDICATED_CONTROL_DATABASE_REQUIRED");
   if(string.IsNullOrWhiteSpace(parsed.Host))return new(false,"BACKTEST.PREPARED.STORE_CONNECTION_INVALID");
   // Factory ownership disposes the data source with the API container.
   services.AddSingleton<NpgsqlDataSource>(_=>NpgsqlDataSource.Create(connection));
   services.AddSingleton<IBacktestingPreparedStore>(p=>new BacktestingPreparedStore(p.GetRequiredService<NpgsqlDataSource>()));return new(true,null);
  }
  catch(ArgumentException){return new(false,"BACKTEST.PREPARED.STORE_CONNECTION_INVALID");}
 }
}
