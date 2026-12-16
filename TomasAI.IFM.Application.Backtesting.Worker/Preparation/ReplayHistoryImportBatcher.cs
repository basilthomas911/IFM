namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;

/// <summary>Bounded independent imports. Every actor request is joined before verifying the whole committed handoff group.</summary>
public static class ReplayHistoryImportBatcher
{
    public const int MaximumConcurrentImports=8;
    public static async Task ExecuteAsync<T>(IEnumerable<T> entries,Func<T,CancellationToken,Task> import,
        Func<T[],CancellationToken,Task> verifyHandoffs,CancellationToken token)
    {
        foreach(var batch in entries.Chunk(MaximumConcurrentImports))
        {
            token.ThrowIfCancellationRequested();
            await Task.WhenAll(batch.Select(async entry=>await import(entry,token).ConfigureAwait(false))).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            await verifyHandoffs(batch,token).ConfigureAwait(false);
        }
    }
}
