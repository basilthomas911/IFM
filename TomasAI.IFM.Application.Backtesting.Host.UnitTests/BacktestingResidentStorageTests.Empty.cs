using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TomasAI.IFM.Application.Backtesting.Control;
public sealed partial class BacktestingResidentStorageTests
{
 [Theory][InlineData(false)][InlineData(true)]
 public async Task Exact_startup_hook_only_reads_selected_data_and_reports_empty_or_failed_load(bool failed)
 {
  var services=new ServiceCollection();var setup=BacktestingResidentHost.ConfigureServices(services,Options(),_=>"Host=127.0.0.1;Port=1;Database=ifm_backtest_control;Username=fixture;Timeout=1;Pooling=false");
  var store=new EmptyStore{Fail=failed};services.RemoveAll<IBacktestingPreparedStore>();services.AddSingleton<IBacktestingPreparedStore>(store);await using var p=services.BuildServiceProvider();
  await BacktestingResidentHost.LoadPreparedAsync(p,setup,default);Assert.Equal(1,store.Reads);Assert.Equal(0,store.Mutations);var loader=p.GetRequiredService<BacktestingPreparedResidentLoader>();Assert.Null(loader.Current);Assert.Equal(failed?"LoadFailed":"ConfigurationRequired",loader.Status().State);Assert.False(p.GetRequiredService<BacktestingResidentSession>().Status().CanStart);
 }
 sealed class EmptyStore:IBacktestingPreparedStore
 {
  public bool Fail;public int Reads,Mutations;
  public Task<BacktestingPreparedStoreSelection?> LoadSelectedAsync(CancellationToken t=default){Reads++;if(Fail)throw new BacktestingControlFailure(503,"BACKTEST.SETUP.STORE_READ_UNAVAILABLE");return Task.FromResult<BacktestingPreparedStoreSelection?>(null);}
  public Task<IReadOnlyList<BacktestingPreparedSavedConfiguration>> ListAsync(CancellationToken t=default)=>throw new InvalidOperationException("Startup cannot list all profiles");
  public Task<BacktestingPreparedSessionPayload> LoadSessionAsync(Guid id,long r,DateOnly d,CancellationToken t=default)=>throw new InvalidOperationException("No selected payload");
  public Task<BacktestingPreparedStoreSelection> SaveCompletedAsync(long v,BacktestingPreparedSavedConfiguration c,ImmutableArray<BacktestingPreparedSessionPayload> p,CancellationToken t=default){Mutations++;throw new InvalidOperationException("No startup saves");}
  public Task<BacktestingPreparedStoreSelection> SelectAsync(long v,Guid id,long r,DateOnly d,ImmutableArray<string> s,CancellationToken t=default){Mutations++;throw new InvalidOperationException("No startup selections");}
 }
}
