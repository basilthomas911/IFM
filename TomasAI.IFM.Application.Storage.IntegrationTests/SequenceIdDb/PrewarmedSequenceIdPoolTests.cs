using System.Collections.Concurrent;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Framework.SequenceId.Postgres;
using Xunit;

namespace TomasAI.IFM.Application.Storage.IntegrationTests.SequenceIdDb;

/// <summary>Allocator contract tests with a counting fake DB; these do not claim PostgreSQL integration.</summary>
public sealed class PrewarmedSequenceIdPoolTests
{
    static readonly SequenceIdPoolOptions Options = new(2, 100);

    [Fact]
    public async Task ColdAndExhaustedConsumptionNeverCallsTheDatabase()
    {
        var db = new CountingDatabase();
        using var generator = new PostgresSequenceIdGenerator(db);
        var pool = generator.GetOrCreatePool("lane/open", SequenceName.Trade_OrderId, Options);
        Assert.False(pool.TryGetNext(out _));
        Assert.Equal(0, db.Calls);
        await pool.ReplenishAsync();
        var preparedCalls = db.Calls;
        db.Fail = true;
        for (var index = 0; index < 200; index++) Assert.True(pool.TryGetNext(out _));
        Assert.False(pool.TryGetNext(out var missing));
        Assert.Equal(0, missing);
        Assert.Equal(preparedCalls, db.Calls);
    }

    [Fact]
    public async Task PoolsLegacyConsumersAndOtherProcessesHaveDisjointRanges()
    {
        var db = new CountingDatabase();
        using var first = new PostgresSequenceIdGenerator(db);
        using var second = new PostgresSequenceIdGenerator(db);
        var opening = first.GetOrCreatePool("lane/open", SequenceName.Trade_OrderId, Options);
        var closing = first.GetOrCreatePool("lane/close", SequenceName.Trade_OrderId, Options);
        var other = second.GetOrCreatePool("lane/open", SequenceName.Trade_OrderId, Options);
        await Task.WhenAll(opening.ReplenishAsync().AsTask(), closing.ReplenishAsync().AsTask(), other.ReplenishAsync().AsTask());
        var ids = new ConcurrentBag<long>();
        await Task.WhenAll(Enumerable.Range(0, 200).Select(async _ =>
        {
            Assert.True(opening.TryGetNext(out var openId));
            Assert.True(closing.TryGetNext(out var closeId));
            Assert.True(other.TryGetNext(out var otherId));
            ids.Add(openId); ids.Add(closeId); ids.Add(otherId);
            ids.Add(await first.GetSequenceIdAsync(SequenceName.Trade_OrderId));
        }));
        Assert.Equal(800, ids.Distinct().Count());
        Assert.Equal(8, db.Reservations);
    }

    [Fact]
    public async Task ConcurrentRefillAndConsumersCannotDuplicateOrExceedBoundedCapacity()
    {
        var db = new CountingDatabase();
        using var generator = new PostgresSequenceIdGenerator(db);
        var pool = generator.GetOrCreatePool("lane", SequenceName.Trade_TradeId, Options);
        await pool.ReplenishAsync();
        var ids = new ConcurrentBag<long>();
        for (var round = 0; round < 20; round++)
        {
            await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
            {
                for (var index = 0; index < 100; index++)
                {
                    if (pool.TryGetNext(out var id)) ids.Add(id);
                    if (index % 17 == 0) await pool.ReplenishAsync();
                }
            })));
            Assert.InRange(pool.Available, 0, 200);
        }
        Assert.NotEmpty(ids);
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    public async Task FailedBackgroundRefillRetainsCapacityAndRetriesOffPath()
    {
        var db = new CountingDatabase();
        using var generator = new PostgresSequenceIdGenerator(db);
        var pool = generator.GetOrCreatePool("lane", SequenceName.Trade_OrderId, Options);
        await pool.ReplenishAsync();
        for (var index = 0; index < 100; index++) Assert.True(pool.TryGetNext(out _));
        var worker = new SequenceIdPoolRefillWorker(pool, 100);
        db.Fail = true;
        Assert.False(await worker.RefillIfNeededAsync());
        Assert.NotNull(worker.LastFailure);
        var calls = db.Calls;
        Assert.True(pool.TryGetNext(out _));
        Assert.Equal(calls, db.Calls);
        db.Fail = false;
        Assert.True(await worker.RefillIfNeededAsync());
        Assert.Null(worker.LastFailure);
        Assert.Equal(199, pool.Available);
    }

    [Fact]
    public async Task ConsumptionDoesNotWaitForBlockedPreparation()
    {
        var db = new CountingDatabase();
        using var generator = new PostgresSequenceIdGenerator(db);
        var pool = generator.GetOrCreatePool("lane", SequenceName.Trade_OrderId, Options);
        await pool.ReplenishAsync();
        for (var index = 0; index < 100; index++) Assert.True(pool.TryGetNext(out _));
        db.Block = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var refill = pool.ReplenishAsync().AsTask();
        Assert.False(refill.IsCompleted);
        try
        {
            var consuming = Task.Run(() =>
            {
                for (var index = 0; index < 100; index++) Assert.True(pool.TryGetNext(out _));
                Assert.False(pool.TryGetNext(out _));
            });
            await consuming.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { db.Block.SetResult(); }
        await refill;
    }

    [Fact]
    public async Task RestartBurnsRemainderInsteadOfReplayingCursor()
    {
        var db = new CountingDatabase();
        using (var original = new PostgresSequenceIdGenerator(db))
        {
            var pool = original.GetOrCreatePool("lane", SequenceName.Trade_OrderId, Options);
            await pool.ReplenishAsync();
            Assert.True(pool.TryGetNext(out var first));
            Assert.Equal(1, first);
        }
        using var restarted = new PostgresSequenceIdGenerator(db);
        var fresh = restarted.GetOrCreatePool("lane", SequenceName.Trade_OrderId, Options);
        Assert.False(fresh.TryGetNext(out _));
        await fresh.ReplenishAsync();
        Assert.True(fresh.TryGetNext(out var next));
        Assert.Equal(201, next);
    }

    [Fact]
    public async Task NamespaceAndProtectedClosingPoolsRemainIndependent()
    {
        var db = new CountingDatabase();
        using var generator = new PostgresSequenceIdGenerator(db);
        var open = generator.GetOrCreatePool("lane/open", SequenceName.Trade_OrderId, Options);
        var close = generator.GetOrCreatePool("lane/close", SequenceName.Trade_OrderId, Options);
        var trade = generator.GetOrCreatePool("lane/open", SequenceName.Trade_TradeId, Options);
        await open.ReplenishAsync(); await close.ReplenishAsync(); await trade.ReplenishAsync();
        for (var index = 0; index < 200; index++) Assert.True(open.TryGetNext(out _));
        Assert.False(open.TryGetNext(out _));
        Assert.Equal(200, close.Available);
        Assert.True(trade.TryGetNext(out var tradeId));
        Assert.Equal(1, tradeId);
    }

    [Fact]
    public async Task InvalidBusinessRangeIsNeverPublished()
    {
        var db = new CountingDatabase { NextStart = int.MaxValue - 50L };
        using var generator = new PostgresSequenceIdGenerator(db);
        var pool = generator.GetOrCreatePool("lane", SequenceName.Trade_OrderId, Options);
        await Assert.ThrowsAsync<OverflowException>(() => pool.ReplenishAsync().AsTask());
        Assert.False(pool.TryGetNext(out _));
        Assert.Equal(0, pool.Available);
    }

    [Fact]
    public async Task AllocationSizeAndCancellationAreValidatedBeforePublication()
    {
        var db = new CountingDatabase { AllocationSize = 1 };
        using var generator = new PostgresSequenceIdGenerator(db);
        var pool = generator.GetOrCreatePool("lane", SequenceName.Trade_OrderId, Options);
        await Assert.ThrowsAsync<InvalidOperationException>(() => pool.ReplenishAsync().AsTask());
        Assert.Equal(0, db.Reservations);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pool.ReplenishAsync(cancelled.Token).AsTask());
        Assert.False(pool.TryGetNext(out _));
    }

    [Fact]
    public void ExistingPoolCannotBeReconfiguredAndDisposeRetiresCapacity()
    {
        var generator = new PostgresSequenceIdGenerator(new CountingDatabase());
        var pool = generator.GetOrCreatePool("lane", SequenceName.Trade_OrderId, Options);
        Assert.Same(pool, generator.GetOrCreatePool("lane", SequenceName.Trade_OrderId, Options));
        Assert.Throws<InvalidOperationException>(() => generator.GetOrCreatePool("lane", SequenceName.Trade_OrderId, new(3, 100)));
        generator.Dispose();
        Assert.False(pool.TryGetNext(out _));
        Assert.Equal(0, pool.Available);
    }

    [Fact]
    public async Task SupervisedRefillLoopObservesShutdownCancellation()
    {
        using var generator = new PostgresSequenceIdGenerator(new CountingDatabase());
        var pool = generator.GetOrCreatePool("lane", SequenceName.Trade_OrderId, Options);
        var worker = new SequenceIdPoolRefillWorker(pool, 100);
        using var cancellation = new CancellationTokenSource();
        var running = worker.RunAsync(TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(40), cancellation.Token);
        Assert.Equal(200, pool.Available);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
    }

    sealed class CountingDatabase : ISequenceIdDbContext
    {
        readonly ConcurrentDictionary<SequenceName, long> starts = new();
        int calls, reservations;
        internal bool Fail;
        internal TaskCompletionSource? Block;
        internal long NextStart = 1;
        internal long AllocationSize = 100;
        internal int Calls => Volatile.Read(ref calls);
        internal int Reservations => Volatile.Read(ref reservations);
        public Task<long> GetSequenceAllocationSizeAsync(SequenceName sequenceName, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref calls);
            cancellationToken.ThrowIfCancellationRequested();
            if (Fail) throw new InvalidOperationException("Database access prohibited.");
            return Task.FromResult(AllocationSize);
        }
        public Task<long> GetCurrentSequenceIdAsync(SequenceName sequenceName, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("High-watermark lookup prohibited.");
        public async Task<long> GetNextSequenceIdAsync(SequenceName sequenceName, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref calls);
            cancellationToken.ThrowIfCancellationRequested();
            if (Fail) throw new InvalidOperationException("Database access prohibited.");
            if (Block is { } block) await block.Task.WaitAsync(cancellationToken);
            Interlocked.Increment(ref reservations);
            return starts.AddOrUpdate(sequenceName, NextStart, (_, old) => checked(old + 100));
        }
    }
}
