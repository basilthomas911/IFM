using ISequenceIdDbContext = TomasAI.IFM.Shared.Identity.ISequenceIdDbContext;
using TomasAI.IFM.Shared.Identity;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using FluentAssertions;
using NSubstitute;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Storage.SequenceIdDb;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Framework.SequenceId.Postgres;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Domain.Portfolio.Identity;

namespace TomasAI.IFM.Application.Storage.IntegrationTests.SequenceIdDb;

public class SequenceIdFixture : IDisposable
{

    public SequenceIdFixture()
    {
        var dbConn = new DbConnectionSettings()
             .Add("SequenceIdDbConnection", LegacyStorageFixtureIsolation.Postgres("ifm_storage_legacy_sequence_contract"), "System.Data.Postgres");
        var diContainer = new Dictionary<Type, SequenceIdDbContext>();
        var dbResolver = new DbContextResolver(repoType => diContainer[repoType]);
        var logger = Substitute.For<ILogger<DbProvider>>();
        logger.When(_ => { }).Do(_ => { });
        DbFactory = new DbContextFactory(dbResolver);
        var dbCache = new DbCache();
        diContainer.Add(typeof(IObjectRepository<SequenceIdDbContext>), new SequenceIdDbContext(dbConn, DbFactory, logger));
        Db = DbFactory.SequenceIdDb as SequenceIdDbContext;
        SequenceIdDatabaseInitializer.EnsureInitialized(new TomasAI.IFM.Application.Storage.SequenceIdDb.Schema.SequenceIdSchemaDb(dbConn, logger));
        SequenceIdGenerator = new PostgresSequenceIdGenerator(Db);
    }
    public SequenceIdDbContext Db { get; }

    public IDbContextFactory DbFactory { get; }
    public ISequenceIdGenerator SequenceIdGenerator { get; }

    public void Dispose()
    {
    }
}

public class SequenceIdDbTests : IClassFixture<SequenceIdFixture>
{
    readonly SequenceIdFixture _testFixture;

    public SequenceIdDbTests(SequenceIdFixture testFixture)
    {
        _testFixture = testFixture;
    }

    [Fact]
    public async Task PrewarmedLanePoolsAndLegacyWritersUseDisjointRealPostgresReservations()
    {
        using var generator = new PostgresSequenceIdGenerator(_testFixture.Db);
        var facade = new global::TomasAI.IFM.Application.Identity.SequenceIdApi(generator);
        var options = new SequenceIdPoolOptions(2, 100);
        var opening = facade.GetOrCreatePool("isolated/open", SequenceName.Trade_OrderId, options);
        var closing = facade.GetOrCreatePool("isolated/close", SequenceName.Trade_OrderId, options);
        await opening.ReplenishAsync();
        await closing.ReplenishAsync();
        var ids = new List<long>();
        for (var index = 0; index < 200; index++)
        {
            Assert.True(opening.TryGetNext(out var openId));
            Assert.True(closing.TryGetNext(out var closeId));
            ids.Add(openId);
            ids.Add(closeId);
            ids.Add(await generator.GetSequenceIdAsync(SequenceName.Trade_OrderId));
        }
        Assert.False(opening.TryGetNext(out _));
        Assert.False(closing.TryGetNext(out _));
        Assert.Equal(600, ids.Distinct().Count());
        await opening.ReplenishAsync();
        Assert.True(opening.TryGetNext(out var replenished));
        Assert.DoesNotContain(replenished, ids);
        Assert.Equal(0, closing.Available);
    }

    [Fact]
    public async Task GetNextSequenceId_Ok()
    {
        var db = _testFixture.DbFactory.SequenceIdDb as ISequenceIdDbContext;
        var sequenceId = await db.GetNextSequenceIdAsync(SequenceName.FuturesTickData_TickId);
        var nextSequenceId = await db.GetNextSequenceIdAsync(SequenceName.FuturesTickData_TickId);
        nextSequenceId.Should().Be(sequenceId + 100);
    }

    [Fact]
    public async Task GetCurrentSequenceId_Ok()
    {
        var db = _testFixture.DbFactory.SequenceIdDb as ISequenceIdDbContext;
        var curSequenceId = await _testFixture.SequenceIdGenerator.GetSequenceIdAsync(SequenceName.FuturesTickData_TickId);
        var nextSequenceId = await _testFixture.SequenceIdGenerator.GetSequenceIdAsync(SequenceName.FuturesTickData_TickId);
        nextSequenceId.Should().Be(curSequenceId + 1);
    }

    [Fact]
    public async Task MultipleGeneratorInstancesReserveDisjointPostgresRanges()
    {
        var firstGenerator = new PostgresSequenceIdGenerator(_testFixture.Db);
        var secondGenerator = new PostgresSequenceIdGenerator(_testFixture.Db);
        var sequenceName = SequenceName.FuturesIntraDay_SequenceId;

        var first = Enumerable.Range(0, 250)
            .Select(async _ => await firstGenerator.GetSequenceIdAsync(sequenceName));
        var second = Enumerable.Range(0, 250)
            .Select(async _ => await secondGenerator.GetSequenceIdAsync(sequenceName));
        var sequenceIds = await Task.WhenAll(first.Concat(second));

        sequenceIds.Should().OnlyHaveUniqueItems();
        (await firstGenerator.GetHighWatermarkAsync(sequenceName))
            .Should().BeGreaterThanOrEqualTo(sequenceIds.Max());
    }

    [Fact]
    [Trait("Gate", "PF-02")]
    [Trait("Category", "Portfolio")]
    public async Task PortfolioBusinessIdsUseTheirAuthoritativePostgresSequences()
    {
        var allocator = new PortfolioBusinessIdAllocator(new global::TomasAI.IFM.Application.Identity.SequenceIdApi(_testFixture.SequenceIdGenerator));

        var portfolioId = await allocator.AllocatePortfolioIdAsync();
        var fundId = await allocator.AllocateFundIdAsync();
        var orderId = await allocator.AllocateOrderIdAsync();
        var tradeId = await allocator.AllocateTradeIdAsync();

        portfolioId.Id.Should().BePositive();
        fundId.Should().BePositive();
        orderId.Should().BePositive();
        tradeId.Should().BePositive();
    }
}
