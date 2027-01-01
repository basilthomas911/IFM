using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.EventSourceDb.EventLog;
using TomasAI.IFM.Application.Storage.PortfolioDb;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Shared.Time;
using Xunit;

namespace TomasAI.IFM.Application.Storage.UnitTests;

// Target/cache/writer ownership only. No connection is opened and no financial durability pass is inferred.
public sealed class ScopedFinancialStorageTests
{
    sealed class Clock(DateTimeOffset instant) : TimeProvider { public override DateTimeOffset GetUtcNow() => instant; }
    sealed class ReplayFacade : TimeProvider, IMessageClockIdentity
    {
        public string ClockDomainId => throw new InvalidOperationException("The concrete owner clock must be captured instead.");
        public Guid? RunId => throw new InvalidOperationException("The concrete owner clock must be captured instead.");
        public Guid? Generation => throw new InvalidOperationException("The concrete owner clock must be captured instead.");
        public override DateTimeOffset GetUtcNow() => throw new InvalidOperationException("The concrete owner clock must be captured instead.");
    }
    static readonly string[] Names = [EventSourceActorDbContext.EventSourceActorDbConnection, PortfolioDbContext.PortfolioDbConnection];
    sealed class Accessor : IDbConnectionScopeAccessor
    {
        readonly AsyncLocal<Entry?> current = new();
        public DbConnectionScope RequireCurrent() => current.Value is { Alive: true } entry ? entry.Value
            : throw new InvalidOperationException("Explicit original storage scope required.");
        internal IDisposable Enter(DbConnectionScope value) { var next = new Entry(this, current.Value, value); current.Value = next; return next; }
        sealed class Entry(Accessor owner, Entry? prior, DbConnectionScope value) : IDisposable
        {
            internal readonly DbConnectionScope Value = value;
            internal bool Alive = true;
            public void Dispose() { currentOwner(); Alive = false; }
            void currentOwner() => owner.current.Value = prior;
        }
    }
    static DbConnectionSettings Settings(string target)
    {
        var settings = new DbConnectionSettings();
        foreach (var name in Names) settings.Add(name, "Host=localhost;Database=" + target, "System.Data.Postgres");
        return settings;
    }
    static ScopedDbConnectionSettings Routed(Accessor accessor) => new(Settings("bootstrap"), Names, accessor);

    [Fact]
    public async Task SingletonTransactionConstructsWithoutRunAndCapturesOnlyTheExplicitCurrentPrivateTarget()
    {
        var accessor = new Accessor(); var settings = Routed(accessor);
        var transactions = new PostgresEventTransaction(settings, timeProvider: new ReplayFacade());
        var journal = new PostgresCommittedBusinessEventJournal(settings);
        Assert.Throws<InvalidOperationException>(() => transactions.CaptureConnectionString());
        var firstClock = new Clock(new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero));
        var secondClock = new Clock(new(2026, 11, 5, 14, 30, 0, TimeSpan.Zero));
        await using var a = new DbConnectionScope(Guid.NewGuid(), Settings("run_a"), Names, firstClock);
        await using var b = new DbConnectionScope(Guid.NewGuid(), Settings("run_b"), Names, secondClock);
        (string ConnectionString, TimeProvider? BusinessClock) original;
        using (accessor.Enter(a)) original = transactions.CaptureOperationContext();
        using (accessor.Enter(b))
        {
            await Task.Yield();
            Assert.Contains("Database=run_a", original.ConnectionString);
            Assert.Same(firstClock, original.BusinessClock);
            Assert.Same(secondClock, transactions.CaptureOperationContext().BusinessClock);
            Assert.Contains("Database=run_b", transactions.CaptureConnectionString());
        }
        Assert.Throws<InvalidOperationException>(() => transactions.CaptureConnectionString());
        var normal = new PostgresEventTransaction(Settings("ordinary"));
        Assert.Contains("Database=ordinary", normal.CaptureConnectionString());
    }

    [Fact]
    public async Task PhysicalAuditClockPolicyIsPreservedWhileReplayFacadeCapturesTheConcreteOwnerClock()
    {
        var accessor = new Accessor(); var settings = Routed(accessor);
        var actual = new Clock(new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero));
        await using var scope = new DbConnectionScope(Guid.NewGuid(), Settings("original"), Names, actual);
        var replay = new EventSourceActorDbContext(settings, null!, NullLogger<DbProvider>.Instance, timeProvider: new ReplayFacade());
        var audit = new EventSourceActorDbContext(settings, null!, NullLogger<DbProvider>.Instance, timeProvider: TimeProvider.System);
        var replayTransaction = new PostgresEventTransaction(settings, timeProvider: new ReplayFacade());
        var auditTransaction = new PostgresEventTransaction(settings, timeProvider: TimeProvider.System);
        using (accessor.Enter(scope))
        {
            Assert.Same(actual, replay.BusinessClock);
            Assert.Same(actual, replayTransaction.CaptureOperationContext().BusinessClock);
            Assert.Same(TimeProvider.System, audit.BusinessClock);
            Assert.Same(TimeProvider.System, auditTransaction.CaptureOperationContext().BusinessClock);
        }
        Assert.Throws<InvalidOperationException>(() => audit.ConnectionString);
        Assert.Throws<InvalidOperationException>(() => auditTransaction.CaptureConnectionString());
    }

    [Fact]
    public async Task SharedEventContextKeepsEventNamesStreamsAndActualAuditWritersInsideTheirOriginalRun()
    {
        var accessor = new Accessor(); var context = new EventSourceActorDbContext(Routed(accessor), null!, NullLogger<DbProvider>.Instance);
        Assert.Throws<InvalidOperationException>(() => context.ConnectionString);
        await using var a = new DbConnectionScope(Guid.NewGuid(), Settings("run_a"), Names);
        await using var b = new DbConnectionScope(Guid.NewGuid(), Settings("run_b"), Names);
        object firstWriter; Task<long> originalLoad;
        var delayed = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        using (accessor.Enter(a))
        {
            Assert.True(context._eventNameIdCache.TryAdd("same-event", new EventNameIdReadModel(11, "event", "same-event")));
            originalLoad = context._streamIdentities.GetAsync("same-stream", (_, _) => delayed.Task).AsTask();
            firstWriter = context._commandAuditWriter.Value;
        }
        using (accessor.Enter(b))
        {
            Assert.False(context._eventNameIdCache.ContainsKey("same-event"));
            Assert.Equal(22, await context._streamIdentities.GetAsync("same-stream", (_, _) => Task.FromResult(22L)));
            var secondWriter = context._commandAuditWriter.Value;
            Assert.NotSame(firstWriter, secondWriter);
            var target = firstWriter.GetType().GetField("_connectionString", BindingFlags.Instance | BindingFlags.NonPublic)!;
            Assert.Contains("Database=run_a", Assert.IsType<string>(target.GetValue(firstWriter)));
            Assert.Contains("Database=run_b", Assert.IsType<string>(target.GetValue(secondWriter)));
            delayed.SetResult(11); Assert.Equal(11, await originalLoad);
            Assert.Equal(22, await context._streamIdentities.GetAsync("same-stream", (_, _) => throw new InvalidOperationException("Warm cache unexpectedly reloaded")));
        }
        // Application context cleanup cannot dispose a different Run's still-owned writers/caches.
        await ((IAsyncDisposable)context).DisposeAsync();
        using (accessor.Enter(a))
        {
            Assert.Same(firstWriter, context._commandAuditWriter.Value);
            Assert.Equal(11, context._eventNameIdCache["same-event"].EventNameId);
            Assert.Equal(11, await context._streamIdentities.GetAsync("same-stream", (_, _) => throw new InvalidOperationException("Original warm cache unexpectedly reloaded")));
        }
    }

    [Fact]
    public async Task SameStreamPreparationLanesAndDelayedAppendObserversNeverMoveIntoTheSuccessorRun()
    {
        var accessor = new Accessor(); var context = new EventSourceActorDbContext(Routed(accessor), null!, NullLogger<DbProvider>.Instance);
        await using var a = new DbConnectionScope(Guid.NewGuid(), Settings("run_a"), Names);
        await using var b = new DbConnectionScope(Guid.NewGuid(), Settings("run_b"), Names);
        AtomicPreparationLease original; Task<DomainEventCollection> pending;
        var commit = new TaskCompletionSource<EventLogAppendResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var observedA = 0; var observedB = 0;
        using (accessor.Enter(a))
        {
            original = context.AcquireAtomicPreparation("same-stream");
            context.InstallCommittedEventObserver((_, _, _) => observedA++);
            pending = context.CompleteObservedAppendAsync("same-stream", new DomainEventCollection(), commit.Task);
        }
        using (accessor.Enter(b))
        {
            context.InstallCommittedEventObserver((_, _, _) => observedB++);
            var next = context.AcquireAtomicPreparation("same-stream");
            Assert.True(next.Predecessor.IsCompleted);
            context.ReleaseAtomicPreparation("same-stream", original);
            Assert.Single(context._atomicPreparationLanes);
            context.ReleaseAtomicPreparation("same-stream", next); Assert.Empty(context._atomicPreparationLanes);
            commit.SetResult(new EventLogAppendResult([], DateTime.UtcNow)); await pending;
            Assert.Equal(1, observedA); Assert.Equal(0, observedB);
        }
        using (accessor.Enter(a)) Assert.Empty(context._atomicPreparationLanes);
    }
}
