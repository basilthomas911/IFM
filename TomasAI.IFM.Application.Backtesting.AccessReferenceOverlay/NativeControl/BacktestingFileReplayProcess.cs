using TomasAI.IFM.Application.Backtesting.CaseAccess;
using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MessagePack;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Shared.MarketData.Definitions;

namespace TomasAI.IFM.Application.Backtesting.Control;

/// <summary>Hash-pinned, run-owned Rust child. Only bounded offline protocol
/// operations exist. A protocol/I/O failure retires the child; it cannot resume.</summary>
public sealed class BacktestingFileReplayProcess : IReplayNativeServices, IReplayMarketSessionEpoch, IReplayRangeArchiveDecoder, IReplayNativeProcessIdentity
{
    readonly Process child;
    readonly BacktestingChildProcessJob job;
    readonly FileStream executable;
    readonly SemaphoreSlim serial = new(1, 1);
    // All RPCs hold serial until the parsed payload has been cloned. Reuse only
    // framing scratch; each returned response still owns its exact-sized bytes.
    readonly byte[] responseScratch = new byte[16384];
    readonly ArrayBufferWriter<byte> responseOutput = new();
    readonly object disposalGate = new();
    Task? disposal;
    readonly CancellationTokenSource lifetime;
    readonly Task stderr;
    readonly object errorGate=new();readonly MemoryStream stderrPrefix=new();long stderrBytes;string? stderrSha,stderrFailure;bool stderrEof;int? observedExitCode;string lastOperation="NotStarted";int readinessAccepted;
    public BacktestingNativeProcessDiagnostics Diagnostics
    {
        get{
            bool? exited=observedExitCode.HasValue?true:null;try{if(child is not null){exited=child.HasExited;if(exited.Value)observedExitCode=child.ExitCode;}}catch(InvalidOperationException){}
            lock(errorGate)return new(ProcessIdentity,Volatile.Read(ref readinessAccepted)==1,exited,observedExitCode,lastOperation,operation,stderrBytes,stderrSha,Convert.ToBase64String(stderrPrefix.ToArray()),stderrBytes>stderrPrefix.Length,stderrEof,stderrFailure);
        }
    }

    readonly Guid run;
    readonly ulong low, high;
    readonly TimeSpan physicalBudget;
    ulong operation, nextReader;
    int failed, disposed, closing;
    DateOnly activeDate;
    /// <inheritdoc/>
    public Guid Generation { get; }
    /// <inheritdoc/>
    public Guid SessionEpoch { get; private set; }
    /// <inheritdoc/>
    public bool SupportsSessionHandoff { get; private set; }
    /// <inheritdoc/>
    public bool SupportsArchiveWindow { get; private set; }
    /// <summary>Actual exact child identity, not an inferred native runtime.</summary>
    public StackProcessIdentity ProcessIdentity { get; }
    /// <inheritdoc />
    public int ProcessId => ProcessIdentity.ProcessId;
    public bool IsProcessRunning => Volatile.Read(ref failed)==0&&Volatile.Read(ref disposed)==0&&Volatile.Read(ref closing)==0
        &&new StackProcessInspector().Inspect(ProcessIdentity)==ProcessIdentityStatus.Live;

    /// <summary>Creates only an empty native epoch and retains physical ownership.
    /// The enclosing API Windows job also owns this descendant on controller loss.</summary>
    public BacktestingFileReplayProcess(ReplayLocalFile program, string mutableDirectory, Guid runId, long generation,
        Guid workerGeneration, DateOnly valueDate, DateTimeOffset initialUtc, TimeSpan operationBudget, CancellationToken physicalCancellation = default,
        Guid? initialSessionEpoch = null, uint lane = 1)
        :this(program,mutableDirectory,runId,generation,workerGeneration,valueDate,initialUtc,operationBudget,physicalCancellation,initialSessionEpoch,lane,null) { }
    /// <summary>Observes actual job-owned process identity before any readiness RPC or startup evidence write.</summary>
    public BacktestingFileReplayProcess(ReplayLocalFile program,string mutableDirectory,Guid runId,long generation,
        Guid workerGeneration,DateOnly valueDate,DateTimeOffset initialUtc,TimeSpan operationBudget,CancellationToken physicalCancellation,
        Guid? initialSessionEpoch,uint lane,Action<StackProcessIdentity>? observedStarted)
    {
        if (runId == Guid.Empty || generation <= 0 || workerGeneration == Guid.Empty || valueDate == default || initialUtc.Offset != TimeSpan.Zero
            || operationBudget <= TimeSpan.Zero || operationBudget > TimeSpan.FromMinutes(30) || !Path.IsPathFullyQualified(program.Path)
            || !Directory.Exists(mutableDirectory) || lane is not (1 or 2)) throw new ArgumentException("REPLAY.PROCESS.OWNED_CONFIGURATION_REQUIRED");
        physicalBudget = operationBudget; run = runId; Generation = workerGeneration;
        SessionEpoch = initialSessionEpoch ?? workerGeneration; activeDate = valueDate;
        if (SessionEpoch == Guid.Empty) throw new ArgumentException("REPLAY.PROCESS.SESSION_REQUIRED", nameof(initialSessionEpoch));
        Span<byte> identity = stackalloc byte[16]; workerGeneration.TryWriteBytes(identity);
        low = BinaryPrimitives.ReadUInt64LittleEndian(identity); high = BinaryPrimitives.ReadUInt64LittleEndian(identity[8..]);
        lifetime = CancellationTokenSource.CreateLinkedTokenSource(physicalCancellation);
        var executableAccess=NormalEffectAccess.OpenPinnedRead("native-process",program.Path);
        Exception? constructorPrimary=null;
        try
        {
        executable = new(program.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (executable.Length != program.Bytes || Convert.ToHexStringLower(SHA256.HashData(executable)) != program.Sha256)
        { executable.Dispose(); lifetime.Dispose(); throw new InvalidDataException("REPLAY.PROCESS.EXECUTABLE_CHANGED"); }
        job = new();
        var start = new ProcessStartInfo(program.Path) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = mutableDirectory };
        start.ArgumentList.Add("--backtesting-file-replay"); BacktestingChildEnvironment.Sanitize(start);
        try
        {
            using var startAccess=NormalEffectAccess.Begin("native-process",program.Path,"Provision");
            startAccess?.Fence();
            child = Process.Start(start) ?? throw new InvalidOperationException("REPLAY.PROCESS.START_FAILED");
            startAccess?.Complete();
            job.Assign(child); ProcessIdentity = StackProcessIdentity.Capture(child); observedStarted?.Invoke(ProcessIdentity); stderr = DrainErrorAsync(child.StandardError.BaseStream);
            var session = Bits(SessionEpoch);
            var ready = Call("Create", new { Date = valueDate.Year * 10000 + valueDate.Month * 100 + valueDate.Day,
                UtcTicks = initialUtc.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks, SessionLow = session.Low, SessionHigh = session.High, Lane = lane });
            if (ready.GetProperty("ProcessId").GetInt32() != ProcessIdentity.ProcessId || ready.GetProperty("FrameBytes").GetInt32() != 136
                || ready.GetProperty("PublicationBytes").GetInt32() != 656 || !ready.GetProperty("ProviderFree").GetBoolean()) throw new InvalidDataException("REPLAY.PROCESS.READINESS_INVALID");
            if (ready.TryGetProperty("Lane", out var actualLane) ? actualLane.GetUInt32() != lane : lane != 1)
                throw new InvalidDataException("REPLAY.PROCESS.DATASET_LANE_NOT_ACKNOWLEDGED");
            SupportsSessionHandoff = ready.TryGetProperty("SessionHandoffVersion", out var handoff) && handoff.GetInt32() == 1;
            if (ready.TryGetProperty("ArchiveWindowVersion", out var windowVersion))
            {
                if (windowVersion.GetInt32() != 1) throw new InvalidDataException("REPLAY.PROCESS.ARCHIVE_WINDOW_VERSION_UNSUPPORTED");
                SupportsArchiveWindow = true;
            }
            if (SupportsSessionHandoff ? ready.GetProperty("SessionLow").GetUInt64() != session.Low || ready.GetProperty("SessionHigh").GetUInt64() != session.High
                : SessionEpoch != Generation) throw new InvalidDataException("REPLAY.PROCESS.SESSION_CAPABILITY_MISMATCH");
            Volatile.Write(ref readinessAccepted,1);
            using var parent = Process.GetCurrentProcess();
            BacktestingControlEvidence.WriteOrVerifyAsync(Path.Combine(mutableDirectory, lane == 1 ? "market-data-process.json" : "market-data-process-xcbf.json"), JsonSerializer.SerializeToUtf8Bytes(new
            { Version = 1, RunId = run, Generation = generation, WorkerGeneration = Generation, InitialSessionEpoch = SessionEpoch, SupportsSessionHandoff, SupportsArchiveWindow,
                Controller = StackProcessIdentity.Capture(parent), Worker = ProcessIdentity,
                ExecutableSha256 = program.Sha256, ProviderFree = true, Lane = lane }), default).GetAwaiter().GetResult();
        }
        catch(Exception startupFailure)
        {
            startupFailure.Data["BACKTEST.CONSTRUCTOR.PROCESS_DIAGNOSTICS"]=JsonSerializer.Serialize(Diagnostics);
            if (child is not null)
            {
                if (!child.HasExited) child.Kill(true); child.WaitForExit();
                stderr?.GetAwaiter().GetResult();startupFailure.Data["BACKTEST.CONSTRUCTOR.PROCESS_DIAGNOSTICS"]=JsonSerializer.Serialize(Diagnostics); child.Dispose();
            }
            job.Dispose(); executable.Dispose(); lifetime.Dispose(); throw;
        }
        }
        catch(Exception error){constructorPrimary=error;throw;}
        finally{BacktestingPrimaryFailureLease.Dispose(executableAccess,constructorPrimary);}
    }
    /// <inheritdoc/>
    public void Register(uint instrument, ushort publisher, string contract, long tickNanounits, bool sessionVwap)
        => Call("Register", new { Instrument = instrument, Publisher = publisher, Contract = contract, Tick = tickNanounits, Vwap = sessionVwap });
    /// <inheritdoc/>
    public void RegisterSource(uint source, ReadOnlySpan<uint> instruments) => Call("Source", new { Source = source, Instruments = instruments.ToArray() });
    /// <inheritdoc/>
    public void AdvanceClock(DateTimeOffset utc)
    { if (utc.Offset != TimeSpan.Zero) throw new ArgumentException("UTC required.", nameof(utc)); Call("Clock", new { UtcTicks = utc.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks }); }
    /// <inheritdoc/>
    public void CompleteWarmup(uint instrument) => Call("Warmup", new { Instrument = instrument });
    /// <inheritdoc/>
    public ReplayPublications Apply(ReplayMarketFrame frame) => ReplayProcessWire.DecodePublications(Bytes(Call("Apply", new
        { Bytes = Convert.ToBase64String(ReplayProcessWire.EncodeFrame(frame, Generation)) })), frame.Sequence, Generation);
    /// <inheritdoc/>
    public void Acknowledge(ulong sequence) => Call("Ack", new { Sequence = sequence });
    /// <inheritdoc/>
    public void StopAdmission() { if (Volatile.Read(ref failed) == 0 && Volatile.Read(ref disposed) == 0 && Volatile.Read(ref closing) == 0) Call("Stop", new { }); }

    /// <inheritdoc/>
    /// <remarks>The requested budget applies separately to archive verification
    /// and each read response. Parent business processing between yielded rows
    /// is governed by the run's overall cancellation, never this I/O watchdog.</remarks>
    public IAsyncEnumerable<ReplayMarketFrame> ReadReplayMbp10Async(Stream verifiedInput, string path, long length, string sha256,
        string dataset, uint source, TimeSpan budget, CancellationToken physicalCancellation = default)
        => ReadReplayMbp10CoreAsync(verifiedInput, path, length, sha256, dataset, source, null, budget, physicalCancellation);

    /// <inheritdoc/>
    public IAsyncEnumerable<ReplayMarketFrame> ReadReplayMbp10RangeAsync(Stream verifiedInput, string path, long length, string sha256,
        string dataset, uint source, ReplayArchiveWindow window, TimeSpan budget, CancellationToken physicalCancellation = default)
    {
        ArgumentNullException.ThrowIfNull(window); window.Validate();
        if (!SupportsArchiveWindow) throw new NotSupportedException("REPLAY.PROCESS.ARCHIVE_WINDOW_UNSUPPORTED");
        return ReadReplayMbp10CoreAsync(verifiedInput, path, length, sha256, dataset, source, window, budget, physicalCancellation);
    }

    async IAsyncEnumerable<ReplayMarketFrame> ReadReplayMbp10CoreAsync(Stream verifiedInput, string path, long length, string sha256,
        string dataset, uint source, ReplayArchiveWindow? window, TimeSpan budget,
        [EnumeratorCancellation] CancellationToken physicalCancellation)
    {
        if (verifiedInput is not FileStream file || !file.CanRead || Path.GetFullPath(file.Name) != Path.GetFullPath(path)
            || file.Length != length || budget <= TimeSpan.Zero || budget > TimeSpan.FromMinutes(30)) throw new InvalidDataException("REPLAY.PROCESS.VERIFIED_FILE_HANDLE_REQUIRED");
        // This iterator is intentionally suspended while the parent drains an
        // admitted business frame. Bound actual child I/O, not that causal work.
        using var archiveAccess=NormalEffectAccess.OpenPinnedRead("native-archive",path);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(physicalCancellation, lifetime.Token);
        var session = SessionEpoch;
        ulong reader;
        await serial.WaitAsync(stop.Token).ConfigureAwait(false); try { reader = checked(++nextReader); } finally { serial.Release(); }
        object open = window is null
            ? new { Reader = reader, Path = path, Length = length, Sha256 = sha256, Dataset = dataset, Source = source,
                BudgetMs = checked((ulong)Math.Ceiling(budget.TotalMilliseconds)) }
            : new { Reader = reader, Path = path, Length = length, Sha256 = sha256, Dataset = dataset, Source = source,
                BudgetMs = checked((ulong)Math.Ceiling(budget.TotalMilliseconds)), window.FromAvailableNs, window.ToAvailableNsExclusive,
                window.ExpectedInstrument, window.ExpectedPublisher, window.ExpectedSchema };
        await NormalEffectAccess.RunAsync("native-archive",path,"Read",()=>CallAsync("Open", open, stop.Token, session, session, operationBudget: budget)).ConfigureAwait(false);
        try
        {
            while (true)
            {
                if (session != SessionEpoch) throw new InvalidOperationException("REPLAY.PROCESS.READER_SESSION_RETIRED");
                var result = await CallAsync("Read", new { Reader = reader }, stop.Token, session, session, operationBudget: budget).ConfigureAwait(false);
                var bytes = Bytes(result); var ended = result.GetProperty("Ended").GetBoolean();
                if (ended && bytes.Length != 0) throw new InvalidDataException("REPLAY.PROCESS.READER_END_INVALID");
                if (ended) break;
                var rows = ReplayProcessWire.DecodeArchive(bytes);
                if (rows.Length == 0) throw new InvalidDataException("REPLAY.PROCESS.READER_EMPTY_BATCH");
                foreach (var row in rows)
                {
                    if (session != SessionEpoch) throw new InvalidOperationException("REPLAY.PROCESS.READER_SESSION_RETIRED");
                    if (window is not null && (row.AvailableNs < window.FromAvailableNs || row.AvailableNs >= window.ToAvailableNsExclusive
                        || row.Instrument != window.ExpectedInstrument || row.Publisher != window.ExpectedPublisher
                        || row.Schema != window.ExpectedSchema || row.Ordinal > long.MaxValue))
                        throw new InvalidDataException("REPLAY.PROCESS.ARCHIVE_WINDOW_RESPONSE_INVALID");
                    yield return row;
                }
            }
        }
        finally { if (session == SessionEpoch && Volatile.Read(ref failed) == 0 && Volatile.Read(ref disposed) == 0)
                await CallAsync("Close", new { Reader = reader }, CancellationToken.None, session, session,
                    operationBudget: TimeSpan.FromSeconds(5), cleanup: true).ConfigureAwait(false); }
    }
    /// <inheritdoc/>
    public async ValueTask HandoffSessionAsync(ReplayNativeSessionHandoff handoff, CancellationToken physicalCancellation = default)
    {
        ArgumentNullException.ThrowIfNull(handoff);
        if (!SupportsSessionHandoff) throw new NotSupportedException("REPLAY.PROCESS.SESSION_HANDOFF_UNSUPPORTED");
        if (handoff.ExpectedSessionEpoch != SessionEpoch || handoff.NextSessionEpoch == Guid.Empty || handoff.NextSessionEpoch == SessionEpoch
            || handoff.NextValueDate <= activeDate || handoff.AcknowledgedUtc.Offset != TimeSpan.Zero || handoff.NextUtc != handoff.AcknowledgedUtc
            || handoff.NextUtc.Offset != TimeSpan.Zero || handoff.Contracts.Count is < 1 or > 16 || handoff.Sources.Count is < 1 or > 128)
            throw new InvalidDataException("REPLAY.PROCESS.SESSION_HANDOFF_INVALID");
        var contracts = handoff.Contracts.ToArray(); var sources = handoff.Sources.Select(source => source with { Instruments = source.Instruments.ToArray() }).ToArray();
        if (contracts.Any(contract => contract.Instrument == 0 || contract.Publisher == 0 || contract.TickNanounits <= 0 || string.IsNullOrWhiteSpace(contract.Contract) || Encoding.UTF8.GetByteCount(contract.Contract) > 256)
            || contracts.Select(contract => contract.Instrument).Distinct().Count() != contracts.Length
            || sources.Any(source => source.Source == 0 || source.Instruments.Length is < 1 or > 16 || source.Instruments.Distinct().Count() != source.Instruments.Length
                || source.Instruments.Any(id => !contracts.Any(contract => contract.Instrument == id))) || sources.Select(source => source.Source).Distinct().Count() != sources.Length)
            throw new InvalidDataException("REPLAY.PROCESS.SESSION_MAPPING_INVALID");
        var old = Bits(handoff.ExpectedSessionEpoch); var next = Bits(handoff.NextSessionEpoch);
        var date = handoff.NextValueDate.Year * 10000 + handoff.NextValueDate.Month * 100 + handoff.NextValueDate.Day;
        var ticks = handoff.AcknowledgedUtc.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks;
        await CallAsync("Handoff", new { ExpectedSessionLow = old.Low, ExpectedSessionHigh = old.High, NextSessionLow = next.Low, NextSessionHigh = next.High,
            handoff.LastAcknowledgedSequence, AcknowledgedTicks = ticks, NextTicks = ticks, NextDate = date, Contracts = contracts, Sources = sources },
            physicalCancellation, handoff.ExpectedSessionEpoch, handoff.NextSessionEpoch, result =>
            {
                if (result.GetProperty("SessionLow").GetUInt64() != next.Low || result.GetProperty("SessionHigh").GetUInt64() != next.High
                    || result.GetProperty("Date").GetInt32() != date || result.GetProperty("UtcTicks").GetInt64() != ticks
                    || result.GetProperty("PreviousLastAcknowledgedSequence").GetUInt64() != handoff.LastAcknowledgedSequence
                    || !result.GetProperty("ReadersJoined").GetBoolean() || result.GetProperty("WarmupComplete").GetBoolean()
                    || result.GetProperty("ClosedReaders").GetInt32() is < 0 or > 4) throw new InvalidDataException("REPLAY.PROCESS.SESSION_HANDOFF_UNQUALIFIED");
                SessionEpoch = handoff.NextSessionEpoch; activeDate = handoff.NextValueDate;
            }).ConfigureAwait(false);
    }
    /// <inheritdoc/>
    public ExactInstrumentDefinition ProjectDefinition(string dataset, string source)
    {
        var row = JsonSerializer.Deserialize<NativeContractDefinition>(Bytes(Call("Definition", new { Dataset = dataset, Json = source })))
            ?? throw new InvalidDataException("REPLAY.PROCESS.DEFINITION_EMPTY");
        return new() { Dataset = row.Dataset, Json = source, PublisherId = row.Publisher, InstrumentId = row.Instrument, RawSymbol = row.Symbol, Asset = row.Asset,
            InstrumentClass = row.Class, Currency = row.Currency, Exchange = row.Exchange, ReceivedNanoseconds = row.ReceivedNanoseconds,
            EventNanoseconds = row.EventNanoseconds, Deleted = row.Deleted,
            Summary = new() { Dataset = row.Dataset, RawSymbol = row.Symbol, Ticker = row.Asset, Underlying = row.Underlying, Instrument = new(row.Publisher, row.Instrument),
                ContractKind = (ContractKind)row.Kind, UnderlyingInstrumentId = row.UnderlyingInstrument, ContractMultiplier = row.Multiplier, StrikePrice = row.Strike,
                MinimumPriceIncrement = row.Tick, MinimumPriceIncrementAmount = row.TickAmount, ExpirationTimestampNanoseconds = row.Expiration,
                ActivationTimestampNanoseconds = row.Activation, MaturityDate = row.Maturity, MaturityWeek = row.MaturityWeek, Currency = row.Currency,
                SettlementCurrency = row.SettlementCurrency, Exchange = row.Exchange, SecurityType = row.SecurityType, Cfi = row.Cfi, UnitOfMeasure = row.UnitOfMeasure } };
    }
    /// <inheritdoc/>
    public FuturesContractV3ReadModel ProjectFuture(ExactInstrumentDefinition definition, string canonicalId, string? fallbackCurrency, bool onTheRun, bool rollover)
    {
        var result = MessagePackSerializer.Deserialize<NativeConfiguredFutureResult>(Bytes(Call("Future", new { Dataset = definition.Dataset, Json = definition.Json,
            Contract = canonicalId, Fallback = fallbackCurrency, OnTheRun = onTheRun, Rollover = rollover })), MessagePackSerializerOptions.Standard.WithSecurity(MessagePackSecurity.UntrustedData));
        if (result.Failure is not null || result.Models is not { Length: 1 }) throw new InvalidDataException("REPLAY.PROCESS.FUTURE_MAPPING_INVALID");
        return result.Models[0];
    }
    JsonElement Call(string kind, object payload) => CallAsync(kind, payload, CancellationToken.None).GetAwaiter().GetResult();
    async Task<JsonElement> CallAsync(string kind, object payload, CancellationToken cancellation, Guid? requestSession = null, Guid? responseSession = null,
        Action<JsonElement>? validateAndCommit = null, TimeSpan? operationBudget = null, bool cleanup = false)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0 || Volatile.Read(ref closing) != 0 && !cleanup, this);
        using var deadline = new CancellationTokenSource(operationBudget ?? physicalBudget, TimeProvider.System);
        // Admission cancellation must not cancel ownership cleanup. Only the
        // explicit Close/Release callers use this separate physical budget;
        // Clock/Apply/Ack still obey the original lifetime and are never replayed.
        using var stop = cleanup ? CancellationTokenSource.CreateLinkedTokenSource(cancellation, deadline.Token)
            : CancellationTokenSource.CreateLinkedTokenSource(cancellation, deadline.Token, lifetime.Token);
        await serial.WaitAsync(stop.Token).ConfigureAwait(false);
        try
        {
            Volatile.Write(ref lastOperation,kind);
            if (Volatile.Read(ref failed) != 0)
            {
                if (cleanup) return default; // A retired child is joined below, never resumed.
                throw new InvalidOperationException("REPLAY.PROCESS.RETIRED");
            }
            var id = checked(++operation); var session = Bits(requestSession ?? SessionEpoch);
            var request = JsonSerializer.Serialize(new { Version = 1, RunId = run.ToString("N"), GenerationLow = low, GenerationHigh = high,
                SessionLow = session.Low, SessionHigh = session.High, Operation = id, Kind = kind, Payload = payload });
            if (Encoding.UTF8.GetByteCount(request) > 1_048_575) throw new InvalidDataException("REPLAY.PROCESS.REQUEST_BOUND");
            await child.StandardInput.WriteLineAsync(request.AsMemory(), stop.Token).ConfigureAwait(false);
            using var response = JsonDocument.Parse(await ReadResponseAsync(child.StandardOutput.BaseStream, stop.Token, responseScratch, responseOutput).ConfigureAwait(false));
            var root = response.RootElement;
            if (root.GetProperty("Version").GetInt32() != 1 || root.GetProperty("RunId").GetString() != run.ToString("N")
                || root.GetProperty("GenerationLow").GetUInt64() != low || root.GetProperty("GenerationHigh").GetUInt64() != high
                || root.GetProperty("Operation").GetUInt64() != id) throw new InvalidDataException("REPLAY.PROCESS.RESPONSE_FENCED");
            if (root.GetProperty("Error").ValueKind != JsonValueKind.Null)
            {
                var code = root.GetProperty("Error").GetString();
                var remote=root.GetProperty("Error").GetRawText();var error=new InvalidOperationException(code is { Length: <= 128 } && code.StartsWith("REPLAY.", StringComparison.Ordinal) ? code : "REPLAY.PROCESS.OPERATION_FAILED");
                error.Data["BACKTEST.PROCESS.REMOTE_ERROR_PREFIX"]=remote.Length<=4096?remote:remote[..4096];error.Data["BACKTEST.PROCESS.REMOTE_ERROR_SHA256"]=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(remote)));throw error;
            }
            var expectedSession = Bits(responseSession ?? SessionEpoch);
            if (SupportsSessionHandoff && (root.GetProperty("SessionLow").GetUInt64() != expectedSession.Low || root.GetProperty("SessionHigh").GetUInt64() != expectedSession.High))
                throw new InvalidDataException("REPLAY.PROCESS.RESPONSE_SESSION_FENCED");
            var result = root.GetProperty("Payload").Clone(); validateAndCommit?.Invoke(result); return result;
        }
        catch (Exception failure)
        {
            failure.Data["BACKTEST.PROCESS.OPERATION_KIND"]=kind;failure.Data["BACKTEST.PROCESS.BEFORE_TERMINATION"]=JsonSerializer.Serialize(Diagnostics);
            Interlocked.Exchange(ref failed, 1);
            try { await TerminateAsync().ConfigureAwait(false);failure.Data["BACKTEST.PROCESS.AFTER_TERMINATION"]=JsonSerializer.Serialize(Diagnostics); }
            catch (Exception terminationFailure) { throw new AggregateException("REPLAY.PROCESS.OPERATION_AND_TERMINATION_FAILED", failure, terminationFailure); }
            throw;
        }
        finally { serial.Release(); }
    }
    static byte[] Bytes(JsonElement result) => result.GetProperty("Bytes").GetBytesFromBase64();
    static (ulong Low, ulong High) Bits(Guid identity)
    { Span<byte> bytes = stackalloc byte[16]; identity.TryWriteBytes(bytes); return (BinaryPrimitives.ReadUInt64LittleEndian(bytes), BinaryPrimitives.ReadUInt64LittleEndian(bytes[8..])); }
    internal static async Task<byte[]> ReadResponseAsync(Stream source, CancellationToken cancellation,
        byte[] buffer, ArrayBufferWriter<byte> output)
    {
        output.Clear();
        while (true)
        {
            var count = await source.ReadAsync(buffer, cancellation).ConfigureAwait(false);
            if (count == 0) throw new EndOfStreamException("REPLAY.PROCESS.RESPONSE_EOF");
            var end = buffer.AsSpan(0, count).IndexOf((byte)'\n'); var take = end < 0 ? count : end;
            if (output.WrittenCount + take > 1_048_576) throw new InvalidDataException("REPLAY.PROCESS.RESPONSE_BOUND");
            output.Write(buffer.AsSpan(0, take));
            if (end >= 0) { if (end != count - 1) throw new InvalidDataException("REPLAY.PROCESS.UNSOLICITED_RESPONSE"); return output.WrittenSpan.ToArray(); }
        }
    }
    async Task TerminateAsync()
    {
        if (!child.HasExited) child.Kill(true);
        await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20), TimeProvider.System).ConfigureAwait(false);
        await job.TerminateAndJoinAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(false);
    }
    async Task DrainErrorAsync(Stream stream)
    {
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);var buffer=new byte[8192];
        try{int read;while((read=await stream.ReadAsync(buffer).ConfigureAwait(false))>0){hash.AppendData(buffer,0,read);lock(errorGate){stderrBytes=checked(stderrBytes+read);var keep=(int)Math.Min(read,65536-stderrPrefix.Length);if(keep>0)stderrPrefix.Write(buffer,0,keep);}}lock(errorGate){stderrSha=Convert.ToHexStringLower(hash.GetHashAndReset());stderrEof=true;}}
        catch(Exception failure){lock(errorGate)stderrFailure=failure.GetType().Name+": "+failure.Message;throw;}
    }

    /// <inheritdoc/>
    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();
    /// <inheritdoc/>
    public ValueTask DisposeAsync()
    {
        lock (disposalGate) return new(disposal ??= DisposeCoreAsync());
    }
    async Task DisposeCoreAsync()
    {
        Interlocked.Exchange(ref closing, 1);
        Exception? releaseFailure = null;
        try
        {
            if (Volatile.Read(ref failed) == 0 && !child.HasExited)
            {
                await CallAsync("Release", new { }, CancellationToken.None,
                    operationBudget: TimeSpan.FromSeconds(5), cleanup: true).ConfigureAwait(false);
                try { await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5), TimeProvider.System).ConfigureAwait(false); }
                catch (TimeoutException) { /* Bounded teardown below still joins the owned process. */ }
            }
        }
        catch (Exception failure) { releaseFailure = failure; }
        try
        {
            if (Interlocked.Exchange(ref disposed, 1) == 0)
            {
                try
                {
                    lifetime.Cancel(); await TerminateAsync().ConfigureAwait(false);
                    await stderr.WaitAsync(TimeSpan.FromSeconds(20), TimeProvider.System).ConfigureAwait(false);
                    if (!await serial.WaitAsync(TimeSpan.FromSeconds(20), CancellationToken.None).ConfigureAwait(false))
                        throw new TimeoutException("REPLAY.PROCESS.PROTOCOL_CLEANUP_NOT_JOINED");
                    serial.Release();
                }
                finally { try{if(child.HasExited)observedExitCode=child.ExitCode;}catch(InvalidOperationException){} child.Dispose(); job.Dispose(); executable.Dispose(); lifetime.Dispose(); serial.Dispose(); }
            }
        }
        catch (Exception cleanup)
        {
            if (releaseFailure is not null)
                throw new AggregateException("REPLAY.PROCESS.RELEASE_AND_JOIN_FAILED", releaseFailure, cleanup);
            throw;
        }
        if (releaseFailure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(releaseFailure).Throw();
    }
}


