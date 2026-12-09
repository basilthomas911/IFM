using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;

namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;

/// <summary>Real separate Rust process, synthetic exact input. Not historical
/// strategy, workflow or profitability qualification.</summary>
public sealed class BacktestingFileReplayProcessTests
{
    sealed class ProcessFactAttribute : FactAttribute
    { public ProcessFactAttribute() { if (Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_PROCESS") is not { Length: > 0 }) Skip = "Requires the actual separate Rust replay process."; } }
    static readonly DateTimeOffset Start = new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero);
    sealed class Fixture : IAsyncDisposable
    {
        internal readonly string Root = Path.Combine(Path.GetTempPath(), "ifm-rust-child-unit-" + Guid.NewGuid().ToString("N"));
        internal readonly ReplayTimeProvider Clock = new(Start, new(Guid.NewGuid(), 1));
        internal readonly BacktestingFileReplayProcess Child;
        internal Fixture(string? programPath = null, Guid? initialSessionEpoch = null, ReplayTimeProvider? clock = null,
            CancellationToken physicalCancellation = default)
        {
            if (clock is not null) Clock = clock;
            Directory.CreateDirectory(Root); var program = Program(programPath);
            Child = new(program, Root, Clock.Identity.RunId, 1, Clock.WorkerGenerationId, new(2026, 11, 4), Start, TimeSpan.FromMinutes(2),
                physicalCancellation, initialSessionEpoch: initialSessionEpoch);
            Child.Register(42, 1, "ES20261218", 250_000_000, true); Child.RegisterSource(1, [42]); Child.CompleteWarmup(42);
        }
        public async ValueTask DisposeAsync() { await Child.DisposeAsync(); Directory.Delete(Root, true); }
    }
    static ReplayLocalFile Program(string? supplied = null)
    { var path = supplied ?? Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_PROCESS")!; return new(path, new FileInfo(path).Length, Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)))); }
    static ReplayMarketFrame Row(int second)
    {
        var ns = (Start.AddSeconds(second).UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100;
        return new() { Source = 1, Sequence = (ulong)second, Ordinal = (ulong)second, AvailableNs = ns, EventNs = ns - 2, ReceiveNs = ns - 1,
            Instrument = 42, Publisher = 1, ProviderSequence = (uint)second, Schema = 2, Presence = 3, Bid = 7_399_750_000_000,
            Ask = 7_400_000_000_000, BidSize = 5, AskSize = 7, Price = 7_400_000_000_000, TradeSize = 2, Action = (byte)'T', Side = (byte)'B' };
    }

    [ProcessFact]
    public async Task CancelledStartupStillReleasesAndJoinsTheActualChildWithAFrozenClock()
    {
        using var cancellation = new CancellationTokenSource();
        await using var f = new Fixture(physicalCancellation: cancellation.Token);
        var identity = f.Child.ProcessIdentity; var before = f.Clock.GetUtcNow();
        cancellation.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => f.Child.AdvanceClock(Start.AddSeconds(1)));
        await Task.WhenAll(f.Child.DisposeAsync().AsTask(), f.Child.DisposeAsync().AsTask()).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(ProcessIdentityStatus.Missing, new StackProcessInspector().Inspect(identity));
        Assert.Equal(before, f.Clock.GetUtcNow());
    }

    [ProcessFact]
    public async Task CancelledStartupClosesTheActualArchiveReaderBeforeOwnedProcessDisposal()
    {
        using var cancellation = new CancellationTokenSource();
        await using var f = new Fixture(physicalCancellation: cancellation.Token);
        var bytes = SyntheticMbp10(200); var path = Path.Combine(f.Root, "controlled-cancel-reader.dbn");
        await File.WriteAllBytesAsync(path, bytes);
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var cursor = f.Child.ReadReplayMbp10Async(file, path, bytes.Length,
            Convert.ToHexStringLower(SHA256.HashData(bytes)), "GLBX.MDP3", 1, TimeSpan.FromSeconds(5), cancellation.Token).GetAsyncEnumerator();
        Assert.True(await cursor.MoveNextAsync());
        cancellation.Cancel();
        await cursor.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(ProcessIdentityStatus.Live, new StackProcessInspector().Inspect(f.Child.ProcessIdentity));
        await f.Child.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(ProcessIdentityStatus.Missing, new StackProcessInspector().Inspect(f.Child.ProcessIdentity));
        Assert.Equal(Start, f.Clock.GetUtcNow());
    }

    [ProcessFact]
    public async Task ActualChildPreservesFrozenRetriesAndJoinsItsPhysicalExit()
    {
        StackProcessIdentity identity;
        await using (var f = new Fixture())
        {
            identity = f.Child.ProcessIdentity; Assert.NotEqual(Environment.ProcessId, identity.ProcessId);
            f.Child.AdvanceClock(Start.AddSeconds(1)); var first = f.Child.Apply(Row(1)); var retry = f.Child.Apply(Row(1));
            Assert.Equal(2u, first.Count); Assert.Equal(2u, retry.Count); Assert.False(retry.AlreadyCommitted);
            Assert.True(first.Second.TryGetVwap(out var initial)); Assert.Equal(2m, initial!.CumulativeVolume);
            f.Child.Acknowledge(1); var committed = f.Child.Apply(Row(1)); Assert.True(committed.AlreadyCommitted); Assert.Equal(0u, committed.Count);
            f.Child.AdvanceClock(Start.AddSeconds(2)); var next = f.Child.Apply(Row(2)); Assert.True(next.Second.TryGetVwap(out var latest));
            Assert.Equal(4m, latest!.CumulativeVolume); f.Child.Acknowledge(2);
            using var receipt = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(f.Root, "market-data-process.json")));
            Assert.Equal(identity.ProcessId, receipt.RootElement.GetProperty("Worker").GetProperty("ProcessId").GetInt32());
        }
        Assert.Equal(ProcessIdentityStatus.Missing, new StackProcessInspector().Inspect(identity));
    }

    [ProcessFact]
    public async Task PendingFrameRejectsClockAdvanceAndTheFailedProcessCannotFallbackOrResume()
    {
        await using var f = new Fixture(); f.Child.AdvanceClock(Start.AddSeconds(1)); f.Child.Apply(Row(1));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Task.Run(() => f.Child.AdvanceClock(Start.AddSeconds(2))));
        Assert.Equal(ProcessIdentityStatus.Missing, new StackProcessInspector().Inspect(f.Child.ProcessIdentity));
        Assert.Throws<InvalidOperationException>(() => f.Child.Acknowledge(1));
    }

    [ProcessFact]
    public async Task FileHashMismatchIsReportedByTheRealChildBeforeDecoding()
    {
        await using var f = new Fixture(); var path = Path.Combine(f.Root, "synthetic-invalid.dbn"); await File.WriteAllBytesAsync(path, new byte[100]);
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var stream = f.Child.ReadReplayMbp10Async(file, path, 100, new('0', 64), "GLBX.MDP3", 1, TimeSpan.FromSeconds(5));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(async () => { await foreach (var _ in stream) { } });
        Assert.Equal("REPLAY.PROCESS.ARCHIVE_HASH_CHANGED", error.Message);
        Assert.Equal(ProcessIdentityStatus.Missing, new StackProcessInspector().Inspect(f.Child.ProcessIdentity));
    }

    [ProcessFact]
    public async Task ActualChildProjectsDefinitionsAndConfiguredFuturesUsingTheNativeMapper()
    {
        await using var f = new Fixture(); var ns = (ulong)(Start.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100;
        var json = JsonSerializer.Serialize(new { hd = new { rtype = 19, publisher_id = 1, instrument_id = 42, ts_event = ns.ToString() }, ts_recv = ns.ToString(),
            raw_symbol = "ESZ6", asset = "ES", instrument_class = "F", security_update_action = "A", underlying_id = 0,
            contract_multiplier = 50, min_price_increment = "250000000", currency = "USD", exchange = "XCME", maturity_year = 2026, maturity_month = 12, maturity_day = 18,
            unit_of_measure = "IPNT", unit_of_measure_qty = "50000000000", display_factor = "1000000000", min_price_increment_amount = "12500000000",
            expiration = ((ulong)(new DateTimeOffset(2026, 12, 18, 15, 30, 0, TimeSpan.Zero).UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100).ToString() });
        var definition = f.Child.ProjectDefinition("GLBX.MDP3", json); Assert.Equal(42u, definition.InstrumentId);
        Assert.Equal(50, definition.Summary.ContractMultiplier); Assert.Equal(ns, definition.EventNanoseconds);
        var contract = f.Child.ProjectFuture(definition, "ES20261218", null, true, false);
        Assert.Equal(50m, contract.MultiplierValue); Assert.Equal(.25m, contract.TickSize); Assert.Equal("USD", contract.Currency); Assert.True(contract.OnTheRun);
    }

    [ProcessFact]
    public async Task CrossProcessClockAcknowledgementWaitsForActualApplicationCausalWork()
    {
        await using var f = new Fixture(); var barrier = new ReplayCausalBarrier(f.Clock.Identity); var sink = new HeldSink();
        var dispatcher = new NativeReplayFrameDispatcher(f.Clock, barrier, f.Child, sink, new Dictionary<string, uint> { ["es"] = 1 },
            (_, _, _) => ValueTask.CompletedTask);
        var coordinator = new ReplayCoordinator<ReplayMarketFrame>(f.Clock.Identity, f.Clock, barrier, dispatcher, TimeSpan.FromSeconds(10));
        var running = coordinator.RunAsync(Rows(), Start.AddSeconds(3), default);
        var held = await sink.Held.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(running.IsCompleted); Assert.Equal(Start.AddSeconds(1), f.Clock.GetUtcNow()); Assert.Equal(2, sink.Count);
        held.CompleteAfterDurableEffectsRegistered();
        var completed = await running.WaitAsync(TimeSpan.FromSeconds(5)); Assert.Equal(2, completed.InputFrames); Assert.Equal(4, sink.Count);
        Assert.Equal(0, barrier.OutstandingCount); f.Child.AdvanceClock(Start.AddSeconds(4));
    }
    sealed class HeldSink : IReplayPublicationSink
    {
        internal readonly TaskCompletionSource<ReplayCausalBarrier.Work> Held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Count;
        public ValueTask DispatchAsync(LivePublication publication, ReplayGeneration generation, ReplayCausalBarrier.Work frame, CancellationToken physicalCancellation)
        { Count++; if (publication.Source.Kind == 2 && Count == 2) Held.TrySetResult(frame.RegisterChild(generation)); return ValueTask.CompletedTask; }
    }
    [ProcessFact]
    public async Task OrdinaryStopDrainsTheActualChildFrameBeforeJoiningWithoutAdvancingToRangeEnd()
    {
        await using var f = new Fixture(); using var stop = new CancellationTokenSource();
        var barrier = new ReplayCausalBarrier(f.Clock.Identity); var sink = new HeldSink();
        var dispatcher = new NativeReplayFrameDispatcher(f.Clock, barrier, f.Child, sink,
            new Dictionary<string, uint> { ["es"] = 1 }, (_, _, _) => ValueTask.CompletedTask);
        var coordinator = new ReplayCoordinator<ReplayMarketFrame>(f.Clock.Identity, f.Clock, barrier, dispatcher, TimeSpan.FromSeconds(10));
        var running = coordinator.RunAsync(Rows(), Start.AddSeconds(3), default, stop.Token);
        var held = await sink.Held.Task.WaitAsync(TimeSpan.FromSeconds(5));
        stop.Cancel();
        Assert.False(running.IsCompleted); Assert.Equal(Start.AddSeconds(1), f.Clock.GetUtcNow());
        held.CompleteAfterDurableEffectsRegistered();
        var result = await running.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(result.Stopped); Assert.Equal(1, result.InputFrames);
        Assert.Equal(Start.AddSeconds(1), result.EndedAtUtc); Assert.Equal(0, barrier.OutstandingCount);
        await f.Child.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(ProcessIdentityStatus.Missing, new StackProcessInspector().Inspect(f.Child.ProcessIdentity));
    }
    static async IAsyncEnumerable<ReplayScheduledInput<ReplayMarketFrame>> Rows()
    {
        for (var i = 1; i <= 2; i++) { var raw = Row(i); raw.Sequence = 0; yield return new(raw.AvailableNs, raw.EventNs, raw.ReceiveNs, "es", i, ReplayInputPriority.MarketData, raw); }
        await Task.CompletedTask;
    }

    sealed class RecordedFileFactAttribute : FactAttribute
    { public RecordedFileFactAttribute() { if (Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_PROCESS") is not { Length: > 0 }
            || Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_DATASET") is not { Length: > 0 }) Skip = "Requires the actual child and verified local historical fixture."; } }
    [RecordedFileFact]
    public async Task GenuineImmutableArchiveIsIndependentlyVerifiedDecodedAndClosedByTheChild()
    {
        await using var f = new Fixture();
        var dataset = JsonSerializer.Deserialize<ReplayEsDataset>(await File.ReadAllBytesAsync(Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_DATASET")!))!;
        var archive = dataset.MarketArchives[0];
        await using var verified = await VerifiedReplayArchive.OpenAsync(archive.Path, archive.Bytes, archive.Sha256, default);
        var count = 0;
        await foreach (var row in f.Child.ReadReplayMbp10Async(verified.Input, archive.Path, archive.Bytes, archive.Sha256, "GLBX.MDP3", archive.NativeSource, TimeSpan.FromMinutes(2)))
        {
            Assert.Equal(dataset.Instrument, row.Instrument); Assert.Equal(dataset.Publisher, row.Publisher); Assert.Equal(2, row.Schema);
            Assert.Equal(0ul, row.Sequence); Assert.True(row.AvailableNs >= Math.Max(row.EventNs, row.ReceiveNs)); count++; if (count == 20) break;
        }
        Assert.Equal(20, count);
        f.Child.AdvanceClock(Start.AddSeconds(1)); // Reader close joined its actual decoder; epoch remains usable.
    }

    sealed class SessionProcessFactAttribute : FactAttribute
    { public SessionProcessFactAttribute() { if (Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_SESSION_PROCESS") is not { Length: > 0 }) Skip = "Requires separate Rust session-handoff executable."; } }

    static byte[] SyntheticMbp10(int count)
    {
        using var bytes = new MemoryStream(); using var writer = new BinaryWriter(bytes);
        writer.Write("DBN\x03"u8); writer.Write(120u);
        var dataset = new byte[16]; "GLBX.MDP3"u8.CopyTo(dataset); writer.Write(dataset);
        writer.Write((ushort)2); writer.Write(1ul); writer.Write(ulong.MaxValue); writer.Write(0ul);
        writer.Write((byte)255); writer.Write((byte)0); writer.Write((byte)0); writer.Write((ushort)71);
        writer.Write(new byte[53]); for (var i = 0; i < 5; i++) writer.Write(0u);
        for (var i = 1; i <= count; i++)
        {
            var row = Row(i); writer.Write((byte)92); writer.Write((byte)10); writer.Write((ushort)1); writer.Write(42u);
            writer.Write((ulong)row.EventNs); writer.Write(row.Price); writer.Write(row.TradeSize);
            writer.Write(row.Action); writer.Write(row.Side); writer.Write((byte)128); writer.Write((byte)0);
            writer.Write((ulong)row.ReceiveNs); writer.Write(0); writer.Write((uint)i);
            for (var level = 0; level < 10; level++)
            { writer.Write(row.Bid); writer.Write(row.Ask); writer.Write(row.BidSize); writer.Write(row.AskSize); writer.Write(1u); writer.Write(1u); }
        }
        return bytes.ToArray();
    }

    [SessionProcessFact]
    public async Task ParentBusinessWorkLongerThanTheIoBudgetDoesNotExpireTheActualFileReader()
    {
        await using var f = new Fixture(Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_SESSION_PROCESS"));
        var bytes = SyntheticMbp10(200); var path = Path.Combine(f.Root, "synthetic.dbn"); await File.WriteAllBytesAsync(path, bytes);
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        await using var cursor = f.Child.ReadReplayMbp10Async(file, path, bytes.Length, Convert.ToHexStringLower(SHA256.HashData(bytes)),
            "GLBX.MDP3", 1, TimeSpan.FromMilliseconds(200)).GetAsyncEnumerator();
        Assert.True(await cursor.MoveNextAsync());
        await Task.Delay(TimeSpan.FromMilliseconds(500)); // Simulated admitted actor/business frame, outside child I/O.
        var count = 1;
        while (await cursor.MoveNextAsync()) count++;
        Assert.Equal(200, count);
        Assert.Equal(ProcessIdentityStatus.Live, new StackProcessInspector().Inspect(f.Child.ProcessIdentity));
    }

    sealed class ComparisonProcessFactAttribute : FactAttribute
    { public ComparisonProcessFactAttribute() { if (Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_PROCESS") is not { Length: > 0 }
            || Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_SESSION_PROCESS") is not { Length: > 0 }) Skip = "Requires both frozen and candidate replay executables."; } }

    [ComparisonProcessFact]
    public async Task QualifiedReleaseAndFrozenDebugProduceBitwiseIdenticalRawFramesAndBookPublications()
    {
        var candidate = Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_SESSION_PROCESS");
        Assert.False(string.IsNullOrWhiteSpace(candidate));
        var clock = new ReplayTimeProvider(Start, new(Guid.NewGuid(), 1));
        await using var old = new Fixture(clock: clock); await using var next = new Fixture(candidate, clock: clock);
        var bytes = SyntheticMbp10(200);
        async Task<List<ReplayMarketFrame>> Read(Fixture f)
        {
            var path = Path.Combine(f.Root, "synthetic.dbn"); await File.WriteAllBytesAsync(path, bytes);
            await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var rows = new List<ReplayMarketFrame>();
            await foreach (var row in f.Child.ReadReplayMbp10Async(file, path, bytes.Length, Convert.ToHexStringLower(SHA256.HashData(bytes)),
                "GLBX.MDP3", 1, TimeSpan.FromSeconds(5))) rows.Add(row);
            return rows;
        }
        var original = await Read(old); var revised = await Read(next);
        Assert.Equal(200, original.Count); Assert.Equal(original.Count, revised.Count);
        for (var i = 0; i < original.Count; i++)
        {
            Assert.Equal(ReplayProcessWire.EncodeFrame(original[i], Guid.Empty), ReplayProcessWire.EncodeFrame(revised[i], Guid.Empty));
            var row = original[i]; row.Sequence = (ulong)i + 1;
            var at = ReplayInputMerge.ClockInstant(row.AvailableNs);
            old.Child.AdvanceClock(at); next.Child.AdvanceClock(at);
            var first = old.Child.Apply(row); var second = next.Child.Apply(row);
            Assert.Equal(first.Count, second.Count); Assert.Equal(first.AlreadyCommitted, second.AlreadyCommitted);
            Assert.Equal(MemoryMarshal.AsBytes(new[] { first.First, first.Second }.AsSpan()).ToArray(),
                MemoryMarshal.AsBytes(new[] { second.First, second.Second }.AsSpan()).ToArray());
            old.Child.Acknowledge(row.Sequence); next.Child.Acknowledge(row.Sequence);
        }
    }
    static ReplayNativeSessionHandoff Handoff(Fixture f, DateTimeOffset instant, ulong sequence = 1) => new(f.Child.SessionEpoch, sequence, instant,
        Guid.NewGuid(), new(2026, 11, 5), instant, [new(42, 1, "ES20261218", 250_000_000, true)], [new(2, [42])]);

    [SessionProcessFact]
    public async Task DatedHandoffKeepsOneProcessWorkerAndClockButCreatesANewVwapSessionAndSourceMap()
    {
        var firstSession = Guid.NewGuid(); await using var f = new Fixture(Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_SESSION_PROCESS"), firstSession);
        Assert.True(f.Child.SupportsSessionHandoff); Assert.Equal(firstSession, f.Child.SessionEpoch);
        f.Clock.AdvanceClockTo(Start.AddSeconds(1)); f.Child.AdvanceClock(f.Clock.GetUtcNow());
        var first = f.Child.Apply(Row(1)); Assert.True(first.Second.TryGetVwap(out var oldVwap)); Assert.Equal(firstSession, oldVwap!.StreamEpochId); f.Child.Acknowledge(1);
        var next = Start.AddDays(1); f.Clock.AdvanceClockTo(next); f.Child.AdvanceClock(next); var identity = f.Child.ProcessIdentity;
        var handoff = Handoff(f, next); await f.Child.HandoffSessionAsync(handoff);
        Assert.Equal(identity, f.Child.ProcessIdentity); Assert.Equal(f.Clock.WorkerGenerationId, f.Child.Generation); Assert.Equal(handoff.NextSessionEpoch, f.Child.SessionEpoch);
        Assert.Equal(next, f.Clock.GetUtcNow()); f.Child.CompleteWarmup(42);
        var row = Row(1); row.Source = 2; var delta = TimeSpan.TicksPerDay * 100L; row.AvailableNs += delta; row.EventNs += delta; row.ReceiveNs += delta;
        f.Clock.AdvanceClockTo(next.AddSeconds(1)); f.Child.AdvanceClock(f.Clock.GetUtcNow());
        var output = f.Child.Apply(row); Assert.True(output.Second.TryGetVwap(out var newVwap));
        Assert.Equal(2m, newVwap!.CumulativeVolume); Assert.Equal(handoff.NextSessionEpoch, newVwap.StreamEpochId); f.Child.Acknowledge(1);
        await Assert.ThrowsAsync<InvalidDataException>(() => f.Child.HandoffSessionAsync(handoff).AsTask()); // An old session cannot claim the new book.
    }

    [SessionProcessFact]
    public async Task HandoffRefusesPendingWrongAckWrongClockAndExplicitlyStoppedAdmission()
    {
        foreach (var invalid in new[] { "pending", "sequence", "clock", "stopped" })
        {
            await using var f = new Fixture(Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_SESSION_PROCESS"));
            var now = Start.AddSeconds(1); f.Child.AdvanceClock(now); f.Child.Apply(Row(1));
            if (invalid != "pending") f.Child.Acknowledge(1);
            if (invalid == "stopped") f.Child.StopAdmission();
            var handoff = Handoff(f, invalid == "clock" ? now.AddTicks(1) : now, invalid == "sequence" ? 2ul : 1ul);
            await Assert.ThrowsAsync<InvalidOperationException>(() => f.Child.HandoffSessionAsync(handoff).AsTask());
            Assert.Equal(ProcessIdentityStatus.Missing, new StackProcessInspector().Inspect(f.Child.ProcessIdentity));
        }
    }

    [ProcessFact]
    public async Task LegacySingleSessionExecutableNeverPretendsItSupportsHandoff()
    {
        await using var f = new Fixture(); Assert.False(f.Child.SupportsSessionHandoff);
        await Assert.ThrowsAsync<NotSupportedException>(() => f.Child.HandoffSessionAsync(Handoff(f, Start)).AsTask());
        f.Child.AdvanceClock(Start.AddSeconds(1)); Assert.Equal(2u, f.Child.Apply(Row(1)).Count); f.Child.Acknowledge(1);
    }

    sealed class RecordedSessionFactAttribute : FactAttribute
    { public RecordedSessionFactAttribute() { if (Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_SESSION_PROCESS") is not { Length: > 0 }
            || Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_DATASET") is not { Length: > 0 }) Skip = "Requires session child and verified local archive."; } }
    [RecordedSessionFact]
    public async Task HandoffPhysicallyJoinsOpenArchiveReadersAndFencesTheirAlreadyBufferedOldSessionFrames()
    {
        await using var f = new Fixture(Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_SESSION_PROCESS"));
        var dataset = JsonSerializer.Deserialize<ReplayEsDataset>(await File.ReadAllBytesAsync(Environment.GetEnvironmentVariable("IFM_TEST_REPLAY_DATASET")!))!;
        var archive = dataset.MarketArchives[0];
        await using var verified = await VerifiedReplayArchive.OpenAsync(archive.Path, archive.Bytes, archive.Sha256, default);
        await using var cursor = f.Child.ReadReplayMbp10Async(verified.Input, archive.Path, archive.Bytes, archive.Sha256,
            "GLBX.MDP3", archive.NativeSource, TimeSpan.FromMinutes(2)).GetAsyncEnumerator();
        Assert.True(await cursor.MoveNextAsync());
        var next = Start.AddDays(1); f.Clock.AdvanceClockTo(next); f.Child.AdvanceClock(next);
        await f.Child.HandoffSessionAsync(Handoff(f, next, 0));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => cursor.MoveNextAsync().AsTask());
        Assert.Equal("REPLAY.PROCESS.READER_SESSION_RETIRED", error.Message);
        f.Child.CompleteWarmup(42); f.Child.AdvanceClock(next.AddSeconds(1));
        var row = Row(1); row.Source = 2; var delta = TimeSpan.TicksPerDay * 100L;
        row.AvailableNs += delta; row.EventNs += delta; row.ReceiveNs += delta;
        Assert.Equal(2u, f.Child.Apply(row).Count); f.Child.Acknowledge(1);
    }
}
