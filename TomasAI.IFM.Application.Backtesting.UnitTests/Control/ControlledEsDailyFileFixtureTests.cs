using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Databento.Historical;

namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;

/// <summary>Only offline synthetic DBN/seed decode, clock, native projection and ACK mechanics.
/// Does not start actors/databases or qualify a strategy trade, history or profitability.</summary>
public sealed class ControlledEsDailyFileFixtureTests
{
    sealed class ControlledFactAttribute : FactAttribute
    { public ControlledFactAttribute() { if (Environment.GetEnvironmentVariable("IFM_CONTROLLED_ES_FIXTURES") is not { Length: > 0 }) Skip = "Explicit labelled synthetic file fixtures required."; } }

    [ControlledFact]
    public async Task Controlled_warmup_supplies_actual_declared_second_and_minute_resolution_for_every_required_seed_frame()
    {
        using var fixtures = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(Environment.GetEnvironmentVariable("IFM_CONTROLLED_ES_FIXTURES")!, "CONTROLLED-NOT-HISTORICAL.json")));
        foreach (var entry in fixtures.RootElement.EnumerateArray())
        {
            var dataset = JsonSerializer.Deserialize<ReplayEsDataset>(await File.ReadAllBytesAsync(entry.GetProperty("Dataset").GetProperty("Path").GetString()!))!;
            var clock = new ReplayTimeProvider(dataset.BusinessStartUtc, new(Guid.NewGuid(), 1));
            List<ReplayWarmupBarArchive> archives = [await ReplayWarmupBarArchive.OpenAsync(dataset.Warmup, clock, default)];
            foreach (var dependency in dataset.AdditionalWarmup ?? [])
            {
                await using var original = await VerifiedReplayArchive.OpenAsync(dependency.Original.Path, dependency.Original.Bytes, dependency.Original.Sha256, default);
                archives.Add(await ReplayWarmupBarArchive.OpenAsync(dependency.Prepared, clock, default));
            }
            var warmup = ReplayWarmupBarArchive.Merge(archives, clock);
            Assert.Contains(warmup.Sources, source => source.OriginalBarSeconds == 1);
            Assert.False(warmup.HasCapturedReceiveTimestamp);
            var emaSeed = warmup.ReadSeed(dataset.Contract, TimeFrameType.FiveMinutes, 300, true, new CmeFuturesMarketSessionCalendar());
            Assert.Equal(300, emaSeed.Length);
            Assert.True(emaSeed[^1].IntervalEndUtc <= clock.GetUtcNow());
            foreach (var frame in new[] { TimeFrameType.FifteenSeconds, TimeFrameType.OneMinute, TimeFrameType.FiveMinutes,
                TimeFrameType.FifteenMinutes, TimeFrameType.OneHour, TimeFrameType.FourHours })
            {
                var bars = warmup.ReadSeed(dataset.Contract, frame, 48, false, new CmeFuturesMarketSessionCalendar());
                Assert.Equal(48, bars.Length);
                Assert.All(bars, bar => { Assert.True(bar.IsComplete && bar.IsValid); Assert.True(bar.IntervalEndUtc <= clock.GetUtcNow()); });
                Assert.True(bars[^1].IntervalEndUtc > dataset.BusinessStartUtc.AddHours(-4));
            }
        }
    }

    [ControlledFact]
    public async Task All_three_controlled_files_decode_original_binary_records_and_project_through_actual_child()
    {
        var manifest = Path.Combine(Environment.GetEnvironmentVariable("IFM_CONTROLLED_ES_FIXTURES")!, "CONTROLLED-NOT-HISTORICAL.json");
        using var fixtures = JsonDocument.Parse(await File.ReadAllBytesAsync(manifest));
        var reports = new List<object>();
        foreach (var entry in fixtures.RootElement.EnumerateArray())
        {
            Assert.True(entry.GetProperty("MarketSynthetic").GetBoolean()); Assert.True(entry.GetProperty("WarmupSynthetic").GetBoolean());
            Assert.False(entry.GetProperty("PolicyRetuned").GetBoolean());
            var path = entry.GetProperty("Dataset").GetProperty("Path").GetString()!;
            var dataset = JsonSerializer.Deserialize<ReplayEsDataset>(await File.ReadAllBytesAsync(path))!;
            var clock = new ReplayTimeProvider(dataset.InitialHistoryStartUtc, new(Guid.NewGuid(), 1));
            await using var warmupFile = await VerifiedReplayArchive.OpenAsync(dataset.OriginalWarmup.Path,
                dataset.OriginalWarmup.Bytes, dataset.OriginalWarmup.Sha256, default);
            var warmup = await ReplayWarmupBarArchive.OpenAsync(dataset.Warmup, clock, default);
            Assert.Equal(entry.GetProperty("WarmupBars").GetInt32(), warmup.SourceRows);
            Assert.False(warmup.HasCapturedReceiveTimestamp);
            var temporary = Path.Combine(Path.GetTempPath(), "controlled-es-native-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temporary);
            try
            {
                await using var child = new BacktestingFileReplayProcess(dataset.ReplayExecutable!, temporary,
                    clock.Identity.RunId, 1, clock.WorkerGenerationId, dataset.ValueDate, clock.GetUtcNow(), TimeSpan.FromMinutes(1), default,
                    initialSessionEpoch: clock.WorkerGenerationId);
                child.Register(dataset.Instrument, dataset.Publisher, dataset.Contract, 250_000_000, true);
                child.RegisterSource(1, [dataset.Instrument]); child.CompleteWarmup(dataset.Instrument);
                var archive = Assert.Single(dataset.MarketArchives);
                await using var original = await VerifiedReplayArchive.OpenAsync(archive.Path, archive.Bytes, archive.Sha256, default);
                ulong count = 0; var quotes = 0; var trades = 0; long previous = 0;
                await foreach (var row in child.ReadReplayMbp10Async(original.Input, archive.Path, archive.Bytes, archive.Sha256,
                    "GLBX.MDP3", 1, TimeSpan.FromSeconds(5)))
                {
                    Assert.Equal(dataset.Instrument, row.Instrument); Assert.Equal(dataset.Publisher, row.Publisher);
                    Assert.Equal(2u, row.Schema); Assert.True(row.AvailableNs > previous); previous = row.AvailableNs;
                    Assert.True(row.Bid > 0 && row.Ask - row.Bid == 250_000_000);
                    var isTrade = (row.Presence & 2) != 0;
                    Assert.Equal(isTrade, row.TradeSize > 0);
                    var now = ReplayInputMerge.ClockInstant(row.AvailableNs); clock.AdvanceClockTo(now); child.AdvanceClock(now);
                    var input = row; input.Sequence = ++count; var batch = child.Apply(input); Assert.Equal(isTrade ? 2u : 1u, batch.Count); child.Acknowledge(count);
                    if ((row.Presence & 1) != 0) quotes++; if ((row.Presence & 2) != 0) trades++;
                }
                Assert.Equal(entry.GetProperty("MarketRecords").GetUInt64(), count); Assert.Equal((int)count, quotes);
                var expectedQuotesOnly = entry.TryGetProperty("AddedQuoteOnlyRecords", out var added) ? added.GetInt32() : 0;
                Assert.Equal(quotes - expectedQuotesOnly, trades);
                reports.Add(new { Scenario = entry.GetProperty("Scenario").GetString(), Frames = count, Quotes = quotes, Trades = trades,
                    Source = archive.Sha256, SeedBars = warmup.SourceRows, Engine = dataset.ReplayExecutable!.Sha256 });
            }
            finally { Directory.Delete(temporary, true); }
        }
        var report = Environment.GetEnvironmentVariable("IFM_CONTROLLED_ES_NATIVE_REPORT");
        if (report is not null) await File.WriteAllTextAsync(report, JsonSerializer.Serialize(new
        { Scope = "SYNTHETIC_OFFLINE_NATIVE_COMPONENT_NOT_STRATEGY_EXECUTION", Cases = reports, ActorMessages = 0, DatabaseWrites = 0, PaidData = false }, new JsonSerializerOptions { WriteIndented = true }));
    }
}
