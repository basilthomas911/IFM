using NSubstitute;
using TomasAI.IFM.Application.MarketData.Recovery;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Application.Storage.TradeDb;
using TomasAI.IFM.Domain.Reference.Configuration;
using TomasAI.IFM.Domain.Strategy.Contracts.Shared.Configuration;
using TomasAI.IFM.Domain.Trade.Futures.Position.Recovery;
using TomasAI.IFM.Framework.Caching;
using Xunit;

namespace TomasAI.IFM.Application.Storage.IntegrationTests.Conventions;

public sealed class OwnershipCoordinationTests
{
    [Fact]
    public void Contexts_supply_persistence_and_domain_repository_supplies_recovery_coordination()
    {
        Assert.DoesNotContain(typeof(TradeDbContext).GetInterfaces(), type => type == typeof(IPositionEndOfDayRecoveryStore));
        Assert.True(typeof(IPositionEndOfDayRecoveryStore).IsAssignableFrom(typeof(PositionEndOfDayRecoveryRepository)));
        Assert.True(typeof(IOpenPositionEndOfDayStore).IsAssignableFrom(typeof(PositionEndOfDayRecoveryRepository)));
        var root = Path.Combine(DbContextConventionSource.RepositoryRoot, "TomasAI.IFM.Application.Storage");
        foreach (var path in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            var source = File.ReadAllText(path);
            Assert.DoesNotContain("ReadCacheInvalidation.", source);
            Assert.DoesNotContain("TradeSelectionContracts.ValidatePipelinePolicy", source);
        }
    }

    [Theory]
    [InlineData(0, 5)]
    [InlineData(1, 10)]
    [InlineData(7, 640)]
    [InlineData(8, 900)]
    [InlineData(100, 900)]
    public async Task Recovery_owner_selects_retry_time_and_database_only_persists_that_time(int attempts, int seconds)
    {
        var database = Substitute.For<ITradeDbContext>();
        var owner = new PositionEndOfDayRecoveryRepository(database);
        var now = new DateTimeOffset(2026, 12, 6, 16, 0, 0, TimeSpan.Zero);
        var job = new PositionEndOfDayJob(default, new(2026, 12, 4), now.UtcDateTime, Guid.NewGuid(), attempts);
        await owner.FinishAsync(job, now, "retained failure evidence", default);
        await database.Received(1).FinishEodRecoveryAsync(job, now, now.AddSeconds(seconds), "Pending", "retained failure evidence", default);
    }

    [Fact]
    public async Task Publication_rejects_missing_construction_policy_before_any_publication_write()
    {
        var database = Substitute.For<IConfigurationDbContext>();
        var id = Guid.NewGuid();
        await Assert.ThrowsAsync<InvalidOperationException>(() => database.PublishQualifiedAsync(
            StrategyParameterSetKind.OrderComposition, id, 1, DateTime.UtcNow));
        await database.DidNotReceive().PublishAsync(Arg.Any<StrategyParameterSetKind>(), Arg.Any<Guid>(),
            Arg.Any<int>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Publication_failure_does_not_invalidate_application_cache()
    {
        var database = Substitute.For<IConfigurationDbContext>();
        var before = ReadCacheInvalidation.Configuration;
        database.PublishAsync(Arg.Any<StrategyParameterSetKind>(), Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("Injected publication rollback")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => database.PublishQualifiedAsync(
            StrategyParameterSetKind.RegimeDiscovery, Guid.NewGuid(), 1, DateTime.UtcNow));
        Assert.Equal(before, ReadCacheInvalidation.Configuration);
    }

    [Fact]
    public async Task Publication_notifies_application_cache_only_after_persistence_completes()
    {
        var database = Substitute.For<IConfigurationDbContext>();
        var commit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        database.PublishAsync(Arg.Any<StrategyParameterSetKind>(), Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(commit.Task);
        var before = ReadCacheInvalidation.Configuration;
        var publication = database.PublishQualifiedAsync(StrategyParameterSetKind.RegimeDiscovery, Guid.NewGuid(), 1, DateTime.UtcNow);
        Assert.Equal(before, ReadCacheInvalidation.Configuration);
        commit.SetResult();
        await publication;
        Assert.Equal(before + 1, ReadCacheInvalidation.Configuration);
    }
}
