using System.Runtime.InteropServices;
using System.Security.Cryptography;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Replay;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

/// <summary>Independent standalone-decoder parity. Synthetic transport records
/// are explicit fixtures, never historical trades or financial acceptance.</summary>
public sealed class ReplayArchiveWindowParityTests
{
    static readonly DateTimeOffset Start = new(2026, 11, 4, 14, 0, 0, TimeSpan.Zero);
    sealed class CandidateFactAttribute : FactAttribute
    {
        public CandidateFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_ARCHIVE_WINDOW_PROCESS") is not { Length: > 0 }
                || BaselinePath() is not { Length: > 0 })
                Skip = "Requires explicit immutable old and candidate standalone executables.";
        }
    }
    static string? BaselinePath() => Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_ARCHIVE_WINDOW_BASELINE_PROCESS")
        is { Length: > 0 } path ? path : Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_PROCESS");
    static ReplayLocalFile Program(string variable)
    {
        var path = variable == "IFM_TEST_REPLAY_PROCESS" ? BaselinePath()! : Environment.GetEnvironmentVariable(variable)!;
        return new(path, new FileInfo(path).Length, Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))));
    }
    static long Ns(int second) => (Start.AddSeconds(second).UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100;
    static byte[] Archive()
    {
        using var bytes = new MemoryStream(); using var writer = new BinaryWriter(bytes);
        writer.Write("DBN\x03"u8); writer.Write(120u);
        var dataset = new byte[16]; "GLBX.MDP3"u8.CopyTo(dataset); writer.Write(dataset);
        writer.Write((ushort)2); writer.Write(1ul); writer.Write(ulong.MaxValue); writer.Write(0ul);
        writer.Write((byte)255); writer.Write((byte)0); writer.Write((byte)0); writer.Write((ushort)71);
        writer.Write(new byte[53]); for (var i = 0; i < 5; i++) writer.Write(0u);
        for (var i = 1; i <= 10; i++)
        {
            // Provider clocks regress on row5. Availability normalization must
            // still match the old decoder, with original ordinals unchanged.
            var eventNs = i == 5 ? Ns(2) : Ns(i);
            var receiveNs = i == 5 ? Ns(3) : Ns(i) + 5;
            writer.Write((byte)92); writer.Write((byte)10); writer.Write((ushort)1); writer.Write(42u);
            writer.Write((ulong)eventNs); writer.Write(7_400_000_000_000L); writer.Write(2u);
            writer.Write((byte)(i % 2 == 0 ? 'T' : 'A')); writer.Write((byte)'B'); writer.Write((byte)128); writer.Write((byte)0);
            writer.Write((ulong)receiveNs); writer.Write(0); writer.Write((uint)(100 + i));
            for (var level = 0; level < 10; level++)
            { writer.Write(7_399_750_000_000L); writer.Write(7_400_000_000_000L); writer.Write(5u); writer.Write(7u); writer.Write(1u); writer.Write(1u); }
        }
        return bytes.ToArray();
    }
    static string Digest<T>(T[] rows) where T : unmanaged
        => Convert.ToHexStringLower(SHA256.HashData(MemoryMarshal.AsBytes(rows.AsSpan())));

    [CandidateFact]
    public async Task CandidateWindowExactlyMatchesOldManagedFilterIncludingBackwardProviderTimesAndNativeOutputs()
    {
        var root = Path.Combine(Path.GetTempPath(), "ifm-independent-range-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        var run = Guid.NewGuid(); var generation = Guid.NewGuid(); var bytes = Archive();
        var path = Path.Combine(root, "SYNTHETIC-range.dbn"); await File.WriteAllBytesAsync(path, bytes);
        var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
        try
        {
            var baseline = await Decode("IFM_TEST_REPLAY_PROCESS", null);
            Assert.Equal(10, baseline.Length);
            foreach (var bounds in new[] { (Ns(3) + 5, Ns(8) + 5), (Ns(4) + 5, Ns(4) + 6), (Ns(10) + 6, Ns(11)), (Ns(1), Ns(11)) })
            {
                var expected = baseline.Where(row => row.AvailableNs >= bounds.Item1 && row.AvailableNs < bounds.Item2).ToArray();
                var actual = await Decode("IFM_TEST_REPLAY_ARCHIVE_WINDOW_PROCESS", new(bounds.Item1, bounds.Item2, 42, 1));
                Assert.Equal(expected.Select(row => row.Ordinal), actual.Select(row => row.Ordinal));
                Assert.Equal(Digest(expected), Digest(actual));
                Assert.Equal(await Apply("IFM_TEST_REPLAY_PROCESS", expected), await Apply("IFM_TEST_REPLAY_ARCHIVE_WINDOW_PROCESS", actual));
            }
        }
        finally { Directory.Delete(root, true); }

        async Task<ReplayMarketFrame[]> Decode(string variable, ReplayArchiveWindow? window)
        {
            var dir = Path.Combine(root, Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
            await using var child = new BacktestingFileReplayProcess(Program(variable), dir, run, 1, generation, new(2026, 11, 4), Start, TimeSpan.FromSeconds(10));
            await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var reader = window is null ? child.ReadReplayMbp10Async(input, path, bytes.Length, sha, "GLBX.MDP3", 1, TimeSpan.FromSeconds(10))
                : child.ReadReplayMbp10RangeAsync(input, path, bytes.Length, sha, "GLBX.MDP3", 1, window, TimeSpan.FromSeconds(10));
            var rows = new List<ReplayMarketFrame>();
            await foreach (var row in reader) rows.Add(row);
            return rows.ToArray();
        }
        async Task<string> Apply(string variable, ReplayMarketFrame[] rows)
        {
            var dir = Path.Combine(root, Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
            await using var child = new BacktestingFileReplayProcess(Program(variable), dir, run, 1, generation, new(2026, 11, 4), Start, TimeSpan.FromSeconds(10));
            child.Register(42, 1, "ES20261218", 250_000_000, true); child.RegisterSource(1, [42]); child.CompleteWarmup(42);
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); ulong sequence = 0;
            foreach (var row in rows)
            {
                var input = row; input.Sequence = ++sequence;
                child.AdvanceClock(ReplayInputMerge.ClockInstant(input.AvailableNs));
                var output = child.Apply(input);
                for (var i = 0; i < output.Count; i++)
                {
                    var values = new[] { i == 0 ? output.First : output.Second };
                    digest.AppendData(MemoryMarshal.AsBytes(values.AsSpan()));
                }
                child.Acknowledge(sequence);
            }
            return Convert.ToHexStringLower(digest.GetHashAndReset());
        }
    }
    [CandidateFact]
    public async Task CandidateRejectsForeignMappingInDiscardedPrefixAndAtFirstExclusiveEndRecord()
    {
        foreach (var row in new[] { 0, 7 })
        {
            var root = Path.Combine(Path.GetTempPath(), "ifm-window-foreign-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
            try
            {
                var bytes = Archive();
                // DBN header is128bytes; each MBP10record368bytes; instrument
                // is offset4 in its original record header.
                System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(128 + row * 368 + 4, 4), 99);
                var path = Path.Combine(root, "SYNTHETIC-foreign.dbn"); await File.WriteAllBytesAsync(path, bytes);
                await using var child = new BacktestingFileReplayProcess(Program("IFM_TEST_REPLAY_ARCHIVE_WINDOW_PROCESS"), root,
                    Guid.NewGuid(), 1, Guid.NewGuid(), new(2026, 11, 4), Start, TimeSpan.FromSeconds(10));
                await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                var error = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                {
                    await foreach (var ignored in child.ReadReplayMbp10RangeAsync(input, path, bytes.Length,
                        Convert.ToHexStringLower(SHA256.HashData(bytes)), "GLBX.MDP3", 1,
                        new(Ns(3) + 5, Ns(8) + 5, 42, 1), TimeSpan.FromSeconds(10))) { }
                });
                Assert.Equal("REPLAY.PROCESS.ARCHIVE_DECODE_FAILED", error.Message);
            }
            finally { Directory.Delete(root, true); }
        }
    }

    sealed class GenuineWindowFactAttribute : FactAttribute
    {
        public GenuineWindowFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_ARCHIVE_WINDOW_PROCESS") is not { Length: > 0 }
                || Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_ARCHIVE_WINDOW_GENUINE_DATASET") is not { Length: > 0 }
                || Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_ARCHIVE_WINDOW_REPORT") is not { Length: > 0 })
                Skip = "Requires explicit original five-second archive, immutable old/candidate binaries and report.";
        }
    }
    [GenuineWindowFact]
    public async Task OriginalFiveSecondWindowPreservesAll245FramesAnd20BusinessTradesAfterIdenticalPrivateWarmup()
    {
        var datasetPath = Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_ARCHIVE_WINDOW_GENUINE_DATASET")!;
        var dataset = System.Text.Json.JsonSerializer.Deserialize<ReplayEsDataset>(await File.ReadAllBytesAsync(datasetPath))!;
        Assert.Equal(TimeSpan.FromSeconds(5), dataset.BusinessExclusiveEndUtc - dataset.BusinessStartUtc);
        Assert.Equal("e7ad0b1d22cf90ff498d06313097c3ef33788bed06013d0a134dd5379e96f3cf", dataset.ReplayExecutable!.Sha256);
        var archive = Assert.Single(dataset.MarketArchives, a => a.CoverageStartUtc <= dataset.InitialHistoryStartUtc && a.CoverageExclusiveEndUtc >= dataset.BusinessExclusiveEndUtc);
        var root = Path.Combine(Path.GetTempPath(), "ifm-original-five-second-range-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        var run = Guid.NewGuid(); var generation = Guid.NewGuid();
        long Nano(DateTimeOffset value) => (value.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100;
        var from = Nano(dataset.InitialHistoryStartUtc); var business = Nano(dataset.BusinessStartUtc); var end = Nano(dataset.BusinessExclusiveEndUtc);
        try
        {
            var old = await Read(dataset.ReplayExecutable, false);
            var candidateProgram = Program("IFM_TEST_REPLAY_ARCHIVE_WINDOW_PROCESS");
            var candidate = await Read(candidateProgram, true);
            Assert.Equal(Digest(old), Digest(candidate));
            var originalBusiness = old.Where(row => row.AvailableNs >= business).ToArray();
            var actualBusiness = candidate.Where(row => row.AvailableNs >= business).ToArray();
            Assert.Equal(245, originalBusiness.Length); Assert.Equal(Digest(originalBusiness), Digest(actualBusiness));
            var baseline = await Replay(dataset.ReplayExecutable, old);
            var filtered = await Replay(candidateProgram, candidate);
            Assert.Equal(baseline, filtered); Assert.Equal(20, baseline.Trades);
            await File.WriteAllTextAsync(Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_ARCHIVE_WINDOW_REPORT")!, System.Text.Json.JsonSerializer.Serialize(new
            {
                Scope = "ActualOriginalBoundedDecoderAndNativeParity_NotFullActorOrFinancialAcceptance",
                OriginalEngine = dataset.ReplayExecutable, CandidateEngine = candidateProgram,
                SourceArchive = archive, dataset.InitialHistoryStartUtc, dataset.InitializationPublicationStartUtc,
                dataset.BusinessStartUtc, dataset.BusinessExclusiveEndUtc, PrivateWarmupAndBusinessFrames = old.Length,
                BusinessFrames = originalBusiness.Length, RawFrameSha256 = Digest(old), BusinessRawFrameSha256 = Digest(originalBusiness),
                BusinessNativePublicationSha256 = baseline.Digest, BusinessNativeTrades = baseline.Trades,
                NoPublicLifecycle = true, NoDatabaseWrites = true, CoreIndicatorParityQualified = false, FinancialParityQualified = false
            }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        }
        finally { Directory.Delete(root, true); }

        async Task<ReplayMarketFrame[]> Read(ReplayLocalFile program, bool bounded)
        {
            var dir = Path.Combine(root, Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
            await using var child = new BacktestingFileReplayProcess(program, dir, run, 1, generation, dataset.ValueDate, dataset.InitialHistoryStartUtc, TimeSpan.FromMinutes(2));
            await using var input = await VerifiedReplayArchive.OpenAsync(archive.Path, archive.Bytes, archive.Sha256, default);
            var rows = new List<ReplayMarketFrame>();
            var stream = bounded
                ? child.ReadReplayMbp10RangeAsync(input.Input, archive.Path, archive.Bytes, archive.Sha256, "GLBX.MDP3", archive.NativeSource,
                    new(from, end, dataset.Instrument, dataset.Publisher), TimeSpan.FromMinutes(2))
                : child.ReadReplayMbp10Async(input.Input, archive.Path, archive.Bytes, archive.Sha256, "GLBX.MDP3", archive.NativeSource, TimeSpan.FromMinutes(2));
            await foreach (var row in stream)
            {
                if (row.AvailableNs >= end) break;
                if (row.AvailableNs < from) continue;
                Assert.Equal(dataset.Instrument, row.Instrument); Assert.Equal(dataset.Publisher, row.Publisher); Assert.Equal((ushort)2, row.Schema);
                rows.Add(row); Assert.True(rows.Count <= 100000, "Bounded five-minute private initialization prefix exceeded explicit test retention limit.");
            }
            return rows.ToArray();
        }
        async Task<(string Digest, int Trades)> Replay(ReplayLocalFile program, ReplayMarketFrame[] rows)
        {
            var dir = Path.Combine(root, Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
            await using var child = new BacktestingFileReplayProcess(program, dir, run, 1, generation, dataset.ValueDate, dataset.InitialHistoryStartUtc, TimeSpan.FromMinutes(2));
            child.Register(dataset.Instrument, dataset.Publisher, dataset.Contract, 250_000_000, true);
            child.RegisterSource(archive.NativeSource, [dataset.Instrument]);
            var suffix = Nano(dataset.InitializationPublicationStartUtc!.Value); var warm = true; ulong sequence = 0; var trades = 0;
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (var row in rows)
            {
                var raw = row;
                if (warm && raw.AvailableNs >= suffix) { child.CompleteWarmup(dataset.Instrument); warm = false; }
                raw.Sequence = ++sequence; raw.Warmup = warm ? (byte)1 : (byte)0;
                child.AdvanceClock(ReplayInputMerge.ClockInstant(raw.AvailableNs)); var output = child.Apply(raw);
                if (raw.AvailableNs >= business)
                {
                    for (var i = 0; i < output.Count; i++)
                    {
                        var publication = i == 0 ? output.First : output.Second;
                        if (publication.Source.Kind == 2) trades++;
                        var values = new[] { publication }; digest.AppendData(MemoryMarshal.AsBytes(values.AsSpan()));
                    }
                }
                child.Acknowledge(sequence);
            }
            Assert.False(warm); return (Convert.ToHexStringLower(digest.GetHashAndReset()), trades);
        }
    }

}
