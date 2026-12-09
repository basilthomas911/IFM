using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;

/// <summary>Read-only real archive/book qualification. Starts no actor, strategy,
/// database writer or broker; this is explicitly not P4/P7 trading evidence.</summary>
static class ArchiveReplayProbe
{
    sealed record Archive(string Path, long Bytes, string Sha256, long CoverageStartNs, long CoverageEndNs);
    sealed record Manifest(string NativeLibrary, string NativeLibrarySha256, DateOnly ValueDate,
        string Dataset, string Contract, uint Instrument, ushort Publisher, long TickNanounits,
        long StartNs, long PublicationStartNs, long ExclusiveEndNs, Archive[] Archives);

    internal static async Task<int> RunAsync(string manifestPath, string reportPath)
    {
        var timer = Stopwatch.StartNew();
        var manifestBytes = await File.ReadAllBytesAsync(manifestPath);
        var manifest = JsonSerializer.Deserialize<Manifest>(manifestBytes) ?? throw new InvalidDataException("Missing replay manifest.");
        if (manifest.StartNs <= 0 || manifest.StartNs >= manifest.PublicationStartNs || manifest.PublicationStartNs >= manifest.ExclusiveEndNs ||
            manifest.Archives.Length is < 1 or > 32) throw new InvalidDataException("Invalid frozen replay interval.");
        var coverage = manifest.StartNs;
        foreach (var archive in manifest.Archives)
        {
            if (archive.CoverageStartNs > coverage || archive.CoverageEndNs <= coverage) throw new InvalidDataException("Frozen source coverage has a gap or duplicate interval.");
            coverage = archive.CoverageEndNs;
        }
        if (coverage < manifest.ExclusiveEndNs) throw new InvalidDataException("Frozen sources do not cover the requested interval.");
        var generation = Guid.NewGuid();
        using var physical = new CancellationTokenSource(TimeSpan.FromMinutes(30), TimeProvider.System);
        using var epoch = new NativeReplayEpoch(manifest.NativeLibrary, manifest.NativeLibrarySha256, generation,
            manifest.ValueDate, ReplayInputMerge.ClockInstant(manifest.StartNs));
        epoch.Register(manifest.Instrument, manifest.Publisher, manifest.Contract, manifest.TickNanounits, true);
        for (var index = 0; index < manifest.Archives.Length; index++) epoch.RegisterSource((uint)index + 1, [manifest.Instrument]);
        await using var decoder = new NativeMarketDataRuntime(manifest.NativeLibrary);
        long decoded = 0, admitted = 0, warmupFrames = 0, published = 0, trades = 0;
        long expectedVolume = 0;
        decimal expectedPriceVolume = 0;
        bool completedWarmup = false;
        long? previousAvailability = null;
        ReplayPublications? lastTrade = null;
        for (var index = 0; index < manifest.Archives.Length; index++)
        {
            var archive = manifest.Archives[index];
            await using var verified = await VerifiedReplayArchive.OpenAsync(archive.Path, archive.Bytes, archive.Sha256, physical.Token);
            await foreach (var raw in decoder.ReadReplayMbp10Async(verified.Input, manifest.Dataset, (uint)index + 1, TimeSpan.FromMinutes(30), physical.Token))
            {
                decoded++;
                if (raw.AvailableNs < manifest.StartNs || raw.AvailableNs >= manifest.ExclusiveEndNs) continue;
                if (raw.Instrument != manifest.Instrument || raw.Publisher != manifest.Publisher || raw.Schema != 2 ||
                    raw.AvailableNs < previousAvailability) throw new InvalidDataException("Replay source identity/order differs from manifest.");
                previousAvailability = raw.AvailableNs;
                var frame = raw; frame.Sequence = checked((ulong)++admitted);
                frame.Warmup = raw.AvailableNs < manifest.PublicationStartNs ? (byte)1 : (byte)0;
                epoch.AdvanceClock(ReplayInputMerge.ClockInstant(raw.AvailableNs));
                if (frame.Warmup == 0 && !completedWarmup) { epoch.CompleteWarmup(manifest.Instrument); completedWarmup = true; }
                var output = epoch.Apply(frame);
                if (frame.Warmup == 1) { warmupFrames++; if (output.Count != 0) throw new InvalidDataException("Warmup unexpectedly published."); }
                published += output.Count;
                if ((frame.Presence & 2) != 0)
                {
                    // Independent arithmetic over original execution facts. No
                    // price movement/coalescing rule may drop executed volume.
                    if (frame.TradeFlags != 0 || frame.Price <= 0 || frame.TradeSize == 0 || frame.Action != (byte)'T')
                        throw new InvalidDataException("Fixture contains an ineligible trade requiring an explicit expected-data disposition.");
                    expectedVolume = checked(expectedVolume + frame.TradeSize);
                    expectedPriceVolume += frame.Price / 1_000_000_000m * frame.TradeSize;
                    trades++;
                    if (output.Count != 0)
                    {
                        CheckVwap(output, manifest.Contract, expectedVolume, expectedPriceVolume);
                        lastTrade = output;
                    }
                }
                epoch.Acknowledge(frame.Sequence); // No downstream application work exists in this read-only probe.
                if (admitted % 1_000_000 == 0) Console.WriteLine($"Verified {admitted:N0} source frames through the offline native book.");
            }
        }
        if (!completedWarmup || lastTrade is null || warmupFrames == 0) throw new InvalidDataException("Fixture did not exercise both consumed history and later publications.");
        CheckVwap(lastTrade.Value, manifest.Contract, expectedVolume, expectedPriceVolume);
        epoch.StopAdmission();
        var report = new { Status = "Passed", Scope = "NativeArchiveAndBookOnly", HistoricalStrategyQualified = false,
            TradingWorkersStarted = false, BrokerStarted = false, PaidData = false, Generation = generation,
            ManifestSha256 = Convert.ToHexStringLower(SHA256.HashData(manifestBytes)), manifest.NativeLibrarySha256,
            DecodedFrames = decoded, AdmittedFrames = admitted, WarmupFrames = warmupFrames, Publications = published,
            OriginalTrades = trades, VerifiedVolume = expectedVolume, VerifiedPriceVolume = expectedPriceVolume,
            Seconds = timer.Elapsed.TotalSeconds };
        await File.WriteAllTextAsync(Path.GetFullPath(reportPath), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("Passed real archive/native book qualification; no historical strategy or broker was exercised.");
        return 0;
    }

    static void CheckVwap(ReplayPublications output, string contract, long volume, decimal priceVolume)
    {
        var trade = output.Count == 2 ? output.Second : output.First;
        var present = trade.TryGetVwap(out var vwap);
        if (trade.Source.Kind != 2 || !present || vwap is null || !vwap.IsValid || !vwap.IsReplayComplete ||
            vwap.CumulativeVolume != volume || vwap.CumulativePriceVolume != priceVolume)
            throw new InvalidDataException($"Native VWAP disagrees with original trade facts: expected volume={volume}, price-volume={priceVolume}; " +
                $"actual volume={vwap?.CumulativeVolume}, price-volume={vwap?.CumulativePriceVolume}, valid={vwap?.IsValid}, replay-complete={vwap?.IsReplayComplete}, reason={vwap?.InvalidReason}, ordinal={vwap?.LastTradeOrdinal}.");
        if (!trade.TryGetSessionStatistics(contract, out var session) || !session.HasVolume || session.Volume != volume)
            throw new InvalidDataException($"Native session volume {session.Volume} disagrees with original executions {volume}.");
    }
}
