using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;

namespace TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.State;

/// <summary>Owns the resident actor's writer lifetime, heartbeat, admission and recovery sequencing.</summary>
public sealed class FuturesItiResidentCoordinator : IAsyncDisposable
{
    public const long Fence = 0x49464D495449;
    readonly IEventSourceActorDbContext database;
    readonly IEventSourceResidentSession session;
    readonly SemaphoreSlim gate = new(1, 1);
    readonly CancellationTokenSource lifetime = new();
    Task heartbeat = Task.CompletedTask;
    long lastProof, transactionCount, journalWrites;
    int failed, disposed;
    FuturesItiResidentCoordinator(IEventSourceActorDbContext database, IEventSourceResidentSession session)
        => (this.database, this.session) = (database, session);
    public long Transactions => Interlocked.Read(ref transactionCount);
    public long JournalWrites => Interlocked.Read(ref journalWrites);
    public int BackendProcessId => session.BackendProcessId;
    public string JournalNamespace => session.JournalNamespace;
    public bool IsOwned => Volatile.Read(ref failed) == 0 && Volatile.Read(ref disposed) == 0
        && session.IsUsable && System.Diagnostics.Stopwatch.GetElapsedTime(Interlocked.Read(ref lastProof)) < TimeSpan.FromSeconds(5);
    public void AssertOwned()
    {
        if (IsOwned) return;
        Interlocked.Exchange(ref failed, 1);
        throw new InvalidOperationException("ITI writer ownership is unavailable; stop intake and reconcile before recovery.");
    }
    public static async Task<FuturesItiResidentCoordinator> OpenAsync(IEventSourceActorDbContext database, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(database);
        var session = await database.OpenResidentSessionAsync(Fence, token).ConfigureAwait(false);
        var owner = new FuturesItiResidentCoordinator(database, session);
        Interlocked.Exchange(ref owner.lastProof, System.Diagnostics.Stopwatch.GetTimestamp());
        owner.heartbeat = owner.PulseAsync();
        return owner;
    }
    public async Task<T> ExecuteAsync<T>(Func<EnlistedEventTransaction, CancellationToken, Task<T>> operation, CancellationToken token = default)
    {
        AssertOwned();
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            AssertOwned();
            var result = await session.ExecuteAsync(operation, token).ConfigureAwait(false);
            Interlocked.Exchange(ref lastProof, System.Diagnostics.Stopwatch.GetTimestamp());
            Interlocked.Increment(ref transactionCount);
            return result;
        }
        finally { gate.Release(); }
    }
    public async Task<IReadOnlyList<long>> AppendInputsAsync(IReadOnlyList<FuturesItiJournalInput> inputs, CancellationToken token = default)
    {
        var result = await ExecuteAsync((transaction, ct) => database.AppendFuturesItiInputsAsync(transaction, inputs, ct), token).ConfigureAwait(false);
        Interlocked.Add(ref journalWrites, inputs.Count);
        return result;
    }
    public async IAsyncEnumerable<FuturesItiStoredInput> ReadPendingAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token = default)
    {
        AssertOwned();
        await foreach (var input in database.ReadPendingFuturesItiInputsAsync(token).ConfigureAwait(false))
            yield return input;
    }
    public Task<IReadOnlyList<FuturesItiStoredInput>> ReadCheckpointInputsAsync(CancellationToken token = default)
        => ExecuteAsync((transaction, ct) => database.ReadFuturesItiCheckpointInputsAsync(transaction, ct), token);
    public Task<IReadOnlyList<FuturesItiStoredInput>> ReadOriginalSourceAsync(string stream, Guid epoch, long ordinal, CancellationToken token = default)
        => ExecuteAsync((transaction, ct) => database.ReadOriginalFuturesItiSourceAsync(transaction, stream, epoch, ordinal, ct), token);
    public Task<bool> BindJournalRootAsync(Guid root, CancellationToken token = default)
        => ExecuteAsync((transaction, ct) => database.BindFuturesItiJournalRootAsync(transaction, root, ct), token);
    public Task<bool> BridgeEpochAsync(string stream, Guid prior, long ordinal, long sequence, Guid next, CancellationToken token)
        => ExecuteAsync((transaction, ct) => database.BridgeFuturesItiEpochAsync(transaction, stream, prior, ordinal, sequence, next, ct), token);
    public Task<IReadOnlyList<FuturesItiRetiredEpoch>> ReadRetiredEpochsAsync(CancellationToken token)
        => ExecuteAsync((transaction, ct) => database.ReadFuturesItiRetiredEpochsAsync(transaction, ct), token);
    public Task<bool> SealAsync(string stream, Guid epoch, long ordinal, long sequence, long version, CancellationToken token)
        => ExecuteAsync((transaction, ct) => database.SealFuturesItiEpochAsync(transaction, stream, epoch, ordinal, sequence, version, ct), token);
    async Task PulseAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(lifetime.Token).ConfigureAwait(false))
            {
                await gate.WaitAsync(lifetime.Token).ConfigureAwait(false);
                try
                {
                    await session.ProbeAsync(lifetime.Token).ConfigureAwait(false);
                    Interlocked.Exchange(ref lastProof, System.Diagnostics.Stopwatch.GetTimestamp());
                }
                finally { gate.Release(); }
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch { Interlocked.Exchange(ref failed, 1); }
    }
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        await lifetime.CancelAsync().ConfigureAwait(false);
        await heartbeat.ConfigureAwait(false);
        await gate.WaitAsync().ConfigureAwait(false);
        try { await session.DisposeAsync().ConfigureAwait(false); }
        finally { gate.Release(); gate.Dispose(); lifetime.Dispose(); }
    }
}
