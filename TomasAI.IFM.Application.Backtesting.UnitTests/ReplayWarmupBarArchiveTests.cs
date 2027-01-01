using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ReplayWarmupBarArchiveTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "ifm-warmup-source-" + Guid.NewGuid().ToString("N"));
    static readonly DateTimeOffset Start = new(2026, 11, 4, 14, 25, 0, TimeSpan.Zero);
    static readonly string OriginalHash = new('b', 64);
    static string Bar(DateTimeOffset at, uint instrument = 42, long close = 7_400_250_000_000, bool second = false) => JsonSerializer.Serialize(new {
        hd = new { rtype = second ? 32 : 33, publisher_id = 1, instrument_id = instrument,
            ts_event = ((at.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100).ToString() },
        open = "7400000000000", high = "7401000000000", low = "7399000000000", close = close.ToString(), volume = "17" });
    ReplayWarmupBarSource Source(params string[] records)
        => SourceFor("GLBX.MDP3", "ES20261218", null, records);
    ReplayWarmupBarSource SourceFor(string dataset, string contract, long? tick, params string[] records)
    {
        Directory.CreateDirectory(root); var path = Path.Combine(root, Guid.NewGuid().ToString("N") + ".jsonl");
        var bytes = System.Text.Encoding.UTF8.GetBytes(string.Concat(records.Select((json, index) =>
            JsonSerializer.Serialize(new { Version = 1, Dataset = dataset, SourceSha256 = OriginalHash, Ordinal = index + 1, Json = json }) + "\n")));
        File.WriteAllBytes(path, bytes);
        return new(dataset, OriginalHash, path, bytes.Length, Convert.ToHexStringLower(SHA256.HashData(bytes)),
            contract, contract.StartsWith("ES") ? "ESZ6" : "VXX6", 42, 1, Start, Start.AddMinutes(10), MinimumPriceIncrementNanounits: tick);
    }
    [Fact]
    public async Task Vx_seed_archive_preserves_authored_tick_economics_and_never_borrows_es_defaults()
    {
        string VxBar(int minute, long close = 20_050_000_000) => JsonSerializer.Serialize(new {
            hd = new { rtype = 33, publisher_id = 1, instrument_id = 42,
                ts_event = ((Start.AddMinutes(minute).UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100).ToString() },
            open = "20000000000", high = "20100000000", low = "19950000000", close = close.ToString(), volume = "17" });
        var source = SourceFor("XCBF.PITCH", "VX20261118", 50_000_000, Enumerable.Range(0, 10).Select(i => VxBar(i)).ToArray());
        var archive = await ReplayWarmupBarArchive.OpenAsync(source, Clock(), default);
        var bar = Assert.Single(archive.ReadSeed(source.Contract, TimeFrameType.FiveMinutes, 1, false, new CmeFuturesMarketSessionCalendar()));
        Assert.Equal("VX20261118", bar.ContractId); Assert.Equal(20.05m, bar.Close); Assert.Equal(85m, bar.Volume);
        await Assert.ThrowsAsync<ArgumentException>(() => ReplayWarmupBarArchive.OpenAsync(source with { MinimumPriceIncrementNanounits = null }, Clock(), default));
        await Assert.ThrowsAsync<ArgumentException>(() => ReplayWarmupBarArchive.OpenAsync(source with { Dataset = "GLBX.MDP3" }, Clock(), default));
        var invalid = SourceFor("XCBF.PITCH", "VX20261118", 50_000_000, VxBar(0, 20_010_000_000));
        await Assert.ThrowsAsync<InvalidDataException>(() => ReplayWarmupBarArchive.OpenAsync(invalid, Clock(), default));
    }
    static ReplayTimeProvider Clock() => new(Start.AddMinutes(5), new(Guid.NewGuid(), 1));
    [Fact]
    public async Task VerifiedArchivesCombineWithoutDuplicatingVolumeAndKeepEachOriginalSource()
    {
        var clock = Clock();
        var first = Source(Enumerable.Range(0, 2).Select(i => Bar(Start.AddMinutes(i))).ToArray()) with { CoverageExclusiveEndUtc = Start.AddMinutes(2) };
        var second = Source(Enumerable.Range(2, 3).Select(i => Bar(Start.AddMinutes(i))).ToArray()) with { CoverageStartUtc = Start.AddMinutes(2) };
        var a = await ReplayWarmupBarArchive.OpenAsync(first, clock, default);
        var b = await ReplayWarmupBarArchive.OpenAsync(second, clock, default);
        var merged = ReplayWarmupBarArchive.Merge([a, b], clock);
        var bar = Assert.Single(merged.ReadSeed(first.Contract, TimeFrameType.FiveMinutes, 1, false, new CmeFuturesMarketSessionCalendar()));
        Assert.Equal(85m, bar.Volume); Assert.Equal(5, merged.MinuteCount); Assert.Equal(new[] { first, second }, merged.Sources);
        var repeated = ReplayWarmupBarArchive.Merge([a, b, a], clock);
        Assert.Equal(85m, Assert.Single(repeated.ReadSeed(first.Contract, TimeFrameType.FiveMinutes, 1, false, new CmeFuturesMarketSessionCalendar())).Volume);
    }
    [Fact]
    public async Task MergeRejectsConflictingBarsClockOrIdentityAndDoesNotCoverArchiveGaps()
    {
        var clock = Clock();
        var source = Source(Bar(Start));
        var a = await ReplayWarmupBarArchive.OpenAsync(source with { CoverageExclusiveEndUtc = Start.AddMinutes(1) }, clock, default);
        var b = await ReplayWarmupBarArchive.OpenAsync(Source(Bar(Start.AddMinutes(4))) with { CoverageStartUtc = Start.AddMinutes(4) }, clock, default);
        var merged = ReplayWarmupBarArchive.Merge([a, b], clock);
        Assert.Throws<ReplayNoCoverageException>(() => merged.ReadSeed(source.Contract, TimeFrameType.FiveMinutes, 1, true, new CmeFuturesMarketSessionCalendar()));
        var conflict = await ReplayWarmupBarArchive.OpenAsync(Source(Bar(Start, close: 7_400_500_000_000)), clock, default);
        Assert.Throws<InvalidDataException>(() => ReplayWarmupBarArchive.Merge([a, conflict], clock));
        var foreign = await ReplayWarmupBarArchive.OpenAsync(source with { Contract = "ES20270319" }, clock, default);
        Assert.Throws<InvalidDataException>(() => ReplayWarmupBarArchive.Merge([a, foreign], clock));
        Assert.Throws<InvalidOperationException>(() => ReplayWarmupBarArchive.Merge([a], Clock()));
    }
    [Fact]
    public async Task CompletedWindowUsesOriginalOhlcvAndExcludesFutureBars()
    {
        var source = Source(Enumerable.Range(0, 10).Select(i => Bar(Start.AddMinutes(i))).ToArray());
        var archive = await ReplayWarmupBarArchive.OpenAsync(source, Clock(), CancellationToken.None);
        var bar = Assert.Single(archive.ReadSeed(source.Contract, TimeFrameType.FiveMinutes, 1, false, new CmeFuturesMarketSessionCalendar()));
        Assert.Equal(Start.AddMinutes(5), bar.IntervalEndUtc); Assert.Equal(7400m, bar.Open);
        Assert.Equal(7401m, bar.High); Assert.Equal(7399m, bar.Low); Assert.Equal(7400.25m, bar.Close);
        Assert.Equal(85m, bar.Volume); Assert.Equal(0, bar.TradeCount); Assert.Equal(0m, bar.PriceVolumeSum);
        Assert.False(archive.HasCapturedReceiveTimestamp);
    }
    [Fact]
    public async Task Original_second_bars_aggregate_without_inventing_quiet_seconds_or_executions()
    {
        var rows = Enumerable.Range(0, 5).SelectMany(i => new[] {
            Bar(Start.AddMinutes(i).AddSeconds(1), second: true),
            Bar(Start.AddMinutes(i).AddSeconds(59), close: 7_400_500_000_000, second: true) }).ToArray();
        var source = Source(rows) with { OriginalBarSeconds = 1 };
        var archive = await ReplayWarmupBarArchive.OpenAsync(source, Clock(), CancellationToken.None);
        var bar = Assert.Single(archive.ReadSeed(source.Contract, TimeFrameType.FiveMinutes, 1, false, new CmeFuturesMarketSessionCalendar()));
        Assert.Equal(10, archive.SourceRows); Assert.Equal(5, archive.MinuteCount);
        Assert.Equal(7400m, bar.Open); Assert.Equal(7400.5m, bar.Close); Assert.Equal(170m, bar.Volume);
        Assert.Equal(0, bar.TradeCount); Assert.Equal(0m, bar.PriceVolumeSum);
        await Assert.ThrowsAsync<InvalidDataException>(() => ReplayWarmupBarArchive.OpenAsync(source with { OriginalBarSeconds = 60 }, Clock(), CancellationToken.None));
    }
    [Fact]
    public async Task An_exact_second_bar_redelivery_does_not_double_its_volume()
    {
        var row = Bar(Start.AddSeconds(1), second: true);
        var source = Source(row, row) with { OriginalBarSeconds = 1 };
        var archive = await ReplayWarmupBarArchive.OpenAsync(source, Clock(), CancellationToken.None);
        var bar = Assert.Single(archive.ReadSeed(source.Contract, TimeFrameType.FiveMinutes, 1, true, new CmeFuturesMarketSessionCalendar()));
        Assert.Equal(17m, bar.Volume);
    }

    [Fact]
    public async Task FifteenSecondSeedsUseOnlyOriginalCompletedSecondBarsWithoutTradeOrQuoteInvention()
    {
        var rows = Enumerable.Range(0, 360).Select(second => Bar(Start.AddSeconds(second),
            close: second < 300 ? 7_400_500_000_000 : 7_400_750_000_000, second: true)).ToArray();
        var source = Source(rows) with { OriginalBarSeconds = 1 };
        var archive = await ReplayWarmupBarArchive.OpenAsync(source, Clock(), default);
        var bars = archive.ReadSeed(source.Contract, TimeFrameType.FifteenSeconds, 2, false, new CmeFuturesMarketSessionCalendar());
        Assert.Equal(2, bars.Length); Assert.Equal(Start.AddSeconds(270), bars[0].IntervalStartUtc);
        Assert.Equal(Start.AddMinutes(5), bars[^1].IntervalEndUtc);
        Assert.All(bars, bar => { Assert.Equal(15 * 17m, bar.Volume); Assert.Equal(7400.5m, bar.Close);
            Assert.Equal(0, bar.TradeCount); Assert.Equal(0m, bar.PriceVolumeSum); Assert.True(bar.IsValid); });
        Assert.Equal(Start.AddSeconds(299), bars[^1].LastMarketEventUtc);
        Assert.False(archive.HasCapturedReceiveTimestamp);
    }

    [Fact]
    public async Task MinuteBarsCannotBeExpandedIntoFifteenSecondSeedsAndEmptyWindowsStayUnqualified()
    {
        var calendar = new CmeFuturesMarketSessionCalendar();
        var minuteSource = Source(Enumerable.Range(0, 5).Select(i => Bar(Start.AddMinutes(i))).ToArray());
        var minutes = await ReplayWarmupBarArchive.OpenAsync(minuteSource, Clock(), default);
        Assert.Throws<ReplayNoCoverageException>(() => minutes.ReadSeed(minuteSource.Contract, TimeFrameType.FifteenSeconds, 1, true, calendar));
        var sparseSource = Source(Bar(Start.AddSeconds(299), second: true)) with { OriginalBarSeconds = 1 };
        var sparse = await ReplayWarmupBarArchive.OpenAsync(sparseSource, Clock(), default);
        Assert.Throws<ReplayNoCoverageException>(() => sparse.ReadSeed(sparseSource.Contract, TimeFrameType.FifteenSeconds, 2, true, calendar));
        var last = Assert.Single(sparse.ReadSeed(sparseSource.Contract, TimeFrameType.FifteenSeconds, 1, false, calendar));
        Assert.Equal(17m, last.Volume); Assert.Equal(Start.AddSeconds(299), last.FirstMarketEventUtc);
    }
    [Fact]
    public async Task MissingMinutesAreVisibleAndEmaQuietPolicyDoesNotInventBars()
    {
        var source = Source(Bar(Start), Bar(Start.AddMinutes(4)));
        var archive = await ReplayWarmupBarArchive.OpenAsync(source, Clock(), CancellationToken.None);
        Assert.Throws<ReplayNoCoverageException>(() => archive.ReadSeed(source.Contract, TimeFrameType.FiveMinutes, 1, false, new CmeFuturesMarketSessionCalendar()));
        var bar = Assert.Single(archive.ReadSeed(source.Contract, TimeFrameType.FiveMinutes, 1, true, new CmeFuturesMarketSessionCalendar()));
        Assert.Equal(34m, bar.Volume); Assert.Equal(Start, bar.FirstMarketEventUtc); Assert.Equal(Start.AddMinutes(4), bar.LastMarketEventUtc);
        Assert.Throws<ReplayNoCoverageException>(() => archive.ReadSeed(source.Contract, TimeFrameType.FifteenSeconds, 1, true, new CmeFuturesMarketSessionCalendar()));
        Assert.Throws<ReplayNoCoverageException>(() => archive.ReadSeed("NQ20261218", TimeFrameType.FiveMinutes, 1, true, new CmeFuturesMarketSessionCalendar()));
    }
    [Fact]
    public async Task ForeignInstrumentConflictingMinuteAndOffTickPriceAreRejected()
    {
        foreach (var source in new[] { Source(Bar(Start, instrument: 99)), Source(Bar(Start), Bar(Start, close: 7_400_500_000_000)),
            Source(Bar(Start, close: 7_400_250_000_001)) })
            await Assert.ThrowsAsync<InvalidDataException>(() => ReplayWarmupBarArchive.OpenAsync(source, Clock(), CancellationToken.None));
    }
    [Fact]
    public async Task HashChangesAndUncoveredCompletedWindowCannotSupplySeeds()
    {
        var source = Source(Bar(Start));
        await Assert.ThrowsAsync<InvalidDataException>(() => ReplayWarmupBarArchive.OpenAsync(source with { PreparedSha256 = new('0', 64) }, Clock(), CancellationToken.None));
        var clock = Clock(); var archive = await ReplayWarmupBarArchive.OpenAsync(source, clock, CancellationToken.None);
        clock.AdvanceClockTo(Start.AddMinutes(15));
        Assert.Throws<ReplayNoCoverageException>(() => archive.ReadSeed(source.Contract, TimeFrameType.FiveMinutes, 1, true, new CmeFuturesMarketSessionCalendar()));
    }
    [Fact]
    public async Task TypedHostUsesPreparedSeedsAndRejectsUncoveredBusinessOperations()
    {
        var source = Source(Enumerable.Range(0, 60).Select(i => Bar(Start.AddMinutes(i))).ToArray())
            with { CoverageExclusiveEndUtc = Start.AddMinutes(60) };
        var clock = new ReplayTimeProvider(Start.AddMinutes(60), new(Guid.NewGuid(), 1));
        var archive = await ReplayWarmupBarArchive.OpenAsync(source, clock, CancellationToken.None);
        var host = new ReplaySeedHostServices(clock, [archive], new CmeFuturesMarketSessionCalendar());
        var bars = await host.ReadIndicatorSeedBarsAsync(source.Contract, TimeFrameType.OneMinute);
        Assert.Equal(48, bars.Length); Assert.Equal(clock.GetUtcNow(), bars[^1].IntervalEndUtc);
        await Assert.ThrowsAsync<ReplayNoCoverageException>(() => host.ReadFiveMinuteSeedBarsAsync(source.Contract));
        await Assert.ThrowsAsync<ReplayNoCoverageException>(() => host.PrepareSessionAsync(new(2026, 11, 4)));
        await Assert.ThrowsAsync<ReplayNoCoverageException>(() => host.RefreshInstrumentDefinitionsAsync());
        Assert.False(host.OptionChainCache.GetStatus(new("uncovered", Guid.NewGuid())).Published);
        Assert.Throws<InvalidOperationException>(() => new ReplaySeedHostServices(
            new(clock.GetUtcNow(), clock.Identity), [archive], new CmeFuturesMarketSessionCalendar()));
    }
    [Fact]
    public async Task InitializationSeedsExcludeTheTicksOpenIntervalAndRetainTheirActualCutoff()
    {
        var source = Source(Enumerable.Range(0, 60).Select(i => Bar(Start.AddMinutes(i))).ToArray())
            with { CoverageExclusiveEndUtc = Start.AddMinutes(60) };
        var clock = new ReplayTimeProvider(Start.AddMinutes(60), new(Guid.NewGuid(), 1));
        var archive = await ReplayWarmupBarArchive.OpenAsync(source, clock, default);
        var cutoff = clock.GetUtcNow().AddTicks(-2);
        var host = new ReplaySeedHostServices(clock, [archive], new CmeFuturesMarketSessionCalendar(), seedCutoff: () => cutoff);
        var bars = await host.ReadIndicatorSeedBarsAsync(source.Contract, TimeFrameType.OneMinute);
        Assert.Equal(48, bars.Length);
        Assert.Equal(Start.AddMinutes(59), bars[^1].IntervalEndUtc);
        Assert.All(bars, bar => Assert.Equal(cutoff, bar.CalculatedAtUtc));
        Assert.All(bars, bar => Assert.True(bar.IntervalEndUtc <= cutoff));
        Assert.Equal(Start.AddMinutes(60), clock.GetUtcNow());
        Assert.Throws<InvalidOperationException>(() => archive.ReadSeed(source.Contract, TimeFrameType.OneMinute,
            1, false, new CmeFuturesMarketSessionCalendar(), clock.GetUtcNow().AddTicks(1)));
    }
    [Fact]
    public async Task SecondSeedCutoffExcludesTheOpenQuarterMinuteAndNormalReadsResumeAtTheRunClock()
    {
        var source = Source(Enumerable.Range(0, 1800).Select(i => Bar(Start.AddSeconds(i), second: true)).ToArray())
            with { OriginalBarSeconds = 1, CoverageExclusiveEndUtc = Start.AddMinutes(30) };
        var clock = new ReplayTimeProvider(Start.AddMinutes(25), new(Guid.NewGuid(), 1));
        var archive = await ReplayWarmupBarArchive.OpenAsync(source, clock, default);
        DateTimeOffset? cutoff = clock.GetUtcNow().AddTicks(-2);
        var host = new ReplaySeedHostServices(clock, [archive], new CmeFuturesMarketSessionCalendar(), seedCutoff: () => cutoff);
        var seeded = await host.ReadIndicatorSeedBarsAsync(source.Contract, TimeFrameType.FifteenSeconds);
        Assert.Equal(48, seeded.Length);
        Assert.All(seeded, bar => Assert.Equal(cutoff, bar.CalculatedAtUtc));
        Assert.Equal(clock.GetUtcNow().AddSeconds(-15), seeded[^1].IntervalEndUtc);
        cutoff = null;
        var current = await host.ReadIndicatorSeedBarsAsync(source.Contract, TimeFrameType.FifteenSeconds);
        Assert.Equal(clock.GetUtcNow(), current[^1].IntervalEndUtc);
        Assert.All(current, bar => Assert.Equal(clock.GetUtcNow(), bar.CalculatedAtUtc));
    }
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
