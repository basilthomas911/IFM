using System.Collections.Immutable;
using TomasAI.IFM.Application.Backtesting.Control;
public sealed partial class BacktestingResidentStorageTests
{
 sealed class ForbiddenPreparer:IBacktestingPreparedInputPreparer
 {public int Calls;public Task<ImmutableArray<BacktestingPreparedSessionPayload>> PrepareAsync(BacktestingPreparedPreparationRequest r,CancellationToken t){Calls++;throw new InvalidOperationException("Startup cannot prepare inputs");}}
 sealed class CountingStore(IBacktestingPreparedStore inner):IBacktestingPreparedStore
 {
  public int SelectedReads,PayloadReads,Writes,Lists;
  public Task<BacktestingPreparedStoreSelection?> LoadSelectedAsync(CancellationToken t=default){SelectedReads++;return inner.LoadSelectedAsync(t);}
  public Task<BacktestingPreparedSessionPayload> LoadSessionAsync(Guid id,long r,DateOnly d,CancellationToken t=default){PayloadReads++;return inner.LoadSessionAsync(id,r,d,t);}
  public Task<IReadOnlyList<BacktestingPreparedSavedConfiguration>> ListAsync(CancellationToken t=default){Lists++;return inner.ListAsync(t);}
  public Task<BacktestingPreparedStoreSelection> SaveCompletedAsync(long v,BacktestingPreparedSavedConfiguration c,ImmutableArray<BacktestingPreparedSessionPayload> p,CancellationToken t=default){Writes++;throw new InvalidOperationException("Startup cannot save preparation");}
  public Task<BacktestingPreparedStoreSelection> SelectAsync(long v,Guid id,long r,DateOnly d,ImmutableArray<string> s,CancellationToken t=default){Writes++;throw new InvalidOperationException("Resident run selection cannot write preparation");}
 }
}
