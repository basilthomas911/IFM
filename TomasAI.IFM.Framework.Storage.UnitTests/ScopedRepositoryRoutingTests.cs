using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Framework.Caching;
using TomasAI.IFM.Framework.Storage.Postgres;
using Npgsql;
using Xunit;

namespace TomasAI.IFM.Framework.Storage.UnitTests;

[Collection("PostgreSQL credential environment")]
public sealed class ScopedRepositoryRoutingTests
{
    static readonly string[] Names = ["financial"];
    sealed class Accessor : IDbConnectionScopeAccessor
    {
        readonly AsyncLocal<Scope?> current = new();
        public DbConnectionScope RequireCurrent() => current.Value is { Alive: true } scope ? scope.Value
            : throw new InvalidOperationException("Explicit original storage scope required.");
        public IDisposable Enter(DbConnectionScope value) { var scope = new Scope(this, current.Value, value); current.Value = scope; return scope; }
        sealed class Scope(Accessor owner, Scope? prior, DbConnectionScope value) : IDisposable
        {
            internal readonly DbConnectionScope Value = value;
            internal bool Alive = true;
            public void Dispose() { owner.current.Value = prior; Alive = false; }
        }
    }
    sealed class Repository(IDbConnectionSetting setting) : ObjectDataRepository<Repository>(setting, NullLogger<DbProvider>.Instance)
    {
        public override IObjectRepository Database => this;
        protected override IObjectRepositoryTransaction<Repository> CreateRepositoryTransaction() => new Transaction();
        internal sealed class Transaction : IObjectRepositoryTransaction<Repository>
        {
            Repository repository = null!;
            internal string Connection = string.Empty;
            public IObjectRepositoryTransaction<Repository> BeginTransaction(ObjectDataRepository<Repository> db)
            { repository = (Repository)db; Connection = db.ConnectionString; return this; }
            public object CreateCommand() => this;
            public void Commit() => repository.SetTransactionCompleted(this);
            public void Rollback() => repository.SetTransactionCompleted(this);
        }
    }
    static DbConnectionSettings Settings(string target) => (DbConnectionSettings)new DbConnectionSettings()
        .Add(Names[0], "Host=localhost;Database=" + target, "System.Data.Postgres");
    static ScopedDbConnectionSettings Routed(Accessor accessor) => new(Settings("bootstrap"), Names, accessor);

    [Fact]
    public async Task ConstructionNeedsNoRunAndCapturedQueriesKeepTheirOriginalTargetAfterOuterScopeExpires()
    {
        var accessor = new Accessor(); var settings = Routed(accessor); var repository = new Repository(settings[Names[0]]);
        await using var first = new DbConnectionScope(Guid.NewGuid(), Settings("first"), Names);
        await using var second = new DbConnectionScope(Guid.NewGuid(), Settings("second"), Names);
        Assert.Throws<InvalidOperationException>(() => repository.ConnectionString);
        IObjectRepositoryContext a;
        using (accessor.Enter(first)) a = repository.Use("first", "select 1");
        Assert.Throws<InvalidOperationException>(() => repository.ConnectionString);
        Assert.Contains("Database=first", a.Repository.ConnectionString);
        using (accessor.Enter(second))
        {
            var b = repository.Use("second", "select 1");
            await Task.Yield();
            Assert.Contains("Database=first", a.Repository.ConnectionString);
            Assert.Contains("Database=second", b.Repository.ConnectionString);
            Assert.NotSame(a.Repository, b.Repository);
        }
        await first.DisposeAsync();
        Assert.Throws<ObjectDisposedException>(() => a.Repository.ConnectionString);
    }

    [Fact]
    public async Task QueuesCannotCombineDifferentRunsAndValidationDoesNotReuseFirstRunIdentity()
    {
        var accessor = new Accessor(); var repository = new Repository(Routed(accessor)[Names[0]]);
        var provider = new ObjectDataDbProvider(repository, NullLogger<DbProvider>.Instance);
        await using var first = new DbConnectionScope(Guid.NewGuid(), Settings("first"), Names);
        await using var second = new DbConnectionScope(Guid.NewGuid(), Settings("second"), Names);
        object a, b;
        using (accessor.Enter(first))
        {
            a = repository.Use("first", "select 1").QueueCommand();
            Assert.Contains("Database=first", provider.CreateQueuedCommandsContext(new[] { a }).Repository.ConnectionString);
        }
        using (accessor.Enter(second))
        {
            b = repository.Use("second", "select 1").QueueCommand();
            Assert.Contains("Database=second", provider.CreateQueuedCommandsContext(new[] { b }).Repository.ConnectionString);
            Assert.Throws<ArgumentException>(() => provider.CreateQueuedCommandsContext(new[] { a, b }));
            Assert.Throws<ArgumentException>(() => provider.CreateQueuedCommandsContext(new[] { a }));
        }
        using (accessor.Enter(first)) Assert.Contains("Database=first", provider.CreateQueuedCommandsContext(new[] { a }).Repository.ConnectionString);
    }

    [Fact]
    public async Task TransactionsAndCapturedQueryTransactionStateStayWithOriginalRunAcrossConcurrentOwners()
    {
        var accessor = new Accessor(); var repository = new Repository(Routed(accessor)[Names[0]]);
        await using var first = new DbConnectionScope(Guid.NewGuid(), Settings("first"), Names);
        await using var second = new DbConnectionScope(Guid.NewGuid(), Settings("second"), Names);
        Repository.Transaction a, b; IObjectRepositoryContext captured;
        using (accessor.Enter(first))
        { a = Assert.IsType<Repository.Transaction>(repository.BeginTransaction()); captured = repository.Use("first", "select 1"); }
        Assert.Same(a, captured.Repository.InTransaction());
        using (accessor.Enter(second))
        {
            Assert.Null(repository.InTransaction());
            b = Assert.IsType<Repository.Transaction>(repository.BeginTransaction());
            Assert.Same(b, repository.InTransaction()); Assert.Same(a, captured.Repository.InTransaction());
            a.Commit(); // The original transaction completes after its caller scope expired and another Run is active.
            Assert.Null(captured.Repository.InTransaction()); Assert.Same(b, repository.InTransaction());
            b.Rollback(); Assert.Null(repository.InTransaction());
        }
        Assert.Contains("Database=first", a.Connection); Assert.Contains("Database=second", b.Connection);
    }

    [Fact]
    public async Task ScopeCleanupRetainsAnActiveOriginalTransactionUntilItsActualOwnerCompletes()
    {
        var accessor = new Accessor(); var repository = new Repository(Routed(accessor)[Names[0]]);
        await using var first = new DbConnectionScope(Guid.NewGuid(), Settings("first"), Names);
        Repository.Transaction original;
        using (accessor.Enter(first)) original = Assert.IsType<Repository.Transaction>(repository.BeginTransaction());
        await Assert.ThrowsAsync<AggregateException>(() => first.DisposeAsync().AsTask());
        original.Commit();
        await first.DisposeAsync();
    }

    [Fact]
    public async Task ScopeCopiesTargetsAndRefusesMissingOrChangedProviderWithoutFallback()
    {
        var accessor = new Accessor(); var source = Settings("first");
        await using var first = new DbConnectionScope(Guid.NewGuid(), source, Names);
        Assert.Throws<NotSupportedException>(() => first.Settings.Add("other", "Host=localhost;Database=other", "System.Data.Postgres"));
        Assert.Throws<NotSupportedException>(() => Routed(accessor).Add("other", "value", "provider"));
        var wrong = new DbConnectionSettings().Add(Names[0], "Data Source=wrong", "System.Data.SqlServer");
        await using var second = new DbConnectionScope(Guid.NewGuid(), wrong, Names);
        using (accessor.Enter(second)) Assert.Throws<System.IO.InvalidDataException>(() => Routed(accessor)[Names[0]].ConnectionString);
        Assert.Throws<System.IO.InvalidDataException>(() => new DbConnectionScope(Guid.NewGuid(), new DbConnectionSettings(), Names));
    }

    [Fact]
    public void NormalStaticRepositoriesKeepTheirConnectionAndTransactionBehavior()
    {
        var repository = new Repository(Settings("ordinary")[Names[0]]);
        Assert.Contains("Database=ordinary", repository.ConnectionString);
        var transaction = Assert.IsType<Repository.Transaction>(repository.BeginTransaction());
        Assert.Same(transaction, repository.InTransaction()); transaction.Commit(); Assert.Null(repository.InTransaction());
        Assert.Contains("Database=ordinary", repository.Use("ordinary", "select 1").Repository.ConnectionString);
    }

    [Fact]
    public async Task AsyncCacheCleanupJoinsLoadsEvenAfterTheirGenerationWasCleared()
    {
        var cache = new BoundedAsyncCache<string, long>();
        var original = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = cache.GetAsync("original", (_, _) => original.Task).AsTask();
        cache.Clear();
        var cleanup = cache.DisposeAsync().AsTask();
        try { Assert.False(cleanup.IsCompleted); }
        finally { original.TrySetResult(7); }
        Assert.Equal(7, await pending); await cleanup;
        Assert.Throws<ObjectDisposedException>(() => cache.GetAsync("later", (_, _) => Task.FromResult(8L)));
    }

    [Fact]
    public async Task ProviderRetiresOnlyOwnedPrivateDatabaseKeysAndKeepsIdentifierGroupPool()
    {
        var previousDotNet = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT");
        var previousAspNet = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
        var previousKey = Environment.GetEnvironmentVariable("POSTGRES_TEST_KEY");
        var privateTarget = "Host=localhost;Database=private_scope_" + Guid.NewGuid().ToString("N");
        var groupTarget = "Host=localhost;Database=identifier_group_" + Guid.NewGuid().ToString("N");
        try
        {
            Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", "Test");
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", null);
            Environment.SetEnvironmentVariable("POSTGRES_TEST_KEY", "{\"userid\":\"component-user\",\"password\":\"component-password\"}");
            var provider = new PostgresObjectDataRepositoryConnection();
            using (provider.As<NpgsqlConnection>(privateTarget)) { }
            using (provider.As<NpgsqlConnection>(privateTarget + ";Command Timeout=37")) { }
            using (provider.As<NpgsqlConnection>(groupTarget)) { }
            var before = PostgresObjectDataRepositoryConnection.CachedDataSourceCount;
            Assert.Equal(2, await PostgresObjectDataRepositoryConnection.RetireDatabaseDataSourcesAsync(privateTarget));
            Assert.Equal(before - 2, PostgresObjectDataRepositoryConnection.CachedDataSourceCount);
            using (provider.As<NpgsqlConnection>(groupTarget)) { }
            Assert.Equal(before - 2, PostgresObjectDataRepositoryConnection.CachedDataSourceCount);
            Assert.Equal(0, await PostgresObjectDataRepositoryConnection.RetireDatabaseDataSourcesAsync(privateTarget));
        }
        finally
        {
            try
            {
                await PostgresObjectDataRepositoryConnection.RetireDatabaseDataSourcesAsync(privateTarget);
                await PostgresObjectDataRepositoryConnection.RetireDatabaseDataSourcesAsync(groupTarget);
            }
            finally
            {
                Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", previousDotNet);
                Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", previousAspNet);
                Environment.SetEnvironmentVariable("POSTGRES_TEST_KEY", previousKey);
            }
        }
    }
}
