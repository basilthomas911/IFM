using System.Buffers.Binary;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesBbSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesEmaSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesBbSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesEmaSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Domain.Application.UnitTests;

/// <summary>Offline synthetic input qualification only. Independent DBN trade-to-close
/// folding feeds the actual owning EMA/BB and original ITI/monitor kernels. Native
/// file decoding is qualified separately; no actors, orders or financial fills run.</summary>
public sealed class ControlledEsDailyBusinessContinuationTests
{
    sealed class FixtureFactAttribute : FactAttribute
    { public FixtureFactAttribute() { if (Environment.GetEnvironmentVariable("IFM_CONTROLLED_ES_FIXTURES") is not { Length: > 0 }
        || Environment.GetEnvironmentVariable("IFM_CONTROLLED_ES_BASELINE") is not { Length: > 0 }) Skip = "Explicit synthetic baseline/candidate fixtures required."; } }
    static string Root(string name) => Environment.GetEnvironmentVariable(name)!;
    static readonly DateOnly Day = new(2026, 11, 4);
    static readonly string[] Kinds = ["morning-bull", "bull-fade", "bear-extension"];
    sealed record Tick(DateTimeOffset At, decimal Price, long Sequence);
    static async Task<ReplayEsDataset> Dataset(string root, string kind) => JsonSerializer.Deserialize<ReplayEsDataset>(
        await File.ReadAllBytesAsync(Path.Combine(root, kind, "SYNTHETIC-controlled-es-dataset-v1.json")))!;
    static async Task<Tick[]> Ticks(ReplayEsDataset dataset)
    {
        var archive = Assert.Single(dataset.MarketArchives);
        await using var verified = await VerifiedReplayArchive.OpenAsync(archive.Path, archive.Bytes, archive.Sha256, default);
        var bytes = await File.ReadAllBytesAsync(archive.Path);
        Assert.Equal("DBN", System.Text.Encoding.ASCII.GetString(bytes, 0, 3));
        Assert.Equal(0, (bytes.Length - 128) % 368);
        List<Tick> rows = [];
        for (var offset = 128; offset < bytes.Length; offset += 368)
        {
            Assert.Equal(92, bytes[offset]); Assert.Equal(10, bytes[offset + 1]);
            if (bytes[offset + 28] != (byte)'T') continue; // Quote-only books are never indicator/ITI trade observations.
            var at = DateTimeOffset.UnixEpoch.AddTicks(BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(offset + 8)) / 100);
            if (at < dataset.InitializationPublicationStartUtc) continue;
            rows.Add(new(at, BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(offset + 16)) / 1_000_000_000m,
                BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset + 44))));
        }
        return rows.ToArray();
    }

    [FixtureFact]
    public async Task Original_flat_business_closes_cool_Bollinger_but_candidate_remains_warm_through_every_closed_bar()
    {
        List<object> evidence = [];
        foreach (var kind in Kinds)
        foreach (var (frame, seconds) in new[] { (TimeFrameType.FifteenSeconds, 15), (TimeFrameType.OneMinute, 60) })
        {
            var baseline = await Check(Root("IFM_CONTROLLED_ES_BASELINE"), kind, frame, seconds);
            var candidate = await Check(Root("IFM_CONTROLLED_ES_FIXTURES"), kind, frame, seconds);
            Assert.Empty(candidate.Cold);
            if (frame == TimeFrameType.FifteenSeconds || kind == "bull-fade") Assert.NotEmpty(baseline.Cold);
            evidence.Add(new { Scenario = kind, Frame = frame.ToString(), OriginalColdCloses = baseline.Cold,
                CandidateColdCloses = candidate.Cold, CandidateBusinessBars = candidate.Bars });
        }
        if (Environment.GetEnvironmentVariable("IFM_CONTROLLED_BUSINESS_BB_REPORT") is { Length: > 0 } path)
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new { Scope = "Synthetic_IndependentClosedTradeBars_ActualEmaBbKernels_NotActorOrNativeBarProof", Cases = evidence }, new JsonSerializerOptions { WriteIndented = true }));
    }

    static async Task<(DateTimeOffset[] Cold, int Bars)> Check(string root, string kind, TimeFrameType frame, int seconds)
    {
        var dataset = await Dataset(root, kind);
        var clock = new ReplayTimeProvider(dataset.BusinessStartUtc, new(Guid.NewGuid(), 1));
        List<ReplayWarmupBarArchive> archives = [await ReplayWarmupBarArchive.OpenAsync(dataset.Warmup, clock, default)];
        foreach (var source in dataset.AdditionalWarmup ?? []) archives.Add(await ReplayWarmupBarArchive.OpenAsync(source.Prepared, clock, default));
        var seed = ReplayWarmupBarArchive.Merge(archives, clock).ReadSeed(dataset.Contract, frame, 48, false, new CmeFuturesMarketSessionCalendar());
        var series = MarketSeriesIdentity.ForFuturesSeries(new("ES", "calendar-front", "unadjusted", 1));
        FuturesEmaAccumulatorCheckpoint? ema = null; FuturesBbAccumulatorCheckpoint? bb = null;
        foreach (var item in seed) Apply(item with { MarketSeriesIdentity = series,
            ObservationId = FuturesTradeSessionBarId.Create(series, frame, item.IntervalEndUtc, item.LastSourceSequence) });
        List<DateTimeOffset> cold = []; var count = 0;
        foreach (var group in (await Ticks(dataset)).GroupBy(row => row.At.ToUnixTimeSeconds() / seconds))
        {
            var end = DateTimeOffset.FromUnixTimeSeconds((group.Key + 1) * seconds);
            if (end > dataset.BusinessExclusiveEndUtc) continue;
            var rows = group.ToArray(); var last = rows[^1];
            var observation = new FuturesTradeSessionBarReadModel { MarketSeriesIdentity = series,
                ObservationId = FuturesTradeSessionBarId.Create(series, frame, end, last.Sequence), ContractId = dataset.Contract, ValueDate = Day,
                TimeFrame = frame, IntervalStartUtc = end.AddSeconds(-seconds), IntervalEndUtc = end, Open = rows[0].Price,
                High = rows.Max(row => row.Price), Low = rows.Min(row => row.Price), Close = last.Price, Volume = rows.Length * 10,
                TradeCount = rows.Length, PriceVolumeSum = rows.Sum(row => row.Price * 10), FirstSourceSequence = rows[0].Sequence,
                LastSourceSequence = last.Sequence, FirstMarketEventUtc = rows[0].At, LastMarketEventUtc = last.At,
                CalculatedAtUtc = end, IsComplete = true, IsValid = true, CalculationVersion = "synthetic-independent-trade-fold-v1",
                CalculationMethod = MarketSignalCalculationMethod.ClosedObservation };
            var signal = Apply(observation); count++;
            if (!signal.IsWarm || signal.Width20 is not > 0 || signal.Width20Ratio is not > 0 || !signal.Metadata.IsValid) cold.Add(end);
        }
        return (cold.ToArray(), count);
        FuturesBbSignalReadModel Apply(FuturesTradeSessionBarReadModel observation)
        {
            var center = FuturesEmaAccumulator.Apply(ema, observation); ema = center.FuturesEmaCheckpoint;
            var result = FuturesBbAccumulator.Apply(bb, observation, center.FuturesEmaSignal!); bb = result.FuturesBbCheckpoint;
            return result.FuturesBbSignal!;
        }
    }

    [FixtureFact]
    public async Task Quiet_variance_preserves_original_detector_events_and_all_three_actual_monitor_exit_rules_have_a_price_path()
    {
        List<object> evidence = [];
        foreach (var kind in Kinds)
        {
            var dataset = await Dataset(Root("IFM_CONTROLLED_ES_FIXTURES"), kind);
            var baseline = await Dataset(Root("IFM_CONTROLLED_ES_BASELINE"), kind);
            var rows = await Ticks(dataset); var original = await Ticks(baseline);
            var threshold = kind == "bear-extension" ? 15 : 10;
            var priorEvents = Detect(original, threshold); var events = Detect(rows, threshold);
            Assert.Equal(priorEvents.Select(Key), events.Select(Key));
            var policy = kind == "morning-bull" ? EsDailyPolicyIds.Morning : kind == "bull-fade" ? EsDailyPolicyIds.BullFade : EsDailyPolicyIds.BearExtension;
            var entry = kind == "morning-bull"
                ? rows.First(row => row.At >= new DateTimeOffset(2026, 11, 4, 14, 33, 0, TimeSpan.Zero))
                : rows.First(row => events.Any(signal => signal.IntrinsicTime == row.At.UtcDateTime && signal.IntrinsicTimeMode == IntrinsicTimeModeType.TrendOvershootExtended));
            using var provenance = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(Root("IFM_CONTROLLED_ES_FIXTURES"), kind, "fixture-provenance-v1.json")));
            var passiveQuoteProbe = provenance.RootElement.TryGetProperty("AddedQuoteOnlyRecords", out _);
            // v6 declares an inward BBO probe for passive buy / outward probe for
            // passive sell. Native+EmulatorLedger separately verifies these fills.
            var fill = entry.Price - (passiveQuoteProbe ? kind == "morning-bull" ? .25m : 0 : kind == "morning-bull" ? 0 : .25m);
            var signalOrdinal = Array.IndexOf(rows, entry) + 1;
            var epoch = Guid.NewGuid();
            var target = kind == "bull-fade" ? (6000m + entry.Price) / 2 : kind == "morning-bull" ? (decimal?)6010.25m : null;
            var expectedEnd = new DateTime(2026, 11, 4, kind == "morning-bull" ? 16 : 20, 0, 0, DateTimeKind.Utc);
            var source = new EsDailyEntryEvidence { SessionId = new(Guid.NewGuid(), Day, dataset.Contract, "RawWithInitialBarCalibration.v1"),
                SourceEpoch = epoch, EntryWindowEndUtc = expectedEnd, FlattenAtUtc = new(2026, 11, 4, 20, 55, 0, DateTimeKind.Utc),
                Decision = new() { Id = Guid.NewGuid(), Policy = policy, Accepted = true, Threshold = threshold, TrailDistance = threshold,
                    TradeDirection = kind == "morning-bull" ? 1 : -1, WaveDirection = kind == "bear-extension" ? -1 : 1,
                    SignalOrdinal = signalOrdinal, SignalNs = Ns(entry.At), SignalPrice = entry.Price, SignalTarget = target } };
            var monitor = EsDailyMonitoring.Start(source, Guid.NewGuid(), fill, Ns(entry.At), signalOrdinal + 1, threshold, true, expectedEnd);
            Assert.Null(monitor.ExitReason);
            for (var i = signalOrdinal; i < rows.Length && monitor.ExitReason is null; i++)
            {
                var row = rows[i]; var signal = events.FirstOrDefault(value => value.IntrinsicTime == row.At.UtcDateTime);
                monitor = EsDailyMonitoring.Observe(monitor, new(epoch, dataset.Contract, Day, i + 1, Ns(row.At), row.Price, 10,
                    kind == "morning-bull" && signal?.IntrinsicTimeMode == IntrinsicTimeModeType.TrendOvershootExtended, 1));
            }
            Assert.Equal(kind == "morning-bull" ? "PLAN.ES_DAILY.NATIVE_EXTENSION" : "PLAN.ES_DAILY.PRICE_TARGET", monitor.ExitReason);
            Assert.True(monitor.ExitNs < Ns(dataset.BusinessExclusiveEndUtc));
            evidence.Add(new { Scenario = kind, HypotheticalBidAskFill = fill, Target = monitor.Target, monitor.TrailDistance,
                monitor.ExitReason, ExitUtc = DateTimeOffset.UnixEpoch.AddTicks(monitor.ExitNs!.Value / 100), PreservedDetectorEvents = events.Select(Key).ToArray() });
        }
        if (Environment.GetEnvironmentVariable("IFM_CONTROLLED_GEOMETRY_REPORT") is { Length: > 0 } path)
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new { Scope = "Synthetic_PureOriginalDetectorAndActualMonitorKernels_ConditionalOnEntry_NotActorFillProof", Cases = evidence }, new JsonSerializerOptions { WriteIndented = true }));
        static long Ns(DateTimeOffset at) => (at.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100;
        static object Key(FuturesItiSignalV2ReadModel item) => new { item.IntrinsicTime, item.IntrinsicPrice, item.IntrinsicTimeMode, item.IntrinsicTimeTrend, item.TrendExtreme, item.TrendReversal };
        static List<FuturesItiSignalV2ReadModel> Detect(Tick[] rows, int threshold)
        {
            List<FuturesItiSignalV2ReadModel> events = []; FuturesItiSignalV2ReadModel? state = null; var detector = new EsDailyOriginalAsymmetricDetector();
            foreach (var row in rows) if (detector.Advance("ES20261218", Day, row.At.UtcDateTime, (double)row.Price, threshold, state) is { } next)
                { events.Add(next); state = next; }
            return events;
        }
    }
}
