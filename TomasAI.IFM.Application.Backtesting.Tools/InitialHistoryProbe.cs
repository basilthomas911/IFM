using System.Runtime.CompilerServices;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;

/// <summary>Genuine archive-to-private-view-to-causal-replay qualification only.
/// No actor, strategy, database writer or emulator is started.</summary>
static class InitialHistoryProbe
{
    sealed record Archive(string Path, long Bytes, string Sha256, long CoverageStartNs, long CoverageEndNs);
    sealed record Manifest(string NativeLibrary, string NativeLibrarySha256, DateOnly ValueDate, string Dataset,
        string Contract, uint Instrument, ushort Publisher, long TickNanounits,
        long StartNs, long PublicationStartNs, long ExclusiveEndNs, Archive[] Archives);
    sealed class Sink : IReplayPublicationSink
    {
        internal long Count;
        public ValueTask DispatchAsync(LivePublication publication, ReplayGeneration generation,
            ReplayCausalBarrier.Work frame, CancellationToken physicalCancellation)
        { Count++; return ValueTask.CompletedTask; }
    }
    internal static async Task<int> RunAsync(string manifestPath, string reportPath)
    {
        var manifest = JsonSerializer.Deserialize<Manifest>(await File.ReadAllBytesAsync(manifestPath))
            ?? throw new InvalidDataException("Missing genuine initial-history manifest.");
        using var physical = new CancellationTokenSource(TimeSpan.FromMinutes(20), TimeProvider.System);
        var clock = new ReplayTimeProvider(ReplayInputMerge.ClockInstant(manifest.StartNs), new(Guid.NewGuid(), 1));
        var barrier = new ReplayCausalBarrier(clock.Identity);
        using var native = new NativeReplayEpoch(manifest.NativeLibrary, manifest.NativeLibrarySha256, clock.WorkerGenerationId,
            manifest.ValueDate, clock.GetUtcNow());
        await using var decoder = new NativeMarketDataRuntime(manifest.NativeLibrary);
        native.Register(manifest.Instrument, manifest.Publisher, manifest.Contract, manifest.TickNanounits, true);
        var files = manifest.Archives.Select((a, index) => new ReplayMbp10Archive("es-" + index, (uint)index + 1,
            a.Path, a.Bytes, a.Sha256, ReplayInputMerge.ClockInstant(a.CoverageStartNs), ReplayInputMerge.ClockInstant(a.CoverageEndNs))).ToArray();
        foreach (var file in files) native.RegisterSource(file.NativeSource, [manifest.Instrument]);
        var source = new ReplayMbp10ArchiveSource(decoder, manifest.Dataset, manifest.Instrument, manifest.Publisher, files);
        var sink = new Sink();
        using var market = new ReplayMarketState(clock, barrier, manifest.ValueDate,
            [new(manifest.Contract, manifest.Instrument, manifest.Publisher, MarketDataLane.FuturesGlbx)], sink);
        decimal volume = 0, priceVolume = 0; long originalTrades = 0;
        var start = ReplayInputMerge.ClockInstant(manifest.PublicationStartNs);
        var end = ReplayInputMerge.ClockInstant(manifest.ExclusiveEndNs);
        var receipt = await ReplayInitialHistoryPrimer.PrimeAsync(native, clock, barrier, market, source.SourceBindings,
            Observe(source.ReadRange(clock.GetUtcNow(), start, TimeSpan.FromMinutes(20))), start, TimeSpan.FromMinutes(15), physical.Token);
        if (sink.Count != 0) throw new InvalidDataException("Initial history reached the application sink.");
        Check();
        var historyInputs = receipt.NativeInputs; var historyVolume = volume; var historyPriceVolume = priceVolume;
        Console.WriteLine($"Quietly primed {historyInputs:N0} genuine records; verifying the causal business interval.");
        var registry = new ReplayCausalWorkRegistry(clock, barrier); registry.RequireFrames();
        var dispatcher = new NativeReplayFrameDispatcher(clock, barrier, native, market, source.SourceBindings,
            (time, _, _) => { time.DispatchDueTimers(); return ValueTask.CompletedTask; }, registry, receipt);
        var coordinator = new ReplayCoordinator<ReplayMarketFrame>(clock.Identity, clock, barrier, dispatcher, TimeSpan.FromMinutes(2));
        var completed = await coordinator.RunAsync(Observe(source.ReadRange(start, end, TimeSpan.FromMinutes(20))), end, physical.Token);
        Check();
        if (completed.InputFrames == 0 || sink.Count == 0) throw new InvalidDataException("No genuine post-history frame was processed.");
        await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(new { Status = "Passed",
            Scope = "GenuineArchiveQuietPrimingAndCausalNativeReplayOnly", NativeInitialHistoryInputs = historyInputs,
            InitialHistoryVolume = historyVolume, InitialHistoryPriceVolume = historyPriceVolume,
            completed.InputFrames, completed.TimerFrames, completed.EndedAtUtc, Publications = sink.Count,
            OriginalTrades = originalTrades, TotalVolume = volume, TotalPriceVolume = priceVolume,
            IndicatorActorsStarted = false, TradingWorkersStarted = false, PaidData = false }, new JsonSerializerOptions { WriteIndented = true }), physical.Token);
        Console.WriteLine("Passed genuine quiet warmup and source-identity/volume handoff; no historical strategy qualification claimed.");
        return 0;

        async IAsyncEnumerable<ReplayScheduledInput<ReplayMarketFrame>> Observe(IAsyncEnumerable<ReplayScheduledInput<ReplayMarketFrame>> input,
            [EnumeratorCancellation] CancellationToken token = default)
        {
            await foreach (var row in input.WithCancellation(token))
            {
                var frame = row.Payload;
                if ((frame.Presence & 2) != 0)
                {
                    if (frame.TradeFlags != 0 || frame.Price <= 0 || frame.TradeSize == 0 || frame.Action != (byte)'T')
                        throw new InvalidDataException("A genuine trade requires an explicit ineligible-source disposition.");
                    volume = checked(volume + frame.TradeSize); priceVolume += frame.Price / 1_000_000_000m * frame.TradeSize; originalTrades++;
                }
                yield return row;
            }
        }
        void Check()
        {
            if (!market.TryGetVwap(manifest.Contract, out var value) || value is null || !value.IsValid || !value.IsReplayComplete
                || value.CumulativeVolume != volume || value.CumulativePriceVolume != priceVolume
                || !market.TryGetSessionStatistics(manifest.Contract, out var session) || !session.HasVolume || session.Volume != volume)
                throw new InvalidDataException("Genuine source arithmetic disagrees with native quiet/history handoff volume and VWAP.");
        }
    }
}
