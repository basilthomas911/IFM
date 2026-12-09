using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.EventSourcing.Projections.MarketData;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb.CommandAudit;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.EventSourceDb.Schema;
using TomasAI.IFM.Application.Storage.MarketDataDb;
using TomasAI.IFM.Application.Storage.MarketDataDb.Schema;
using TomasAI.IFM.Domain.MarketData.Analytics.RegimeDiscovery;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;
using TomasAI.IFM.Shared.Storage;

namespace TomasAI.IFM.Domain.Application.UnitTests;

public sealed class EsDailyIndicatorProjectionPersistenceTests
{
    sealed class IsolatedPostgresFactAttribute : FactAttribute
    {
        public IsolatedPostgresFactAttribute()
        { if (Environment.GetEnvironmentVariable("IFM_POSTGRES_EVENTSOURCE_TEST_CONNECTION") is not { Length: > 0 }) Skip = "Requires a fresh restricted Backtesting PostgreSQL projection fixture."; }
    }

    sealed class Fixture : IDisposable
    {
        internal readonly GenerateFuturesItiSignalCommand Original;
        internal readonly IEventSourceActorDbContext Source;
        internal readonly FuturesAtrSignalReadModel Atr;
        internal readonly FuturesAtrSignalGeneratedEvent AtrFact;
        internal readonly EsDailyIndicatorReceiptReader Reader;
        internal Fixture()
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
                "genuine-es-20261104-projection-publication-mismatch-v1.json")));
            var data = document.RootElement; var wal = Convert.FromBase64String(data.GetProperty("OriginalFirstWalRecordBase64").GetString()!);
            Assert.Equal(data.GetProperty("OriginalFirstWalRecordSha256").GetString(), Sha(wal));
            Original = EsDailyPreservedRunReceiptTests.Decode(wal);
            Source = DispatchProxy.Create<IEventSourceActorDbContext, EsDailyIndicatorReceiptReaderTests.ReceiptProxy>();
            var proxy = (EsDailyIndicatorReceiptReaderTests.ReceiptProxy)(object)Source;
            FuturesAtrSignalGeneratedEvent? atr = null;
            foreach (var row in data.GetProperty("Events").EnumerateArray())
            {
                var payload = Convert.FromBase64String(row.GetProperty("EventPayloadBase64").GetString()!);
                Assert.Equal(row.GetProperty("EventPayloadSha256").GetString(), Sha(payload));
                var stored = new EventStreamReadModel { EventVersion = row.GetProperty("EventVersion").GetInt64(),
                    StreamVersion = row.GetProperty("StreamVersion").GetInt64(), EventTypeName = row.GetProperty("EventTypeName").GetString()!, EventData = payload };
                var head = row.GetProperty("StreamHead").GetInt64();
                proxy.Windows[row.GetProperty("EventStream").GetString()!] = new(head,
                    [new(head, AggregateCheckpointRowKind.SourceEvent, stored.StreamVersion, stored)]);
                if (stored.ToDomainEvent() is FuturesAtrSignalGeneratedEvent fact) atr = fact;
            }
            AtrFact = atr!; Assert.NotNull(AtrFact); Atr = AtrFact.FuturesAtrSignal;
            var audit = data.GetProperty("Audit"); var bytes = Convert.FromBase64String(audit.GetProperty("PayloadBase64").GetString()!);
            var hash = Convert.FromHexString(audit.GetProperty("Sha256").GetString()!); Assert.Equal(hash, SHA256.HashData(bytes));
            var command = audit.GetProperty("CommandId").GetGuid();
            proxy.Audits[command] = new(command, audit.GetProperty("StreamId").GetString()!,
                Enum.Parse<BoundedContextName>(audit.GetProperty("ActorName").GetString()!), audit.GetProperty("CommandName").GetString()!,
                DateTime.Parse(audit.GetProperty("CommandTimestamp").GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                audit.GetProperty("CommandData").GetString()!, bytes, audit.GetProperty("Format").GetInt16(), audit.GetProperty("Version").GetInt32(), hash, null);
            Reader = new(Source);
        }
        public void Dispose() => Reader.Dispose();
    }

    [Fact]
    public void InternalProjectionBindersRequireExplicitPublicationMetadataAtEveryCallSite()
    {
        foreach (var name in new[] { "InsertFuturesAtrSignal", "InsertFuturesAdxSignal" })
        {
            var type = typeof(MarketDataDbContext).Assembly.GetType("TomasAI.IFM.Application.Storage.MarketDataDb." + name)!;
            var parameter = Assert.Single(type.GetConstructors().SelectMany(constructor => constructor.GetParameters()),
                parameter => parameter.Name == "calculatedAt");
            Assert.False(parameter.IsOptional); Assert.False(parameter.HasDefaultValue);
        }
    }

    [IsolatedPostgresFact, Trait("Category", "SelfContained")]
    public async Task ActualAcceptedMarketSignalTransactionPreservesPublicationAndRollsBackSourceAndProjectionTogether()
    {
        using var fixture = new Fixture(); var (market, connection) = await CreateAsync(); await using var database = connection;
        var settings = new DbConnectionSettings().Add(EventSourceActorDbContext.EventSourceActorDbConnection,
            Environment.GetEnvironmentVariable("IFM_POSTGRES_EVENTSOURCE_TEST_CONNECTION")!, "System.Data.Postgres");
        await new EventSourceSchemaDb(settings, NullLogger<DbProvider>.Instance).CreateAllAsync();
        var owner = new PostgresEventTransaction(settings);
        var published = DateTimeOffset.Parse("2026-11-03T23:05:01.1234567Z");
        var atr = fixture.Atr with { Metadata = fixture.Atr.Metadata! with { CalculatedAtUtc = published } };
        var fact = fixture.AtrFact with { CommandId = Guid.NewGuid(), FuturesAtrSignal = atr };
        var stream = new ActorSubject(ActorType.Command, GenerateFuturesAtrSignalCommand.Actor, GenerateFuturesAtrSignalCommand.Verb, fact.EntityId.Format()).StreamId;
        var adx = new FuturesAdxSignalReadModel(atr.ContractId, atr.ValueDate, TimeFrameType.OneMinute, 14, atr.Timestamp,
            atr.FuturesPrice, 30, 10, 25, atr.ATR, atr.ATRStrength) { IsWarm = true, Metadata = atr.Metadata with
                { SignalKey = new(atr.Metadata.MarketSeriesIdentity, MarketAnalyticsSignalKind.Adx, TimeFrameType.OneMinute, "adx-14-wilder-v1") } };
        var adxId = new FuturesAdxSignalEntityId(adx.ContractId, adx.ValueDate, TimeFrameType.OneMinute, 14);
        var adxFact = new FuturesAdxSignalGeneratedEvent { Id = Guid.NewGuid(), CommandId = Guid.NewGuid(), EntityId = adxId,
            Subject = new(ActorType.Event, FuturesAdxSignalGeneratedEvent.Actor, FuturesAdxSignalGeneratedEvent.Verb, adxId.Format()),
            FuturesAdxSignal = adx, CreatedOn = published.UtcDateTime, CreatedBy = "Isolated transactional projection regression" };
        var adxStream = new ActorSubject(ActorType.Command, GenerateFuturesAdxSignalCommand.Actor, GenerateFuturesAdxSignalCommand.Verb, adxId.Format()).StreamId;
        await owner.ExecuteOnceAsync(async (transaction, token) =>
        {
            await transaction.AppendAsync(new(stream, fact.CommandId, fact, 0), token);
            Assert.True(await AcceptedMarketSignalProjection.TryProjectAsync(transaction, fact, token));
            await transaction.AppendAsync(new(adxStream, adxFact.CommandId, adxFact, 0), token);
            Assert.True(await AcceptedMarketSignalProjection.TryProjectAsync(transaction, adxFact, token));
            return true;
        });
        Assert.Equal(published.UtcTicks, (await market.GetLastFuturesAtrSignalAsync(atr.ContractId, atr.ValueDate, TimeFrameType.FiveMinutes, 14))!.Metadata!.CalculatedAtUtc.UtcTicks);
        Assert.Equal(published.UtcTicks, (await market.GetLastFuturesAdxSignalAsync(adx.ContractId, adx.ValueDate, TimeFrameType.OneMinute, 14))!.Metadata!.CalculatedAtUtc.UtcTicks);
        EventSourceActorDbContext? sourceDb = null;
        var sourceFactory = new DbContextFactory(new DbContextResolver(_ => sourceDb!));
        sourceDb = new(settings, sourceFactory, NullLogger<DbProvider>.Instance);
        var sourceWindow = await sourceDb.ReadAggregateCheckpointWindowAsync(stream, stream + ".ProjectionClockRegression", default,
            maximumCheckpointRevision: 0, replayAfter: 0);
        Assert.Equal(1, sourceWindow.Head);
        var storedFact = Assert.IsType<FuturesAtrSignalGeneratedEvent>(Assert.Single(sourceWindow.Rows, row => row.Event is not null).Event!.ToDomainEvent());
        Assert.Equal(published.UtcTicks, storedFact.FuturesAtrSignal.Metadata!.CalculatedAtUtc.UtcTicks);
        var failed = fact with { CommandId = Guid.NewGuid(), FuturesAtrSignal = atr with { Metadata = atr.Metadata with { CalculatedAtUtc = published.AddTicks(11) } } };
        var failedAdx = adxFact with { CommandId = Guid.NewGuid(), FuturesAdxSignal = adx with { Metadata = adx.Metadata with { CalculatedAtUtc = published.AddTicks(11) } } };
        var failure = await Assert.ThrowsAsync<PostgresException>(() => owner.ExecuteOnceAsync(async (transaction, token) =>
        {
            await transaction.AppendAsync(new(stream, failed.CommandId, failed, 1), token);
            Assert.True(await AcceptedMarketSignalProjection.TryProjectAsync(transaction, failed, token));
            await transaction.AppendAsync(new(adxStream, failedAdx.CommandId, failedAdx, 1), token);
            Assert.True(await AcceptedMarketSignalProjection.TryProjectAsync(transaction, failedAdx, token));
            await transaction.ExecuteAsync("SELECT 1/0;", [], token);
            return true;
        }));
        Assert.Equal("22012", failure.SqlState);
        Assert.Equal(published.UtcTicks, (await market.GetLastFuturesAtrSignalAsync(atr.ContractId, atr.ValueDate, TimeFrameType.FiveMinutes, 14))!.Metadata!.CalculatedAtUtc.UtcTicks);
        Assert.Equal(published.UtcTicks, (await market.GetLastFuturesAdxSignalAsync(adx.ContractId, adx.ValueDate, TimeFrameType.OneMinute, 14))!.Metadata!.CalculatedAtUtc.UtcTicks);
        await using var verify = new NpgsqlCommand("SELECT (SELECT count(*) FROM event_log WHERE commandid=$1 OR commandid=$2), (SELECT currentversion FROM event_stream_id WHERE eventstream=$3), (SELECT currentversion FROM event_stream_id WHERE eventstream=$4);", database);
        verify.Parameters.Add(new() { Value = failed.CommandId }); verify.Parameters.Add(new() { Value = failedAdx.CommandId });
        verify.Parameters.Add(new() { Value = stream }); verify.Parameters.Add(new() { Value = adxStream });
        await using var reader = await verify.ExecuteReaderAsync(); Assert.True(await reader.ReadAsync());
        Assert.Equal(0, reader.GetInt64(0)); Assert.Equal(1, reader.GetInt64(1)); Assert.Equal(1, reader.GetInt64(2));
    }

    [Fact]
    public async Task OriginalGenuineFrozenInputWithLostProjectionPublicationRemainsRejected()
    {
        using var fixture = new Fixture();
        Assert.Equal(DateTime.Parse("2026-11-03T23:04:00Z", null, DateTimeStyles.AdjustToUniversal), fixture.Original.DailyAtr!.CalculatedAtUtc);
        Assert.Equal(DateTimeOffset.Parse("2026-11-03T23:05:01Z"), fixture.Atr.Metadata!.CalculatedAtUtc);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Reader.ReadAsync(fixture.Original, default));
        Assert.Equal("ES_DAILY.CAUSAL_INDICATOR_RECEIPTS_UNAVAILABLE", error.Message);
    }

    [IsolatedPostgresFact, Trait("Category", "SelfContained")]
    public async Task ActualAtrAndAdxPublicationRoundTripRetainsSeventhFractionalDigit()
    {
        using var fixture = new Fixture(); var (market, connection) = await CreateAsync(); await using var database = connection;
        var published = DateTimeOffset.Parse("2026-11-03T23:05:01.1234567Z");
        var atr = fixture.Atr with { Metadata = fixture.Atr.Metadata! with { CalculatedAtUtc = published } };
        await market.InsertFuturesAtrSignalAsync(atr);
        var hydrated = await market.GetLastFuturesAtrSignalAsync(atr.ContractId, atr.ValueDate, TimeFrameType.FiveMinutes, 14);
        Assert.Equal(published.UtcTicks, hydrated!.Metadata!.CalculatedAtUtc.UtcTicks);
        Assert.Equal(published.UtcTicks, (await market.GetLastFuturesAtrDailySignalAsync(atr.ContractId, TimeFrameType.FiveMinutes, 14))!.Metadata!.CalculatedAtUtc.UtcTicks);
        var adx = new FuturesAdxSignalReadModel(atr.ContractId, atr.ValueDate, TimeFrameType.OneMinute, 14, atr.Timestamp,
            atr.FuturesPrice, 30, 10, 25, atr.ATR, atr.ATRStrength) { IsWarm = true, Metadata = atr.Metadata with
                { SignalKey = new(atr.Metadata.MarketSeriesIdentity, MarketAnalyticsSignalKind.Adx, TimeFrameType.OneMinute, "adx-14-wilder-v1") } };
        await market.InsertFuturesAdxSignalAsync(adx);
        Assert.Equal(published.UtcTicks, (await market.GetLastFuturesAdxSignalAsync(adx.ContractId, adx.ValueDate, TimeFrameType.OneMinute, 14))!.Metadata!.CalculatedAtUtc.UtcTicks);
        Assert.Equal(published.UtcTicks, (await market.GetLastFuturesAdxDailySignalAsync(adx.ContractId, TimeFrameType.OneMinute, 14))!.Metadata!.CalculatedAtUtc.UtcTicks);
        // The earlier timestamptz column stays intact for compatibility, but is
        // explicitly insufficient authority for exact publication provenance.
        await using (var legacy = new NpgsqlCommand("UPDATE market_data.futures_atr_signal SET calculatedatutcticks=NULL; UPDATE market_data.futures_adx_signal SET calculatedatutcticks=NULL;", database))
            await legacy.ExecuteNonQueryAsync();
        Assert.False((await market.GetLastFuturesAtrSignalAsync(atr.ContractId, atr.ValueDate, TimeFrameType.FiveMinutes, 14))!.Metadata!.IsValid);
        Assert.False((await market.GetLastFuturesAdxSignalAsync(adx.ContractId, adx.ValueDate, TimeFrameType.OneMinute, 14))!.Metadata!.IsValid);
    }

    [IsolatedPostgresFact, Trait("Category", "SelfContained")]
    public async Task ActualAtrAndAdxProjectionHydrationPreservesPublicationAndFreshFrozenInputQualifiesAgainstOriginalReceipts()
    {
        using var fixture = new Fixture();
        var (market, connection) = await CreateAsync(); await using var database = connection;
        await market.InsertFuturesAtrSignalAsync(fixture.Atr);
        var atr = await market.GetLastFuturesAtrSignalAsync(fixture.Atr.ContractId, fixture.Atr.ValueDate, TimeFrameType.FiveMinutes, 14);
        Assert.NotNull(atr); Assert.Equal(fixture.Atr.Metadata!.CalculatedAtUtc, atr.Metadata!.CalculatedAtUtc);
        Assert.NotEqual(atr.Metadata.MarketDataAsOfUtc, atr.Metadata.CalculatedAtUtc); Assert.True(atr.Metadata.IsValid);
        Assert.Equal(atr.Metadata.CalculatedAtUtc, (await market.GetLastFuturesAtrDailySignalAsync(atr.ContractId, TimeFrameType.FiveMinutes, 14))!.Metadata!.CalculatedAtUtc);
        RegimeDiscoverySignalCacheAdapter.Publish(atr);
        Assert.True(new FuturesAtrHotCacheReader().TryGetLatest(atr.ContractId, TimeFrameType.FiveMinutes, out var cached));
        Assert.Equal(atr.Metadata.CalculatedAtUtc, cached.Metadata!.CalculatedAtUtc);
        // A NEW freeze copies the actual hydrated hot-cache timestamps. The
        // original captured WAL above is immutable and remains rejected.
        var threshold = new DailyItiAtrThreshold(cached.ContractId, cached.AtrValue, cached.Metadata.MarketDataAsOfUtc.UtcDateTime,
            cached.Metadata.CalculatedAtUtc.UtcDateTime, cached.Metadata.SourceSequence);
        var fresh = fixture.Original with { CommandId = Guid.NewGuid(), DailyAtr = threshold };
        var evidence = await fixture.Reader.ReadAsync(fresh, default);
        Assert.True(evidence.AtrEventLogId > 0); Assert.NotNull(fixture.Reader.LastQualifiedLineage);
        var adx = new FuturesAdxSignalReadModel(atr.ContractId, atr.ValueDate, TimeFrameType.OneMinute, 14, atr.Timestamp,
            atr.FuturesPrice, 30, 10, 25, atr.ATR, atr.ATRStrength) { IsWarm = true, Metadata = atr.Metadata with
                { SignalKey = new(atr.Metadata.MarketSeriesIdentity, MarketAnalyticsSignalKind.Adx, TimeFrameType.OneMinute, "adx-14-wilder-v1") } };
        await market.InsertFuturesAdxSignalAsync(adx);
        var hydrated = await market.GetLastFuturesAdxSignalAsync(adx.ContractId, adx.ValueDate, TimeFrameType.OneMinute, 14);
        Assert.Equal(adx.Metadata.CalculatedAtUtc, hydrated!.Metadata!.CalculatedAtUtc); Assert.True(hydrated.IsWarm);
        Assert.Equal(adx.Metadata.CalculatedAtUtc, (await market.GetLastFuturesAdxDailySignalAsync(adx.ContractId, TimeFrameType.OneMinute, 14))!.Metadata!.CalculatedAtUtc);
        // An upgraded legacy projection with no recorded publication time must
        // remain visibly unknown, never backfilled from market-as-of or now.
        await using (var legacy = new NpgsqlCommand("UPDATE market_data.futures_atr_signal SET calculatedat=NULL,calculatedatutcticks=NULL; UPDATE market_data.futures_adx_signal SET calculatedat=NULL,calculatedatutcticks=NULL;", database))
            await legacy.ExecuteNonQueryAsync();
        var unknownAtr = await market.GetLastFuturesAtrSignalAsync(atr.ContractId, atr.ValueDate, TimeFrameType.FiveMinutes, 14);
        var unknownAdx = await market.GetLastFuturesAdxSignalAsync(adx.ContractId, adx.ValueDate, TimeFrameType.OneMinute, 14);
        Assert.False(unknownAtr!.Metadata!.IsValid); Assert.Equal(default, unknownAtr.Metadata.CalculatedAtUtc);
        Assert.False(unknownAdx!.Metadata!.IsValid); Assert.Equal(default, unknownAdx.Metadata.CalculatedAtUtc);
        Assert.NotEmpty(unknownAtr.Metadata.ValidationIssues); Assert.NotEmpty(unknownAdx.Metadata.ValidationIssues);
        // Normal owning reprojection supplies exact original metadata and repairs
        // the derived row without deleting or rewriting source event history.
        await market.InsertFuturesAtrSignalAsync(fixture.Atr); await market.InsertFuturesAdxSignalAsync(adx);
        Assert.Equal(fixture.Atr.Metadata.CalculatedAtUtc, (await market.GetLastFuturesAtrSignalAsync(atr.ContractId, atr.ValueDate, TimeFrameType.FiveMinutes, 14))!.Metadata!.CalculatedAtUtc);
        Assert.Equal(adx.Metadata.CalculatedAtUtc, (await market.GetLastFuturesAdxSignalAsync(adx.ContractId, adx.ValueDate, TimeFrameType.OneMinute, 14))!.Metadata!.CalculatedAtUtc);
    }

    static async Task<(MarketDataDbContext Market, NpgsqlConnection Connection)> CreateAsync()
    {
        Assert.Equal("Backtesting", Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT"));
        var raw = Environment.GetEnvironmentVariable("IFM_POSTGRES_EVENTSOURCE_TEST_CONNECTION")!;
        var builder = new NpgsqlConnectionStringBuilder(raw);
        Assert.Equal("127.0.0.1", builder.Host); Assert.Equal(15432, builder.Port); Assert.StartsWith("ifm_backtest_chart_", builder.Database);
        using var secret = JsonDocument.Parse(Environment.GetEnvironmentVariable("POSTGRES_BACKTEST_KEY")!);
        builder.Username = secret.RootElement.GetProperty("userid").GetString(); builder.Password = secret.RootElement.GetProperty("password").GetString();
        var connection = new NpgsqlConnection(builder.ConnectionString); await connection.OpenAsync();
        await using (var schema = new NpgsqlCommand("CREATE SCHEMA IF NOT EXISTS market_data;" + MarketDataSchemaDb.CreateStatement, connection)) await schema.ExecuteNonQueryAsync();
        var settings = new DbConnectionSettings(); settings.Add(MarketDataDbContext.MarketDataDbConnection, raw, "System.Data.Postgres");
        MarketDataDbContext? market = null; var factory = new DbContextFactory(new DbContextResolver(_ => market!));
        market = new(settings, factory, Substitute.For<ISequenceIdGenerator>(), NullLogger<DbProvider>.Instance);
        return (market, connection);
    }
    static string Sha(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
