using System.Security.Cryptography;
using MessagePack;
using TomasAI.IFM.Application.Storage.TradeTickQuoteDb.FileArchive;
using TomasAI.IFM.Domain.MarketData.Feed.Shared;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;
using Xunit;

namespace TomasAI.IFM.Application.Storage.UnitTests;

public sealed class FileArchiveRawStoreTests
{
    const long Second = 1_000_000_000;
    static readonly DateOnly Date = new(2026, 12, 23);
    static readonly long Start = new DateTimeOffset(2026, 12, 23, 14, 30, 0, TimeSpan.Zero).ToUnixTimeSeconds() * Second;
    const string Contract = "ES20270319";
    sealed class Loader : IRawArchiveLoader
    {
        public int Loads;
        public bool Fail;
        public Task<RawArchivePreparedData> LoadAsync(RawArchiveScope scope, CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested(); Loads++;
            if (Fail) throw new IOException("Isolated failed source");
            return Task.FromResult(new RawArchivePreparedData([
                new("archive", 1, Start + Second + 5,
                    new(Date, 7400, 1, 11, Start + Second, Start + Second + 5, (short)'T', 0, 42, 1), null, 101)
            ], scope.SessionStartNs, scope.SessionEndNs, true, true));
        }
    }
    sealed class Fixture : IDisposable
    {
        public Guid Epoch { get; } = Guid.NewGuid();
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "ifm-sf05-" + Guid.NewGuid().ToString("N"));
        public FileArchiveRawStoreOptions Options { get; }
        public Loader Loader { get; } = new();
        public Fixture(bool continuation = false)
        {
            Directory.CreateDirectory(Root); File.WriteAllBytes(Path.Combine(Root, "definition.dbn"), [1, 2, 3]);
            File.WriteAllBytes(Path.Combine(Root, "archive.dbn"), [1, 2, 3]);
            Options = new()
            {
                RootDirectory = Root, MaximumPreparedRecords = 100,
                Scopes = [new() { ContractId = Contract, ValueDate = Date, SessionStartNs = Start, SessionEndNs = Start + 120 * Second,
                    InitialCoverageEndNs = continuation ? Start + 60 * Second : null, AllowLiveContinuation = continuation,
                    LiveContinuationSourceEpoch = Epoch, LiveContinuationNextOrdinal = 1, LiveContinuationStartNs = Start + 60 * Second }],
                Sources = [new() { SourceId = "source", RelativePath = "archive.dbn", Bytes = 3, ContractId = Contract,
                    InstrumentId = 42, PublisherId = 1, CoverageStartNs = Start, CoverageEndNs = Start + (continuation ? 60 : 120) * Second,
                    Definition = new() { RelativePath = "definition.dbn", Bytes = 3, Sha256 = Convert.ToHexString(SHA256.HashData(new byte[] { 1, 2, 3 })),
                        InstrumentId = 42, PublisherId = 1, RawSymbol = "ESH7", ExpirationNs = new DateTimeOffset(2027, 3, 19, 14, 30, 0, TimeSpan.Zero).ToUnixTimeSeconds() * Second } }]
            };
        }
        public FileArchiveRawStore Store() => new(Options, Loader);
        public void Dispose() => Directory.Delete(Root, true);
    }
    sealed class ForbiddenResolver : IDbContextResolver
    {
        public IObjectRepository<TRepo> Resolve<TRepo>() where TRepo : IObjectRepository => throw new Xunit.Sdk.XunitException("File reads attempted a database resolver.");
    }
    static RawFuturesStorageBatch Batch(Guid epoch, long ordinal, long seconds, decimal price = 7399, long? observationId = null)
    {
        var at = Start + seconds * Second;
        var e = new FuturesTickTradeDataChangedEvent
        {
            TickDataId = new(Contract, Date, observationId ?? 1000 + ordinal, DateTime.UnixEpoch.AddTicks(at / 100)),
            AssetTypeId = AssetTypeId.Futures, Dataset = "GLBX.MDP3", InstrumentId = 42, PublisherId = 1,
            TradeData = new((uint)ordinal, at, at + 5, 0, (long)(price * Second), price, 1, (byte)'T', (byte)'B', 0)
        };
        return new(epoch, 100, [new(ordinal, Guid.Parse("11111111-1111-1111-1111-111111111111"), 1, MessagePackSerializer.Serialize(e))]);
    }

    [Fact]
    public async Task Normal_factory_prepares_once_and_never_resolves_Scylla_for_reads_or_schema()
    {
        using var fixture = new Fixture(); var store = fixture.Store();
        var factory = new DbContextFactory(new ForbiddenResolver(), store);
        Assert.Throws<InvalidOperationException>(() => { _ = factory.TradeTickQuoteDb.GetLatestRawFuturesTradesAsync(Contract, Date); });
        await Task.WhenAll(store.PrepareAsync(), store.PrepareAsync());
        Assert.Single(await factory.TradeTickQuoteDb.DbReader.GetLatestRawFuturesTradesAsync(Contract, Date));
        Assert.Single(await factory.TradeTickQuoteDb.DbReader.GetLatestRawFuturesTradesAsync(Contract, Date));
        Assert.Equal(1, fixture.Loader.Loads);
        Assert.Throws<NotSupportedException>(() => factory.TradeTickQuoteSchema);
        Assert.Throws<NotSupportedException>(() => { _ = factory.TradeTickQuoteDb.GetLastFuturesOptionTickDataAsync(Contract, Date); });
        Assert.Throws<NotSupportedException>(() => { _ = factory.TradeTickQuoteDb.DbWriter.DeleteFuturesTickDataAsync(Contract, Date); });
    }

    [Fact]
    public async Task Moving_cutoff_shares_memory_and_unknown_contract_or_date_never_falls_back()
    {
        using var fixture = new Fixture(); var store = fixture.Store(); await store.PrepareAsync();
        var cutoff = Start + Second - 1; var context = store.CreateContext(() => cutoff);
        Assert.Empty(await context.GetLatestRawFuturesTradesAsync(Contract, Date));
        cutoff = Start + 2 * Second;
        Assert.Single(await context.GetLatestRawFuturesTradesAsync(Contract, Date));
        await Assert.ThrowsAsync<RawArchiveCoverageException>(() => context.GetLatestRawFuturesTradesAsync("ES20270618", Date));
        Assert.Empty(await context.GetLatestRawFuturesTradesAsync(Contract, Date.AddDays(1)));
        Assert.Null(await context.GetLastFuturesTickDataAsync(Contract, Date.AddDays(1)));
        await Assert.ThrowsAsync<RawArchiveCoverageException>(() => context.GetRawFuturesTradeWindowAsync(Contract, Date.AddDays(1), new(14,30),new(14,31)));
        Assert.Equal(1, fixture.Loader.Loads);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Definition_expiry_or_bytes_mismatch_blocks_preparation(bool expiry)
    {
        using var fixture = new Fixture();
        if (expiry) fixture.Options.Sources[0].Definition.ExpirationNs += 86400 * Second;
        else File.WriteAllBytes(Path.Combine(fixture.Root, "definition.dbn"), [1, 2, 4]);
        var store = fixture.Store();
        await Assert.ThrowsAsync<InvalidDataException>(() => store.PrepareAsync());
        Assert.False(store.IsPrepared); Assert.Equal(0, fixture.Loader.Loads);
    }

    [Fact]
    public async Task Failed_preparation_can_retry_explicitly_without_partially_published_state()
    {
        using var fixture = new Fixture(); var store = fixture.Store(); fixture.Loader.Fail = true;
        await Assert.ThrowsAsync<IOException>(() => store.PrepareAsync()); Assert.False(store.IsPrepared);
        fixture.Loader.Fail = false; await store.PrepareAsync();
        Assert.True(store.IsPrepared); Assert.Equal(2, fixture.Loader.Loads);
    }

    [Fact]
    public async Task Rotating_epochs_and_missing_segments_supply_observations_without_claiming_history()
    {
        using var fixture = new Fixture(true); var store = fixture.Store(); await store.PrepareAsync();
        var first = Batch(fixture.Epoch, 1, 70); store.AppendBatch(first); store.AppendBatch(first);
        store.AppendBatch(Batch(fixture.Epoch, 3, 75, 7398)); // A missing ordinal does not erase the actual later observation.
        store.AppendBatch(Batch(Guid.NewGuid(), 1, 80, 7397, 2001)); // Normal source rotation starts another segment.
        var context = store.CreateContext(() => Start + 110 * Second);
        Assert.Equal(7397, (await context.GetLatestRawFuturesTradesAsync(Contract, Date))[0].Price);
        Assert.Equal(2001, (await context.GetLastFuturesTickDataIdAsync(Contract, Date))!.TickId);
        Assert.Equal(3, store.ProjectionStatus.ObservedRecords); Assert.Equal(2, store.ProjectionStatus.TrackedSegments);
        Assert.Contains("PreparedFilesOnly", store.ProjectionStatus.HistoricalCoverage);
        await Assert.ThrowsAsync<RawArchiveCoverageException>(() => context.GetRawFuturesTradeWindowAsync(Contract, Date, new(14,30), new(14,31,30)));
        await Assert.ThrowsAsync<RawArchiveCoverageException>(() => context.GetFuturesTickAtOrBeforeAsync(Contract, Date, new(14,31,30)));
        await Assert.ThrowsAsync<RawArchiveCoverageException>(() => context.GetFuturesTickHLVDataAsync(new(Contract, Date)));
        Assert.Throws<InvalidDataException>(() => store.AppendBatch(Batch(fixture.Epoch, 1, 70, 7300)));
        Assert.Equal(1, fixture.Loader.Loads);
    }

    [Fact]
    public async Task Archival_overlap_is_selected_once_instead_of_concatenating_live_tape()
    {
        using var fixture = new Fixture(); var store = fixture.Store(); await store.PrepareAsync();
        store.AppendBatch(Batch(Guid.NewGuid(), 1, 1));
        Assert.Single(await store.CreateContext(() => Start + 100 * Second).GetLatestRawFuturesTradesAsync(Contract, Date));
    }

    [Fact]
    public async Task Observed_projection_is_bounded_separately_from_immutable_prepared_history()
    {
        using var fixture = new Fixture(true); fixture.Options.MaximumPreparedRecords = 1;
        var store = fixture.Store(); await store.PrepareAsync();
        for (var i = 1; i <= 200; i++) store.AppendBatch(Batch(Guid.NewGuid(), 1, 70+i, 7399+i/4m, 10000+i));
        var trades = await store.CreateContext(() => Start + 400 * Second).GetLatestRawFuturesTradesAsync(Contract, Date);
        Assert.Equal(64, trades.Count); Assert.Equal(7449, trades[0].Price);
        Assert.Equal(128, store.ProjectionStatus.TrackedSegments); Assert.Equal(1, store.ProjectionStatus.CachedScopes);
        Assert.Single(await store.ReadScope(Contract, Date, Start+20*Second).GetRawFuturesTradeWindowAsync(Contract, Date, new(14,30), new(14,30,10)));
        Assert.Equal(1, fixture.Loader.Loads);
    }

    [Fact]
    public void Relative_source_path_cannot_escape_or_use_absolute_paths()
    {
        using var fixture = new Fixture();
        Assert.Throws<ArgumentException>(() => FileArchiveRawStore.ResolveRelativePath(fixture.Root, "../outside.dbn"));
        Assert.Throws<ArgumentException>(() => FileArchiveRawStore.ResolveRelativePath(fixture.Root, Path.Combine(fixture.Root, "definition.dbn")));
    }

    [Fact]
    public async Task Restart_projection_order_does_not_regress_latest_original_tick()
    {
        using var fixture = new Fixture(true); var original = fixture.Store(); var restored = fixture.Store();
        await original.PrepareAsync(); await restored.PrepareAsync();
        var earlier = Batch(Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff"), 1, 70, 7399, 2001);
        var later = Batch(Guid.Parse("11111111-1111-1111-1111-111111111111"), 1, 90, 7398, 3001);
        original.AppendBatch(earlier); original.AppendBatch(later);
        restored.AppendBatch(later); restored.AppendBatch(earlier); // UUID filename order is not market order.
        var a = await original.CreateContext(() => Start+110*Second).GetLastFuturesTickDataAsync(Contract, Date);
        var b = await restored.CreateContext(() => Start+110*Second).GetLastFuturesTickDataAsync(Contract, Date);
        Assert.Equal(a!.TickId, b!.TickId); Assert.Equal(a.Price,b.Price); Assert.Equal(3001,b.TickId);
    }

    static RawFuturesStorageBatch QuoteBatch(Guid epoch, long ordinal, long seconds, bool reset, long observationId)
    {
        var at = Start+seconds*Second;
        var value = new FuturesTickQuoteDataChangedEvent
        {
            TickDataId = new(Contract,Date,observationId,DateTime.UnixEpoch.AddTicks(at/100)),
            AssetTypeId = AssetTypeId.Futures, Dataset = "GLBX.MDP3", InstrumentId = 42, PublisherId = 1, QuoteCount=1,
            QuoteData = new([new((uint)ordinal,at,at+5,0,0,reset?null:7399m,1,1,0,reset?null:7399.25m,1,1)],1)
        };
        var bytes=MessagePackSerializer.Serialize(value); value.QuoteData.Dispose();
        return new(epoch,100,[new(ordinal,Guid.Parse("11111111-1111-1111-1111-111111111111"),2,bytes)]);
    }
    [Fact]
    public async Task Quote_reset_and_staleness_follow_observation_order_across_rotations()
    {
        using var fixture = new Fixture(true); var store=fixture.Store();await store.PrepareAsync();
        var first=QuoteBatch(Guid.NewGuid(),1,70,false,2001);var reset=QuoteBatch(Guid.NewGuid(),1,80,true,3001);
        store.AppendBatch(reset);store.AppendBatch(first);
        Assert.Equal(RawArchiveQuoteStatus.Reset,store.GetLatestObservedQuote(Contract,Date,Start+90*Second,30*Second).Status);
        store.AppendBatch(QuoteBatch(Guid.NewGuid(),1,95,false,4001));
        Assert.Equal(RawArchiveQuoteStatus.Usable,store.GetLatestObservedQuote(Contract,Date,Start+100*Second,30*Second).Status);
        Assert.Equal(RawArchiveQuoteStatus.Stale,store.GetLatestObservedQuote(Contract,Date,Start+140*Second,30*Second).Status);
    }

    [Fact]
    public async Task Physical_generation_change_invalidates_old_quote_but_segment_rotation_does_not()
    {
        using var fixture = new Fixture(true); var store=fixture.Store();await store.PrepareAsync();
        store.AppendBatch(QuoteBatch(Guid.NewGuid(),1,70,false,2001));
        store.AppendBatch(Batch(Guid.NewGuid(),1,75,7398,3001));
        Assert.Equal(RawArchiveQuoteStatus.Usable,store.GetLatestObservedQuote(Contract,Date,Start+76*Second,30*Second).Status);
        var generation=Guid.Parse("22222222-2222-2222-2222-222222222222");var epoch=Guid.NewGuid();
        var trade=Batch(epoch,1,80,7397,4001);
        trade=trade with{Records=[trade.Records[0] with{PhysicalGeneration=generation}]};store.AppendBatch(trade);
        Assert.Equal(RawArchiveQuoteStatus.Reset,store.GetLatestObservedQuote(Contract,Date,Start+81*Second,30*Second).Status);
        store.AppendBatch(QuoteBatch(Guid.NewGuid(),1,72,false,2002));
        Assert.Equal(RawArchiveQuoteStatus.Reset,store.GetLatestObservedQuote(Contract,Date,Start+82*Second,30*Second).Status);
        var fresh=QuoteBatch(epoch,2,85,false,4002);
        fresh=fresh with{Records=[fresh.Records[0] with{PhysicalGeneration=generation}]};store.AppendBatch(fresh);
        Assert.Equal(RawArchiveQuoteStatus.Usable,store.GetLatestObservedQuote(Contract,Date,Start+86*Second,30*Second).Status);
    }

    [Fact]
    public async Task Native_ES_rollover_observation_does_not_require_a_preexisting_historical_archive()
    {
        using var fixture=new Fixture(true);var store=fixture.Store();await store.PrepareAsync();
        var batch=Batch(Guid.NewGuid(),1,70,7401,5001);
        var value=MessagePackSerializer.Deserialize<FuturesTickTradeDataChangedEvent>(batch.Records[0].Payload);
        value=value with{TickDataId=new("ES20270618",Date,5001,DateTime.UnixEpoch.AddTicks((Start+70*Second)/100)),InstrumentId=84};
        store.AppendBatch(batch with{Records=[batch.Records[0] with{Payload=MessagePackSerializer.Serialize(value)}]});
        var context=store.CreateContext(()=>Start+100*Second);
        Assert.Equal(7401,(await context.GetLastFuturesTickDataAsync("ES20270618",Date))!.Price);
        await Assert.ThrowsAsync<RawArchiveCoverageException>(()=>context.GetRawFuturesTradeWindowAsync("ES20270618",Date,new(14,30),new(14,31)));
    }

    [Fact]
    public async Task Captured_record_admission_blocks_unconsumed_same_timestamp_rows_for_all_read_ports()
    {
        using var fixture = new Fixture(); var store = fixture.Store(); await store.PrepareAsync();
        bool allow = false; var captures = 0;
        var context = store.CreateContext(() => Start + 2 * Second, () =>
        {
            captures++; var captured = allow; return (source, ordinal, available) => captured;
        });
        Assert.Empty(await context.GetLatestRawFuturesTradesAsync(Contract, Date));
        Assert.Null(await context.GetLastFuturesTickDataIdAsync(Contract, Date));
        Assert.Null(await context.GetFuturesTickHLVDataAsync(new(Contract, Date)));
        allow = true;
        Assert.Single(await context.GetLatestRawFuturesTradesAsync(Contract, Date));
        Assert.Equal(4, captures);
    }
}
