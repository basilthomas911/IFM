using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Replay;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ReplayArchiveWindowSelectionTests
{
    sealed class LegacyProcessFactAttribute : FactAttribute
    {
        public LegacyProcessFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_SESSION_PROCESS") is not { Length: > 0 })
                Skip = "Requires the explicit immutable legacy session executable.";
        }
    }
    static readonly DateTimeOffset Start = new(2026, 11, 4, 14, 0, 0, TimeSpan.Zero);
    static long Ns(DateTimeOffset value) => (value.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100;
    sealed class Decoder(bool supported) : IReplayRangeArchiveDecoder
    {
        public bool SupportsArchiveWindow => supported;
        public int LegacyCalls, RangeCalls;
        public ReplayArchiveWindow? Window;
        public IAsyncEnumerable<ReplayMarketFrame> ReadReplayMbp10Async(Stream input, string path, long length,
            string hash, string dataset, uint source, TimeSpan budget, CancellationToken token = default)
        { LegacyCalls++; return Rows(null, token); }
        public IAsyncEnumerable<ReplayMarketFrame> ReadReplayMbp10RangeAsync(Stream input, string path, long length,
            string hash, string dataset, uint source, ReplayArchiveWindow window, TimeSpan budget, CancellationToken token = default)
        { RangeCalls++; Window = window; return Rows(window, token); }
        static async IAsyncEnumerable<ReplayMarketFrame> Rows(ReplayArchiveWindow? window,
            [EnumeratorCancellation] CancellationToken token)
        {
            await Task.CompletedTask;
            for (var ordinal = 1; ordinal <= 5; ordinal++)
            {
                token.ThrowIfCancellationRequested(); var at = Ns(Start.AddSeconds(ordinal));
                if (window is not null && (at < window.FromAvailableNs || at >= window.ToAvailableNsExclusive)) continue;
                yield return new() { Source = 7, Ordinal = (ulong)ordinal, AvailableNs = at,
                    EventNs = at - 100, ReceiveNs = at, Instrument = 42, Publisher = 1, Schema = 2 };
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Exact_capability_selects_range_without_changing_selected_source_ordinals_or_times(bool capability)
    {
        var path = Path.GetTempFileName(); await File.WriteAllBytesAsync(path, new byte[16]);
        try
        {
            var decoder = new Decoder(capability);
            var source = new ReplayMbp10ArchiveSource(decoder, "GLBX.MDP3", 42, 1,
                [new("original", 7, path, 16, Convert.ToHexStringLower(SHA256.HashData(new byte[16])), Start, Start.AddMinutes(1))]);
            var result = new List<ReplayScheduledInput<ReplayMarketFrame>>();
            await foreach (var row in source.ReadRange(Start.AddSeconds(2), Start.AddSeconds(4), TimeSpan.FromSeconds(2))) result.Add(row);
            Assert.Equal([2L, 3L], result.Select(value => value.SourceOrdinal));
            Assert.All(result, value => { Assert.Equal("original", value.SourceId); Assert.Equal(7u, value.Payload.Source);
                Assert.Equal(value.AvailabilityNs - 100, value.EventNs); Assert.Equal(value.AvailabilityNs, value.ReceiveNs); });
            Assert.Equal(capability ? 1 : 0, decoder.RangeCalls); Assert.Equal(capability ? 0 : 1, decoder.LegacyCalls);
            if (capability) Assert.Equal(new(Ns(Start.AddSeconds(2)), Ns(Start.AddSeconds(4)), 42, 1), decoder.Window);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(0, 2, 42, 1, 2)]
    [InlineData(2, 2, 42, 1, 2)]
    [InlineData(3, 2, 42, 1, 2)]
    [InlineData(1, 2, 0, 1, 2)]
    [InlineData(1, 2, 42, 0, 2)]
    [InlineData(1, 2, 42, 1, 1)]
    public void Invalid_window_or_mapping_never_reaches_native_open(long from, long to, uint instrument, ushort publisher, ushort schema)
        => Assert.Throws<ArgumentException>(() => new ReplayArchiveWindow(from, to, instrument, publisher, schema).Validate());

    [LegacyProcessFact]
    public async Task Actual_legacy_child_declines_window_without_changing_unbounded_capability()
    {
        var directory = Path.Combine(Path.GetTempPath(), "ifm-window-legacy-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var program = Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_SESSION_PROCESS")!;
            await using var process = new BacktestingFileReplayProcess(new ReplayLocalFile(program, new FileInfo(program).Length,
                Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(program)))), directory,
                Guid.NewGuid(), 1, Guid.NewGuid(), new(2026, 11, 4), Start, TimeSpan.FromSeconds(5));
            Assert.False(process.SupportsArchiveWindow);
            var path = Path.Combine(directory, "no-native-open.bin"); await File.WriteAllBytesAsync(path, new byte[16]);
            await using var file = await VerifiedReplayArchive.OpenAsync(path, 16,
                Convert.ToHexStringLower(SHA256.HashData(new byte[16])), default);
            Assert.Throws<NotSupportedException>(() => process.ReadReplayMbp10RangeAsync(file.Input, path, 16,
                file.Sha256, "GLBX.MDP3", 1, new(Ns(Start), Ns(Start.AddSeconds(1)), 42, 1), TimeSpan.FromSeconds(2)));
        }
        finally { Directory.Delete(directory, true); }
    }
}
