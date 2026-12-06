using Cassandra;
using Cassandra.Serialization;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.Storage.TradeTickQuoteDb;
using TomasAI.IFM.Application.Storage.TradeTickQuoteDb.Schema;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Framework.Storage.ScyllaDb;
using TomasAI.IFM.IntegrationTesting;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Storage.Migrations.RawTrades;
using Xunit;

namespace TomasAI.IFM.Application.Storage.IntegrationTests.TradeTickQuoteDb;

public sealed class RawTradeSchemaMigrationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Offline_copy_preserves_original_bytes_and_rejects_conflicting_target_history(bool conflict)
    {
        await using var infrastructure = new IsolatedIntegrationInfrastructure("rawnamemigration");
        await infrastructure.StartAsync();
        var settings = new DbConnectionSettings().Add(TradeTickQuoteDbContext.TradeTickQuoteDbConnection,
            infrastructure.CqlConnectionString, "System.Data.ScyllaDb");
        await new TradeTickQuoteSchemaDb(settings, NullLogger<DbProvider>.Instance).CreateAllAsync();
        using var cluster = Cluster.Builder().AddContactPoint("localhost").WithPort(infrastructure.CqlPort)
            .WithTypeSerializers(new TypeSerializerDefinitions().Define(new MigrationTradeUdtSerializer())).Build();
        using var session = await cluster.ConnectAsync(infrastructure.CqlKeyspace);
        static string Legacy(string sql) => sql.Replace("tick_trade_item", "tick_trade_item_v1", StringComparison.Ordinal)
            .Replace("tick_trade_batch_manifest", "tick_trade_batch_manifest_v1", StringComparison.Ordinal)
            .Replace("tick_trade_batch_data", "tick_trade_batch_data_v1", StringComparison.Ordinal);
        foreach (var sql in new[] { TradeTickQuoteSchemaSql.CreateTradeBatchItem, TradeTickQuoteSchemaSql.CreateTradeBatchManifest,
            TradeTickQuoteSchemaSql.CreateTradeBatchChunks })
            using (await session.ExecuteAsync(new SimpleStatement(Legacy(sql)))) { }

        var date = new LocalDate(2026, 11, 23);
        var at = new DateTime(2026, 11, 23, 15, 0, 0, DateTimeKind.Utc);
        var nanos = checked((at.Ticks - DateTime.UnixEpoch.Ticks) * 100 + 7);
        var second = nanos / 1_000_000_000;
        var batch = Guid.NewGuid(); var epoch = Guid.NewGuid(); var chunk = Guid.NewGuid();
        var hash = Enumerable.Repeat((byte)17, 32).ToArray();
        var row = new TradeStorageRecord(new(1, nanos, nanos + 9, 4, 6_000_250_000_000L, 6000.25m,
            2, (byte)'T', (byte)'B', 8), 3, at.Ticks, Guid.NewGuid(), Guid.NewGuid(), 9, "source", "original", at.Ticks, 1);
        using var encoded = TickTradeBufferEncoder.EncodePooled(new([row], 1));
        var insertManifest = await session.PrepareAsync(Legacy(TradeTickQuoteDbSql.TradeBatchInsertManifest));
        using (await session.ExecuteAsync(insertManifest.Bind((sbyte)1, "ES-migrate", date, batch, hash, 1,
            "GLBX.MDP3", date, 1, 42L, epoch))) { }
        var insertChunk = await session.PrepareAsync(Legacy(TradeTickQuoteDbSql.TradeBatchInsertChunk));
        using (await session.ExecuteAsync(insertChunk.Bind((sbyte)1, "ES-migrate", date, checked((int)(second / 3600)), second,
            chunk, batch, 0, hash, 1, nanos, nanos, "GLBX.MDP3", date, 1, 42L, epoch, encoded.Buffer))) { }
        await Assert.ThrowsAsync<InvalidOperationException>(() => RawTradeSchemaMigration.CopyAsync(session, false));
        if (conflict)
        {
            var targetInsert = await session.PrepareAsync(TradeTickQuoteDbSql.TradeBatchInsertManifest);
            using (await session.ExecuteAsync(targetInsert.Bind((sbyte)1, "ES-migrate", date, batch, new byte[32], 1,
                "GLBX.MDP3", date, 1, 42L, epoch))) { }
            await Assert.ThrowsAsync<InvalidDataException>(() => RawTradeSchemaMigration.CopyAsync(session, true));
        }
        else
        {
            Assert.Equal(new(1, 1), await RawTradeSchemaMigration.CopyAsync(session, true));
            Assert.Equal(new(1, 1), await RawTradeSchemaMigration.CopyAsync(session, true));
            using var readerCluster = Cluster.Builder().AddContactPoint("localhost").WithPort(infrastructure.CqlPort)
                .WithTypeSerializers(new TypeSerializerDefinitions().Define(new ScyllaRawTradeUdtSerializer())).Build();
            using var restarted = await readerCluster.ConnectAsync(infrastructure.CqlKeyspace);
            var store = await TradeBatchScyllaStore.PrepareAsync(restarted);
            Assert.Equal(row, Assert.Single(await store.ReadAsync(AssetTypeId.Futures, "ES-migrate", new(2026, 11, 23), nanos, nanos + 1)));
        }
        using var retained = await session.ExecuteAsync(new SimpleStatement("SELECT content_hash FROM tick_trade_batch_manifest_v1;"));
        Assert.Equal(hash, Assert.Single(retained).GetValue<byte[]>(0));
        using var originals = await session.ExecuteAsync(new SimpleStatement("SELECT trade_data FROM tick_trade_batch_data_v1;"));
        Assert.Equal(row, TickTradeBufferEncoder.DecodeItem(Assert.Single(Assert.Single(originals).GetValue<IEnumerable<byte[]>>(0))));
    }
}
