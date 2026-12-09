using System.Runtime.InteropServices;
using System.Security.Cryptography;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using Xunit;

namespace TomasAI.IFM.Application.MarketData.Rust.Host.Tests;

/// <summary>Actual compiled native ABI tests with explicitly synthetic source facts.
/// These verify transport/book mechanics, not historical strategy performance.</summary>
public sealed class NativeReplayActualAbiTests
{
    sealed class NativeReplayFactAttribute : FactAttribute
    {
        public NativeReplayFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("IFM_TEST_NATIVE_REPLAY_LIBRARY")))
                Skip = "Requires an explicitly selected actual native replay library.";
        }
    }
    static readonly DateTimeOffset Start = new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);
    static readonly DateOnly Date = new(2026, 11, 4);
    static string Library => Environment.GetEnvironmentVariable("IFM_TEST_NATIVE_REPLAY_LIBRARY")!;
    static string Hash => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Library)));
    static NativeReplayEpoch Create(Guid? generation = null)
    {
        var epoch = new NativeReplayEpoch(Library, Hash, generation ?? Guid.NewGuid(), Date, Start);
        epoch.Register(42, 1, "ES20261218", 250_000_000, true);
        epoch.RegisterSource(1, [42]);
        return epoch;
    }
    static ReplayMarketFrame Frame(ulong sequence = 1, bool warmup = false, long price = 7_400_000_000_000)
    {
        var ns = (Start.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100;
        return new() { Source = 1, Sequence = sequence, Ordinal = sequence + 16, AvailableNs = ns + 1,
            EventNs = ns, ReceiveNs = ns + 1, Instrument = 42, Publisher = 1, ProviderSequence = 87,
            Schema = 2, // Pinned DBN Mbp10 schema, checked independently by the native adapter.
            Presence = 3, Warmup = warmup ? (byte)1 : (byte)0, Bid = price - 250_000_000,
            Ask = price, Price = price, BidSize = 5, AskSize = 7, BidCount = 2, AskCount = 3,
            TradeSize = 2, Action = (byte)'T', Side = (byte)'B', DbnFlags = 128, DeltaNs = -7 };
    }

    [NativeReplayFact]
    public void Managed_layout_and_actual_ABI_keep_exact_source_and_generation()
    {
        Assert.Equal(136, Marshal.SizeOf<ReplayMarketFrame>());
        Assert.Equal(80, Marshal.OffsetOf<ReplayMarketFrame>(nameof(ReplayMarketFrame.Bid)).ToInt32());
        var generation = Guid.Parse("84d414a3-64c7-8307-823e-ce94e9620fa5");
        using var epoch = Create(generation);
        epoch.CompleteWarmup(42); epoch.AdvanceClock(Start.AddTicks(1));
        var result = epoch.Apply(Frame());
        Assert.Equal(2u, result.Count); Assert.False(result.AlreadyCommitted);
        Assert.Equal(1u, result.First.Source.Kind); Assert.Equal(2u, result.Second.Source.Kind);
        Assert.Equal(Start.AddTicks(1), result.Second.ObservedAtUtc);
        Assert.True(result.Second.TryGetVwap(out var vwap));
        Assert.Equal(generation, vwap!.RecoveryGenerationId);
        Assert.Equal(2m, vwap.CumulativeVolume);
        Assert.Equal(14800m, vwap.CumulativePriceVolume);
        Assert.Equal(7400m, vwap.LastPrice);
        Assert.True(vwap.IsReplayComplete);
        epoch.Acknowledge(1);
    }

    [NativeReplayFact]
    public void Pending_and_committed_retries_do_not_double_count_and_clock_cannot_outrun_effects()
    {
        using var epoch = Create(); epoch.CompleteWarmup(42); epoch.AdvanceClock(Start.AddTicks(1));
        var first = epoch.Apply(Frame());
        Assert.Throws<InvalidOperationException>(() => epoch.AdvanceClock(Start.AddTicks(2)));
        var retry = epoch.Apply(Frame());
        Assert.True(first.Second.TryGetVwap(out var a)); Assert.True(retry.Second.TryGetVwap(out var b));
        Assert.Equal(a!.CumulativeVolume, b!.CumulativeVolume);
        Assert.Throws<InvalidOperationException>(() => epoch.Acknowledge(2));
        epoch.Acknowledge(1);
        var committed = epoch.Apply(Frame()); Assert.Equal(0u, committed.Count); Assert.True(committed.AlreadyCommitted);
        epoch.AdvanceClock(Start.AddTicks(2));
    }

    [NativeReplayFact]
    public void Consumed_history_is_quiet_but_retained_in_later_VWAP()
    {
        using var epoch = Create(); epoch.AdvanceClock(Start.AddTicks(1));
        Assert.Equal(0u, epoch.Apply(Frame(warmup: true)).Count);
        Assert.Throws<InvalidOperationException>(() => epoch.CompleteWarmup(42));
        epoch.Acknowledge(1); epoch.CompleteWarmup(42);
        var next = epoch.Apply(Frame(2, price: 7_401_000_000_000));
        Assert.True(next.Second.TryGetVwap(out var vwap));
        Assert.Equal(4m, vwap!.CumulativeVolume); Assert.Equal(29602m, vwap.CumulativePriceVolume);
        epoch.StopAdmission(); epoch.Acknowledge(2);
        Assert.Throws<InvalidOperationException>(() => epoch.Apply(Frame(3)));
    }

    [NativeReplayFact]
    public void Fresh_epoch_has_no_predecessor_volume_or_source_cursor_and_disposal_fences_managed_calls()
    {
        var first = Create(); first.CompleteWarmup(42); first.AdvanceClock(Start.AddTicks(1));
        first.Apply(Frame()); // Deliberate pending-frame teardown, not successful completion.
        first.Dispose();
        Assert.Throws<ObjectDisposedException>(() => first.Acknowledge(1));
        using var next = Create(); next.CompleteWarmup(42); next.AdvanceClock(Start.AddTicks(1));
        var result = next.Apply(Frame());
        Assert.True(result.Second.TryGetVwap(out var vwap)); Assert.Equal(2m, vwap!.CumulativeVolume);
        next.Acknowledge(1);
    }

    [NativeReplayFact]
    public void Library_hash_and_source_membership_are_checked_before_market_state_mutates()
    {
        Assert.Throws<InvalidDataException>(() => new NativeReplayEpoch(Library, new string('0', 64), Guid.NewGuid(), Date, Start));
        using var epoch = Create(); epoch.CompleteWarmup(42); epoch.AdvanceClock(Start.AddTicks(1));
        var invalid = Frame(); invalid.Source = 2;
        Assert.Throws<InvalidOperationException>(() => epoch.Apply(invalid));
        var valid = epoch.Apply(Frame()); Assert.Equal(2u, valid.Count); epoch.Acknowledge(1);
    }

    [NativeReplayFact]
    public void Distinct_archive_executions_with_the_same_exchange_key_are_not_duplicate_deliveries()
    {
        using var epoch = Create(); epoch.CompleteWarmup(42); epoch.AdvanceClock(Start.AddTicks(1));
        epoch.Apply(Frame()); epoch.Acknowledge(1);
        var second = epoch.Apply(Frame(2, price: 7_401_000_000_000));
        Assert.True(second.Second.TryGetVwap(out var vwap));
        Assert.Equal(4m, vwap!.CumulativeVolume); Assert.Equal(29602m, vwap.CumulativePriceVolume);
        epoch.Acknowledge(2);
        var repeatedOrdinal = Frame(2); repeatedOrdinal.Sequence = 3;
        Assert.Throws<InvalidOperationException>(() => epoch.Apply(repeatedOrdinal));
        var third = epoch.Apply(Frame(3, price: 7_401_000_000_000));
        Assert.True(third.Second.TryGetVwap(out vwap)); Assert.Equal(6m, vwap!.CumulativeVolume);
        epoch.Acknowledge(3);
        Assert.True(epoch.Apply(Frame(3, price: 7_401_000_000_000)).AlreadyCommitted);
    }

    [NativeReplayFact]
    public async Task Corrupt_archive_fails_in_the_actual_decoder_and_borrowed_stream_remains_open()
    {
        await using var runtime = new NativeMarketDataRuntime(Library);
        using var source = new MemoryStream(new byte[16]);
        var error = await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            await foreach (var _ in runtime.ReadReplayMbp10Async(source, "GLBX.MDP3", 1, TimeSpan.FromSeconds(5)))
                Assert.Fail("A corrupt source cannot publish a record.");
        });
        Assert.True(source.CanRead);
        Assert.DoesNotContain("EntryPointNotFound", error.ToString());
        Assert.DoesNotContain("DllNotFound", error.ToString());
    }

    [NativeReplayFact]
    public async Task Frozen_input_wait_is_physically_cancellable_and_does_not_own_the_borrowed_stream()
    {
        await using var runtime = new NativeMarketDataRuntime(Library);
        using var source = new WaitingStream();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(250), TimeProvider.System);
        var read = Task.Run(async () =>
        {
            await foreach (var _ in runtime.ReadReplayMbp10Async(source, "GLBX.MDP3", 1, TimeSpan.FromSeconds(5), cancellation.Token))
                Assert.Fail("A waiting input cannot publish a record.");
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.True(source.CanRead);
    }

    sealed class WaitingStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        { await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken); return 0; }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
