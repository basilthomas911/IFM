using System.Collections.Immutable;
using Npgsql;
namespace TomasAI.IFM.Application.Backtesting.Control;
public sealed partial class BacktestingPreparedStore
{
 public Task<BacktestingPreparedStoreSelection?> LoadSelectedAsync(CancellationToken token=default)=>AccessAsync(()=>LoadSelectedCoreAsync(token),false);
 public Task<IReadOnlyList<BacktestingPreparedSavedConfiguration>> ListAsync(CancellationToken token=default)=>AccessAsync(()=>ListCoreAsync(token),false);
 public Task<BacktestingPreparedSessionPayload> LoadSessionAsync(Guid id,long revision,DateOnly session,CancellationToken token=default)=>AccessAsync(()=>LoadSessionCoreAsync(id,revision,session,token),false);
 public Task<BacktestingPreparedStoreSelection> SaveCompletedAsync(long expectedSelectionVersion,BacktestingPreparedSavedConfiguration configuration,ImmutableArray<BacktestingPreparedSessionPayload> newPayloads,CancellationToken token=default)=>AccessAsync(()=>SaveCompletedCoreAsync(expectedSelectionVersion,configuration,newPayloads,token),true);
 public Task<BacktestingPreparedStoreSelection> SelectAsync(long expectedSelectionVersion,Guid profileId,long revision,DateOnly session,ImmutableArray<string> strategies,CancellationToken token=default)=>AccessAsync(()=>SelectCoreAsync(expectedSelectionVersion,profileId,revision,session,strategies,token),true);
 internal static async Task<T> AccessAsync<T>(Func<Task<T>> operation,bool write)
 {
  try{return await operation().ConfigureAwait(false);}
  catch(PostgresException error)when(error.SqlState is "42P01" or "3F000")
  {throw Failure(503,"BACKTEST.SETUP.SCHEMA_INSTALL_REQUIRED");}
  catch(PostgresException)
  {throw Failure(503,write?"BACKTEST.SETUP.SAVE_REJECTED":"BACKTEST.SETUP.STORE_READ_UNAVAILABLE");}
  catch(NpgsqlException)
  {
   // A lost COMMIT acknowledgement cannot truthfully promise rollback. Read the saved selection explicitly.
   // This never retries a write, installs schema, repairs preparation or replays a strategy.
   throw Failure(503,write?"BACKTEST.SETUP.SAVE_OUTCOME_UNKNOWN_CHECK_SAVED_SELECTION":"BACKTEST.SETUP.STORE_READ_UNAVAILABLE");
  }
 }
}
