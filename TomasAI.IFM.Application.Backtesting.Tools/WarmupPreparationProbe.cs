using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;

/// <summary>Read-only archive/completed-bar preparation proof. No indicator actor,
/// business startup, database writer, strategy or emulator is started.</summary>
static class WarmupPreparationProbe
{
    sealed record Manifest(string OriginalArchive, long OriginalBytes, DateTimeOffset AsOfUtc, ReplayWarmupBarSource Source,
        IReadOnlyList<ReplayWarmupDependency>? AdditionalWarmup = null);
    internal static async Task<int> RunAsync(string manifestPath, string reportPath)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(2), TimeProvider.System);
        var manifest = JsonSerializer.Deserialize<Manifest>(await File.ReadAllBytesAsync(manifestPath, stop.Token))
            ?? throw new InvalidDataException("Missing warmup proof manifest.");
        await using var original = await VerifiedReplayArchive.OpenAsync(manifest.OriginalArchive, manifest.OriginalBytes,
            manifest.Source.SourceSha256, stop.Token);
        var clock = new ReplayTimeProvider(manifest.AsOfUtc, new(Guid.NewGuid(), 1));
        var source = await ReplayWarmupBarArchive.OpenAsync(manifest.Source, clock, stop.Token);
        if (manifest.AdditionalWarmup is { Count: > 0 } additional)
        {
            List<ReplayWarmupBarArchive> archives = [source];
            foreach (var dependency in additional)
            {
                if (dependency.Original.Sha256 != dependency.Prepared.SourceSha256) throw new InvalidDataException("Warmup dependency original mismatch.");
                await using var dependencyOriginal = await VerifiedReplayArchive.OpenAsync(dependency.Original.Path,
                    dependency.Original.Bytes, dependency.Original.Sha256, stop.Token);
                archives.Add(await ReplayWarmupBarArchive.OpenAsync(dependency.Prepared, clock, stop.Token));
            }
            source = ReplayWarmupBarArchive.Merge(archives, clock);
        }
        var calendar = new CmeFuturesMarketSessionCalendar();
        var ema = source.ReadSeed(manifest.Source.Contract, TimeFrameType.FiveMinutes, 200, true, calendar);
        var atr = source.ReadSeed(manifest.Source.Contract, TimeFrameType.FiveMinutes, 48, false, calendar);
        var adx = source.ReadSeed(manifest.Source.Contract, TimeFrameType.OneMinute, 48, false, calendar);
        var broader = manifest.AdditionalWarmup is { Count: > 0 }
            ? new[] { TimeFrameType.FifteenSeconds, TimeFrameType.FifteenMinutes, TimeFrameType.OneHour, TimeFrameType.FourHours }
                .Select(frame => new { Frame = frame, Bars = source.ReadSeed(manifest.Source.Contract, frame, 48, false, calendar) }).ToArray()
            : [];
        if (ema.Length != 200 || atr.Length != 48 || adx.Length != 48 || ema.Concat(atr).Concat(adx)
            .Any(bar => bar.IntervalEndUtc > manifest.AsOfUtc || !bar.IsComplete || !bar.IsValid
                || bar.TradeCount != 0 || bar.PriceVolumeSum != 0))
            throw new InvalidDataException("Local minute warmup differs from completed native Host seed semantics.");
        var report = new { Status = "Passed", Scope = "LocalOriginalOhlcvAndSharedSeedProjectionOnly", manifest.AsOfUtc,
            source.SourceRows, source.MinuteCount, source.HasCapturedReceiveTimestamp,
            source.Source.OriginalBarSeconds,
            source.Source.SourceSha256, source.Source.PreparedSha256,
            Sources = source.Sources, BroaderIntervals = broader.Select(item => new { item.Frame, Count = item.Bars.Length,
                First = item.Bars[0].IntervalStartUtc, Last = item.Bars[^1].IntervalEndUtc,
                CapturedTradeCount = item.Bars.Sum(bar => bar.TradeCount), ExactPriceVolume = item.Bars.Sum(bar => bar.PriceVolumeSum) }),
            EmaFiveMinuteBars = ema.Length, AtrFiveMinuteBars = atr.Length, AdxOneMinuteBars = adx.Length,
            FirstEmaBar = ema[0], LastEmaBar = ema[^1], LastAtrBar = atr[^1], LastAdxBar = adx[^1],
            IndicatorActorsStarted = false, TradingWorkersStarted = false, PaidData = false };
        await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }), stop.Token);
        Console.WriteLine("Passed genuine original-minute warmup preparation; indicator actor readiness remains separate.");
        return 0;
    }
}
