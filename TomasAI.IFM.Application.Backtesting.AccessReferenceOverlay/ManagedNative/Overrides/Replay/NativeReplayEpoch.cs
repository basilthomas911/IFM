using TomasAI.IFM.Application.Backtesting.CaseAccess;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;

namespace TomasAI.IFM.Application.MarketData.Rust.Replay;

/// <summary>Exact offline input. Prices are nanounits and source times are Unix
/// nanoseconds. Size and generation are supplied by the owning managed epoch.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct ReplayMarketFrame
{
    internal uint Size;
    /// <summary>Frozen manifest source identity.</summary>
    public uint Source;
    /// <summary>Application frame sequence and original source ordinal.</summary>
    public ulong Sequence, Ordinal;
    /// <summary>Causal availability, provider event and receive Unix nanoseconds.</summary>
    public long AvailableNs, EventNs, ReceiveNs;
    internal ulong GenerationLow, GenerationHigh;
    /// <summary>Qualified instrument and original provider sequence.</summary>
    public uint Instrument, ProviderSequence;
    /// <summary>Qualified publisher and original DBN schema.</summary>
    public ushort Publisher, Schema;
    /// <summary>Independent normalized flags, quote/trade presence bits and warmup phase.</summary>
    public byte QuoteFlags, Presence, Warmup, TradeFlags;
    /// <summary>Exact bid, ask and execution prices in nanounits.</summary>
    public long Bid, Ask, Price;
    /// <summary>Provider contract quantities and order counts.</summary>
    public uint BidSize, AskSize, BidCount, AskCount, TradeSize;
    /// <summary>Original receive-event delta in nanoseconds.</summary>
    public int DeltaNs;
    /// <summary>Original provider execution action, aggressor, condition flags and depth.</summary>
    public byte Action, Side, DbnFlags, Depth;
    internal uint Reserved;
}

/// <summary>Frozen quote-then-trade output. Only the first Count slots are valid;
/// acknowledged retries produce zero slots and AlreadyCommitted=true.</summary>
public readonly record struct ReplayPublications(uint Count, bool AlreadyCommitted,
    LivePublication First, LivePublication Second);

/// <summary>One provider-free native replay epoch. The module stays loaded for
/// process lifetime. Disposal explicitly abandons any unfinished frame; it never
/// acknowledges durable effects or certifies a completed run.</summary>
public sealed class NativeReplayEpoch : IReplayMarketEpoch
{
    readonly object sync = new();
    readonly Api api;
    readonly ulong low, high;
    ulong handle;

    /// <summary>Immutable worker generation shared by every publication.</summary>
    public Guid Generation { get; }

    /// <summary>Loads a hash-pinned library and creates empty offline state only.</summary>
    public NativeReplayEpoch(string absoluteLibraryPath, string expectedLibrarySha256,
        Guid generation, DateOnly valueDate, DateTimeOffset initialUtc, uint lane = 1, uint capacity = 2048)
    {
        if (generation == Guid.Empty || valueDate == default || initialUtc.Offset != TimeSpan.Zero ||
            lane is < 1 or > 2 || capacity is < 1 or > 4160) throw new ArgumentException("Qualified offline epoch inputs are required.");
        api = Api.Load(absoluteLibraryPath, expectedLibrarySha256);
        Generation = generation;
        Span<byte> bytes = stackalloc byte[16];
        generation.TryWriteBytes(bytes);
        low = BinaryPrimitives.ReadUInt64LittleEndian(bytes);
        high = BinaryPrimitives.ReadUInt64LittleEndian(bytes[8..]);
        var config = new Configuration { Size = 48, Date = checked((uint)(valueDate.Year * 10000 + valueDate.Month * 100 + valueDate.Day)),
            UtcTicks = initialUtc.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks, Low = low, High = high, Capacity = capacity, Lane = lane };
        Check(api.Create(in config, out handle), "create");
    }

    /// <summary>Registers an exact qualified contract and tick size in nanounits.</summary>
    public unsafe void Register(uint instrument, ushort publisher, string contract, long tickNanounits, bool sessionVwap)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contract);
        var name = new UTF8Encoding(false, true).GetBytes(contract);
        if (name.Length > 256) throw new ArgumentOutOfRangeException(nameof(contract));
        lock (sync) { RequireOpen(); fixed (byte* text = name)
            Check(api.Register(handle, low, high, instrument, publisher, tickNanounits, sessionVwap ? 1u : 0u, text, (uint)name.Length), "register"); }
    }

    /// <summary>Freezes the manifest's source-to-instrument membership.</summary>
    public unsafe void RegisterSource(uint source, ReadOnlySpan<uint> instruments)
    {
        if (instruments.Length is < 1 or > 4160) throw new ArgumentOutOfRangeException(nameof(instruments));
        lock (sync) { RequireOpen(); fixed (uint* ids = instruments)
            Check(api.Source(handle, low, high, source, ids, (uint)instruments.Length), "source"); }
    }

    /// <summary>Explicit native clock acknowledgement; no physical time extrapolation.</summary>
    public void AdvanceClock(DateTimeOffset utc)
    {
        if (utc.Offset != TimeSpan.Zero) throw new ArgumentException("UTC is required.", nameof(utc));
        lock (sync) { RequireOpen(); Check(api.Clock(handle, low, high, utc.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks), "clock"); }
    }

    /// <summary>Caller must first verify genuine history coverage and drain seed effects.</summary>
    public void CompleteWarmup(uint instrument)
    { lock (sync) { RequireOpen(); Check(api.Warmup(handle, low, high, instrument), "warmup-complete"); } }

    /// <summary>Returns frozen source/derived state; clock advance remains blocked until Ack.</summary>
    public ReplayPublications Apply(ReplayMarketFrame frame)
    {
        lock (sync)
        {
            RequireOpen(); frame.Size = 136; frame.GenerationLow = low; frame.GenerationHigh = high;
            Check(api.Apply(handle, in frame, out var result), "apply");
            if (result.Size != 1336 || result.Count > 2 || result.AlreadyCommitted > 1 || result.Reserved != 0 ||
                result.Sequence != frame.Sequence || (result.AlreadyCommitted == 1 && result.Count != 0))
                throw new InvalidDataException("Malformed native replay result.");
            Validate(result.First, result.Count > 0); Validate(result.Second, result.Count > 1);
            return new(result.Count, result.AlreadyCommitted == 1, result.First, result.Second);
        }
    }

    void Validate(LivePublication value, bool present)
    {
        if (present && (value.Size != 656 || value.Source.Size != 128 || value.Reserved != 0 ||
            value.Source.GenerationLow != low || value.Source.GenerationHigh != high || value.Source.Kind is < 1 or > 2))
            throw new InvalidDataException("Malformed or foreign-generation replay publication.");
    }

    /// <summary>Call only after this frame's application causal work and durable effects drain.</summary>
    public void Acknowledge(ulong sequence)
    { lock (sync) { RequireOpen(); Check(api.Ack(handle, low, high, sequence), "ack"); } }

    /// <summary>Stops admission while retaining the outstanding frame for drain.</summary>
    public void StopAdmission()
    { lock (sync) { RequireOpen(); Check(api.Stop(handle, low, high), "stop"); } }

    void RequireOpen() => ObjectDisposedException.ThrowIf(handle == 0, this);
    static void Check(int status, string operation)
    { if (status != 0) throw new InvalidOperationException($"Offline replay {operation} rejected (ABI status {status})."); }

    /// <summary>Retires state and fences this epoch, including pending work.</summary>
    public void Dispose()
    {
        lock (sync) { if (handle == 0) return; Check(api.Release(handle, low, high), "release"); handle = 0; }
        GC.SuppressFinalize(this);
    }
    /// <summary>Best-effort retirement if the explicit owner failed to dispose.</summary>
    ~NativeReplayEpoch() { if (handle != 0) api.Release(handle, low, high); }

    [StructLayout(LayoutKind.Sequential)]
    struct Configuration { internal uint Size, Date; internal long UtcTicks; internal ulong Low, High; internal uint Capacity, Lane; internal ulong Reserved; }
    [StructLayout(LayoutKind.Sequential)]
    struct Result { internal uint Size, Count; internal ulong Sequence; internal uint AlreadyCommitted, Reserved; internal LivePublication First, Second; }

    sealed class Api
    {
        static readonly ConcurrentDictionary<string, Lazy<Api>> Loaded = new(StringComparer.OrdinalIgnoreCase);
        readonly string sha256;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int CreateCall(in Configuration config, out ulong handle);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal unsafe delegate int RegisterCall(ulong h, ulong l, ulong u, uint instrument, ushort publisher, long tick, uint vwap, byte* text, uint length);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal unsafe delegate int SourceCall(ulong h, ulong l, ulong u, uint source, uint* ids, uint length);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int ClockCall(ulong h, ulong l, ulong u, long ticks);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int WarmupCall(ulong h, ulong l, ulong u, uint instrument);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int ApplyCall(ulong h, in ReplayMarketFrame frame, out Result result);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int AckCall(ulong h, ulong l, ulong u, ulong sequence);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int EpochCall(ulong h, ulong l, ulong u);
        internal readonly CreateCall Create;
        internal readonly RegisterCall Register;
        internal readonly SourceCall Source;
        internal readonly ClockCall Clock;
        internal readonly WarmupCall Warmup;
        internal readonly ApplyCall Apply;
        internal readonly AckCall Ack;
        internal readonly EpochCall Stop, Release;

        unsafe Api(string path, string expected)
        {
            if (Marshal.SizeOf<Configuration>() != 48 || Marshal.SizeOf<ReplayMarketFrame>() != 136 || Marshal.SizeOf<Result>() != 1336)
                throw new InvalidDataException("Offline replay managed ABI layout mismatch.");
            using var readAccess=NormalEffectAccess.Begin("native-library",path,"Read");
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            sha256 = Convert.ToHexStringLower(SHA256.HashData(file));
            readAccess?.Complete();
            if (!StringComparer.Ordinal.Equals(expected, sha256)) throw new InvalidDataException("Offline replay library SHA-256 mismatch.");
            // Keep the verified file locked against writes/replacement through Load.
            // Never unload a module potentially shared by another native owner.
            using var pinned = NormalEffectAccess.OpenPinnedRead("native-library",path);
            using var access = NormalEffectAccess.Begin("native-library",path,"Read");
            access?.Fence();
            var module = NativeLibrary.Load(path);
            access?.Complete();
            T Bind<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(module, "ifm_market_data_replay_" + name + "_v1"));
            Create = Bind<CreateCall>("create"); Register = Bind<RegisterCall>("register"); Source = Bind<SourceCall>("source");
            Clock = Bind<ClockCall>("clock"); Warmup = Bind<WarmupCall>("warmup_complete"); Apply = Bind<ApplyCall>("apply");
            Ack = Bind<AckCall>("ack"); Stop = Bind<EpochCall>("stop"); Release = Bind<EpochCall>("release");
        }
        internal static Api Load(string path, string expected)
        {
            if (!Path.IsPathFullyQualified(path)) throw new ArgumentException("An absolute native library path is required.", nameof(path));
            if (expected is null || expected.Length != 64 || expected.Any(c => !char.IsAsciiHexDigit(c))) throw new ArgumentException("A SHA-256 is required.", nameof(expected));
            var hash = expected.ToLowerInvariant();
            var fullPath = Path.GetFullPath(path);
            var entry = Loaded.GetOrAdd(fullPath, name => new(() => new(name, hash), LazyThreadSafetyMode.ExecutionAndPublication));
            Api result;
            try { result = entry.Value; }
            catch
            {
                // A rejected hash or missing export must not poison a later valid
                // preparation. Remove only this exact failed Lazy, never a replacement.
                ((ICollection<KeyValuePair<string, Lazy<Api>>>)Loaded).Remove(new(fullPath, entry));
                throw;
            }
            if (!StringComparer.Ordinal.Equals(hash, result.sha256)) throw new InvalidDataException("The loaded native module has another SHA-256.");
            return result;
        }
    }
}
