using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Shared.MarketData.Definitions;

namespace TomasAI.IFM.Application.MarketData.Rust.Replay;

/// <summary>Observed identity of a separate native file-replay process.</summary>
public interface IReplayNativeProcessIdentity
{
    /// <summary>OS process ID verified against the native child's startup handshake.</summary>
    int ProcessId { get; }
    /// <summary>True only while this admitted child remains alive and has not failed or entered retirement.</summary>
    bool IsProcessRunning { get; }
}

/// <summary>Provider-free epoch owner; transport does not change causal acknowledgement.</summary>
public interface IReplayMarketEpoch : IDisposable
{
    /// <summary>Immutable worker generation.</summary>
    Guid Generation { get; }
    /// <summary>Registers exact source contract economics.</summary>
    void Register(uint instrument, ushort publisher, string contract, long tickNanounits, bool sessionVwap);
    /// <summary>Freezes source membership.</summary>
    void RegisterSource(uint source, ReadOnlySpan<uint> instruments);
    /// <summary>Acknowledges an explicit logical clock instant.</summary>
    void AdvanceClock(DateTimeOffset utc);
    /// <summary>Confirms genuine completed history for an instrument.</summary>
    void CompleteWarmup(uint instrument);
    /// <summary>Freezes publications until application acknowledgement.</summary>
    ReplayPublications Apply(ReplayMarketFrame frame);
    /// <summary>Only after the application's actual causal work drains.</summary>
    void Acknowledge(ulong sequence);
    /// <summary>Stops new admission while retaining the pending frame.</summary>
    void StopAdmission();
}

/// <summary>Exact file decoding. Caller retains its verified immutable handle;
/// a separate process independently hashes and retains the same local archive.</summary>
public interface IReplayMarketArchiveDecoder
{
    /// <summary>Returns original source frames without admitting them to the epoch.</summary>
    IAsyncEnumerable<ReplayMarketFrame> ReadReplayMbp10Async(Stream verifiedInput, string path, long length, string sha256,
        string dataset, uint source, TimeSpan physicalBudget, CancellationToken physicalCancellation = default);
}

/// <summary>Immutable availability interval and mapping validated before any
/// prefix record is discarded. Original global source ordinals are retained.</summary>
public sealed record ReplayArchiveWindow(long FromAvailableNs, long ToAvailableNsExclusive,
    uint ExpectedInstrument, ushort ExpectedPublisher, ushort ExpectedSchema = 2)
{
    /// <summary>Rejects unbounded, inverted or unsupported offline windows.</summary>
    public void Validate()
    {
        if (FromAvailableNs <= 0 || ToAvailableNsExclusive <= FromAvailableNs || ExpectedInstrument == 0
            || ExpectedPublisher == 0 || ExpectedSchema != 2)
            throw new ArgumentException("REPLAY.PROCESS.ARCHIVE_WINDOW_INVALID");
    }
}

/// <summary>Optional standalone decoder capability. Legacy and in-process
/// decoders keep their original unbounded read and caller-side filtering.</summary>
public interface IReplayRangeArchiveDecoder : IReplayMarketArchiveDecoder
{
    /// <summary>True only after an exact supported child handshake.</summary>
    bool SupportsArchiveWindow { get; }
    /// <summary>Returns only the exact availability interval, validating source
    /// mapping before discarded prefix records and preserving original fields.</summary>
    IAsyncEnumerable<ReplayMarketFrame> ReadReplayMbp10RangeAsync(Stream verifiedInput, string path, long length, string sha256,
        string dataset, uint source, ReplayArchiveWindow window, TimeSpan physicalBudget,
        CancellationToken physicalCancellation = default);
}

/// <summary>Complete file-backed native boundary used by the product worker,
/// including definition/economics conversion; never a live provider fallback.</summary>
public interface IReplayNativeServices : IReplayMarketEpoch, IReplayMarketArchiveDecoder, IAsyncDisposable
{
    /// <summary>Projects exact raw provider reference data through Rust.</summary>
    ExactInstrumentDefinition ProjectDefinition(string dataset, string source);
    /// <summary>Uses the same Rust configured-futures mapper as live metadata.</summary>
    FuturesContractV3ReadModel ProjectFuture(ExactInstrumentDefinition definition, string canonicalId, string? fallbackCurrency, bool onTheRun, bool rollover);
}

/// <summary>Exact immutable registration for a new dated native book.</summary>
public sealed record ReplayNativeSessionContract(uint Instrument, ushort Publisher, string Contract, long TickNanounits, bool SessionVwap);
/// <summary>Frozen source-to-instrument membership for a session.</summary>
public sealed record ReplayNativeSessionSource(uint Source, uint[] Instruments);
/// <summary>Acknowledged native session transition. Logical time must already
/// equal NextUtc; this operation never skips timers or advances the parent clock.</summary>
public sealed record ReplayNativeSessionHandoff(Guid ExpectedSessionEpoch, ulong LastAcknowledgedSequence, DateTimeOffset AcknowledgedUtc,
    Guid NextSessionEpoch, DateOnly NextValueDate, DateTimeOffset NextUtc, IReadOnlyList<ReplayNativeSessionContract> Contracts,
    IReadOnlyList<ReplayNativeSessionSource> Sources);
/// <summary>Optional capability. A single-date decoder never pretends it can
/// move a running application into another session.</summary>
public interface IReplayMarketSessionEpoch : IReplayMarketEpoch
{
    /// <summary>Exact book/VWAP stream epoch, independent of worker generation.</summary>
    Guid SessionEpoch { get; }
    /// <summary>True only after the child explicitly acknowledged this capability.</summary>
    bool SupportsSessionHandoff { get; }
    /// <summary>Requires old native ACK and joins readers before fresh book admission.</summary>
    ValueTask HandoffSessionAsync(ReplayNativeSessionHandoff handoff, CancellationToken physicalCancellation = default);
}

/// <summary>Compatibility adapter for existing in-process technical tests.
/// Product composition explicitly supplies a separate process implementation.</summary>
public sealed class NativeReplayArchiveDecoder(NativeMarketDataRuntime runtime) : IReplayMarketArchiveDecoder
{
    /// <inheritdoc/>
    public IAsyncEnumerable<ReplayMarketFrame> ReadReplayMbp10Async(Stream verifiedInput, string path, long length, string sha256,
        string dataset, uint source, TimeSpan physicalBudget, CancellationToken physicalCancellation = default)
        => runtime.ReadReplayMbp10Async(verifiedInput, dataset, source, physicalBudget, physicalCancellation);
}
