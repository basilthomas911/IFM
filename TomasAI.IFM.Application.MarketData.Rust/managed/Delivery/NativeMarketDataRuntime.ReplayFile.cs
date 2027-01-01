using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using TomasAI.IFM.Application.MarketData.Rust.Interop;
using TomasAI.IFM.Application.MarketData.Rust.Replay;

namespace TomasAI.IFM.Application.MarketData.Rust.Delivery;

public sealed partial class NativeMarketDataRuntime
{
    /// <summary>Decodes a caller-owned verified byte stream without provider setup.
    /// The caller retains the same hash-verified file handle through enumeration.
    /// Source timestamps and ordinals survive; application sequence/generation are
    /// assigned later by the replay coordinator. The input stream is not disposed.</summary>
    public IAsyncEnumerable<ReplayMarketFrame> ReadReplayMbp10Async(Stream verifiedInput,
        string dataset, uint source, TimeSpan physicalBudget,
        CancellationToken physicalCancellation = default)
        => ReadReplayMbpAsync(verifiedInput, dataset, source, 2, physicalBudget, physicalCancellation);

    /// <summary>Decodes original MBP-1 trades and BBO without provider setup or Scylla access.</summary>
    public IAsyncEnumerable<ReplayMarketFrame> ReadReplayMbp1Async(Stream verifiedInput,
        string dataset, uint source, TimeSpan physicalBudget, CancellationToken physicalCancellation = default)
        => ReadReplayMbpAsync(verifiedInput, dataset, source, 1, physicalBudget, physicalCancellation);

    /// <summary>Decodes original trades without manufacturing executable quotes.</summary>
    public IAsyncEnumerable<ReplayMarketFrame> ReadReplayTradesAsync(Stream verifiedInput,
        string dataset, uint source, TimeSpan physicalBudget, CancellationToken physicalCancellation = default)
        => ReadReplayMbpAsync(verifiedInput, dataset, source, 4, physicalBudget, physicalCancellation);

    /// <summary>Decodes one explicitly selected schema (4 trades, 1 MBP-1, 2 MBP-10); retains caller stream ownership.</summary>
    public async IAsyncEnumerable<ReplayMarketFrame> ReadReplayMbpAsync(Stream verifiedInput,
        string dataset, uint source, ushort expectedSchema, TimeSpan physicalBudget,
        [EnumeratorCancellation] CancellationToken physicalCancellation = default)
    {
        ArgumentNullException.ThrowIfNull(verifiedInput);
        if (!verifiedInput.CanRead || dataset is not ("GLBX.MDP3" or "XCBF.PITCH") || source == 0 || expectedSchema is not (4 or 1 or 2) ||
            physicalBudget <= TimeSpan.Zero || physicalBudget > TimeSpan.FromMinutes(30))
            throw new ArgumentException("A readable verified source, supported dataset, source identity and physical budget are required.");
        physicalCancellation.ThrowIfCancellationRequested();
        await using var reader = OpenReplayFile(verifiedInput, dataset, source, expectedSchema, physicalBudget, physicalCancellation);
        while (await reader.MoveNextAsync(physicalCancellation).ConfigureAwait(false)) yield return reader.Current;
    }

    unsafe ReplayFileReader OpenReplayFile(Stream input, string dataset, uint source, ushort expectedSchema, TimeSpan budget, CancellationToken token)
    {
        var query = JsonSerializer.SerializeToUtf8Bytes(new { dataset, source, expected_schema = expectedSchema });
        lock (gate)
        {
            EnsureLiveAccess();
            var api = library.ReplayFile; // Resolve optional offline exports only when requested.
            var operation = checked(++nextOperation);
            var request = new Pending { Control = new(TaskCreationOptions.RunContinuationsAsynchronously) };
            var reader = new ReplayFileReader(this, operation, request.Control.Task, input, budget, token);
            pending.Add(operation, request); historyReaders.Add(operation, reader);
            int status;
            fixed (byte* bytes = query) status = api.Open(handle.Identity, operation, bytes, (uint)query.Length, 4096, (ulong)Math.Ceiling(budget.TotalMilliseconds));
            if (status != 0)
            {
                pending.Remove(operation); historyReaders.Remove(operation);
                NativeMarketDataLibrary.Check(status, "open offline MBP decoder");
            }
            request.Cancellation = token.UnsafeRegister(_ => library.Cancel(handle.Identity, operation), null);
            reader.StartInput(); return reader;
        }
    }

    unsafe (int Count, bool Ended) DrainReplayFile(ulong operation, ReplayMarketFrame[] output)
    {
        lock (gate)
        {
            EnsureLiveAccess(); uint count, ended;
            fixed (ReplayMarketFrame* rows = output)
                NativeMarketDataLibrary.Check(library.ReplayFile.Records(handle.Identity, operation, rows, (uint)output.Length, out count, out ended), "read offline MBP frames");
            if (count > output.Length || ended > 1) throw new InvalidDataException("Malformed offline replay batch.");
            return ((int)count, ended == 1);
        }
    }

    sealed class ReplayFileReader(NativeMarketDataRuntime runtime, ulong operation, Task completed,
        Stream source, TimeSpan budget, CancellationToken caller) : HistoricalOwner, IAsyncDisposable
    {
        public ulong Operation => operation;
        public Channel<byte> Pulse { get; } = Channel.CreateBounded<byte>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true, AllowSynchronousContinuations = false });
        public Channel<byte> InputPulse { get; } = Channel.CreateBounded<byte>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true, AllowSynchronousContinuations = false });
        readonly CancellationTokenSource stopping = new();
        readonly ReplayMarketFrame[] rows = new ReplayMarketFrame[4096];
        readonly long started = Stopwatch.GetTimestamp();
        Task input = Task.CompletedTask;
        int next, count;
        bool ended;
        internal ReplayMarketFrame Current { get; private set; }
        TimeSpan Remaining => TimeSpan.FromTicks(Math.Max(0, (budget - Stopwatch.GetElapsedTime(started)).Ticks));
        internal void StartInput() => input = FeedAsync();
        public void CancelInput() => stopping.Cancel();
        public async Task JoinInputAsync()
        { try { await input.ConfigureAwait(false); } catch when (input.IsCompleted) { _ = input.Exception; } }

        async Task FeedAsync()
        {
            using var deadline = new CancellationTokenSource(Remaining, TimeProvider.System);
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(caller, stopping.Token, deadline.Token);
            var token = lifetime.Token;
            var bytes = ArrayPool<byte>.Shared.Rent(65536);
            try
            {
                while (true)
                {
                    var length = await source.ReadAsync(bytes.AsMemory(0, 65536), token).ConfigureAwait(false);
                    while (true)
                    {
                        token.ThrowIfCancellationRequested();
                        if (completed.IsCompleted)
                        { await completed.ConfigureAwait(false); throw new InvalidDataException("Offline decoder stopped before source EOF."); }
                        var status = runtime.PushHistoricalFile(operation, bytes, length);
                        if (status == 0) break;
                        if (status == 2)
                        { await completed.ConfigureAwait(false); throw new InvalidDataException("Offline input closed before source EOF."); }
                        await InputPulse.Reader.ReadAsync(token).ConfigureAwait(false);
                    }
                    if (length == 0) break;
                }
            }
            catch { runtime.CancelHistoricalReader(operation); throw; }
            finally { ArrayPool<byte>.Shared.Return(bytes, true); }
        }

        internal ValueTask<bool> MoveNextAsync(CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested(); caller.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(stopping.IsCancellationRequested, this);
            if (next == count) return RefillAsync(cancellation);
            SetCurrent(); return ValueTask.FromResult(true);
        }

        async ValueTask<bool> RefillAsync(CancellationToken cancellation)
        {
            using var deadline = new CancellationTokenSource(Remaining, TimeProvider.System);
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation, caller, stopping.Token, deadline.Token);
            var token = lifetime.Token;
            using var registration = token.UnsafeRegister(_ => runtime.CancelHistoricalReader(operation), null);
            while (next == count)
            {
                token.ThrowIfCancellationRequested();
                if (input.IsFaulted) await input.ConfigureAwait(false);
                if (completed.IsFaulted || completed.IsCanceled) await completed.ConfigureAwait(false);
                if (ended)
                {
                    await completed.WaitAsync(token).ConfigureAwait(false);
                    await input.WaitAsync(token).ConfigureAwait(false);
                    return false;
                }
                (count, ended) = runtime.DrainReplayFile(operation, rows); next = 0;
                if (count > 0) break;
                if (!ended) await Pulse.Reader.ReadAsync(token).ConfigureAwait(false);
            }
            SetCurrent();
            return true;
        }

        void SetCurrent()
        {
            Current = rows[next++];
            if (Current.Size != 136 || Current.GenerationLow != 0 || Current.GenerationHigh != 0 ||
                Current.Sequence != 0 || Current.Presence is < 1 or > 3 || Current.Warmup != 0 || Current.Reserved != 0)
                throw new InvalidDataException("Malformed or prematurely admitted offline source frame.");
        }

        public async ValueTask DisposeAsync()
        {
            stopping.Cancel(); runtime.CloseHistoricalReader(operation);
            await JoinInputAsync().WaitAsync(Remaining, TimeProvider.System, CancellationToken.None).ConfigureAwait(false);
            try { await completed.WaitAsync(Remaining, TimeProvider.System, CancellationToken.None).ConfigureAwait(false); }
            catch when (completed.IsCompleted) { _ = completed.Exception; }
            stopping.Dispose();
        }
    }
}
