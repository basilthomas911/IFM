using System.Globalization;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using MessagePack;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Domain.MarketData.Feed.Shared;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Shared;

namespace TomasAI.IFM.Application.Storage.TradeTickQuoteDb.FileArchive;

/// <summary>Explicit cold preparation inputs. No discovery or priced acquisition occurs on a read.</summary>
public sealed class FileArchiveRawStoreOptions
{
    public string RootDirectory { get; set; } = string.Empty;
    public int PreparationBudgetSeconds { get; set; } = 120;
    public int MaximumPreparedRecords { get; set; } = 2_000_000;
    public List<FileArchiveScopeOptions> Scopes { get; set; } = [];
    public List<FileArchiveSourceOptions> Sources { get; set; } = [];
}

public sealed class FileArchiveScopeOptions
{
    public string ContractId { get; set; } = string.Empty;
    public DateOnly ValueDate { get; set; }
    public long SessionStartNs { get; set; }
    public long SessionEndNs { get; set; }
    public long? InitialCoverageEndNs { get; set; }
    public bool AllowLiveContinuation { get; set; }
    public Guid LiveContinuationSourceEpoch { get; set; }
    public long LiveContinuationNextOrdinal { get; set; }
    public long LiveContinuationStartNs { get; set; }
    public RawArchiveScope ToScope() => new(ContractId, ValueDate, SessionStartNs, SessionEndNs);
}

/// <summary>Reviewed actual definition facts from the immutable definition file, not an inferred symbol suffix.</summary>
public sealed class FileArchiveDefinitionProof
{
    public string RelativePath { get; set; } = string.Empty;
    public long Bytes { get; set; }
    public string Sha256 { get; set; } = string.Empty;
    public string RawSymbol { get; set; } = string.Empty;
    public uint InstrumentId { get; set; }
    public ushort PublisherId { get; set; }
    public long ExpirationNs { get; set; }
}

public sealed class FileArchiveSourceOptions
{
    public string SourceId { get; set; } = string.Empty;
    public string RelativePath { get; set; } = string.Empty;
    public long Bytes { get; set; }
    public ushort Schema { get; set; } = 1;
    public uint InstrumentId { get; set; }
    public ushort PublisherId { get; set; }
    public long CoverageStartNs { get; set; }
    public long CoverageEndNs { get; set; }
    public string ContractId { get; set; } = string.Empty;
    public bool IncludeTrades { get; set; } = true;
    public bool IncludeQuotes { get; set; } = true;
    public bool ContainsOtherInstruments { get; set; }
    public long? TickIdBase { get; set; }
    public FileArchiveDefinitionProof Definition { get; set; } = new();
}

/// <summary>Resident prepared ES raw reads. Missing scopes, unsupported writes and schema access never fall through to Scylla.</summary>
public sealed class FileArchiveRawStore
{
    readonly FileArchiveRawStoreOptions options;
    readonly IRawArchiveLoader loader;
    readonly SemaphoreSlim preparation = new(1, 1);
    readonly Dictionary<(string Contract, DateOnly Date), RawArchivePreparedData> preparedData = [];
    readonly ObservedRawArchiveCache observed;
    IReadOnlyDictionary<(string Contract, DateOnly Date), PreparedRawArchiveReader>? prepared;

    public FileArchiveRawStore(FileArchiveRawStoreOptions options, NativeMarketDataRuntime runtime)
        : this(options, new NativeDbnRawArchiveLoader(runtime, ResolveFiles(options),
            TimeSpan.FromSeconds(options.PreparationBudgetSeconds), options.MaximumPreparedRecords)) { }

    /// <summary>Decoder-neutral seam for isolated qualification; source receipt checks still run before preparation.</summary>
    public FileArchiveRawStore(FileArchiveRawStoreOptions options, IRawArchiveLoader loader)
    {
        ArgumentNullException.ThrowIfNull(options); ArgumentNullException.ThrowIfNull(loader);
        this.options = options; this.loader = loader;
        ValidateScopes(options);
        observed = new(options, (contract, date) => preparedData.GetValueOrDefault((contract, date)));
    }

    public bool IsPrepared => Volatile.Read(ref prepared) is not null;
    public async Task PrepareAsync(CancellationToken token = default)
    {
        if (IsPrepared) return;
        await preparation.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (IsPrepared) return;
            // Definition proofs are cold publication facts. Check their actual retained bytes once, never per query.
            foreach (var source in options.Sources) await ValidateDefinitionAsync(options.RootDirectory, source, token).ConfigureAwait(false);
            Dictionary<(string, DateOnly), PreparedRawArchiveReader> next = [];
            Dictionary<(string, DateOnly), RawArchivePreparedData> nextData = [];
            long total = 0;
            foreach (var item in options.Scopes)
            {
                var scope = item.ToScope();
                var initialEnd = item.InitialCoverageEndNs ?? scope.SessionEndNs;
                var data = await loader.LoadAsync(scope with { SessionEndNs = initialEnd }, token).ConfigureAwait(false);
                data = data with { Records = data.Records.ToArray() };
                total = checked(total + data.Records.Count);
                if (total > options.MaximumPreparedRecords) throw new InvalidDataException("The selected scopes exceed the explicit resident memory record limit.");
                var reader = await PreparedRawArchiveReader.CreateAsync(new Loaded(data), scope, scope.SessionEndNs, token).ConfigureAwait(false);
                next.Add((scope.ContractId, scope.ValueDate), reader);
                nextData.Add((scope.ContractId, scope.ValueDate), data);
            }
            foreach (var data in nextData) preparedData.Add(data.Key, data.Value);
            Volatile.Write(ref prepared, next);
        }
        finally { preparation.Release(); }
    }

    public ITradeTickQuoteDbContext CreateContext(Func<long>? evaluationCutoffNs = null,
        Func<Func<string, ulong, long, bool>>? captureRecordAdmission = null)
        => FileArchiveTradeContext.Create(this, evaluationCutoffNs ?? UtcNowNs, captureRecordAdmission);

    public PreparedRawArchiveReader ReadScope(string contractId, DateOnly valueDate, long evaluationCutoffNs)
    {
        var readers = Volatile.Read(ref prepared) ?? throw new InvalidOperationException("File raw store must be explicitly prepared before ES startup or Run.");
        if (!readers.TryGetValue((contractId, valueDate), out var reader))
            throw new RawArchiveCoverageException($"No prepared ES file scope for {contractId} value date {valueDate:yyyy-MM-dd}; no database fallback is permitted.");
        return reader.WithEvaluationCutoff(evaluationCutoffNs);
    }

    /// <summary>Called only after immutable binary publication. Rotation/restart epochs provide observations, never history coverage.</summary>
    public void AppendBatch(RawFuturesStorageBatch batch)
    {
        RequirePrepared();
        observed.Append(batch);
    }

    public FileArchiveProjectionStatus ProjectionStatus => observed.Status;
    internal void RequirePrepared()
    {
        if (!IsPrepared) throw new InvalidOperationException("Prepare the file raw store before reading or projecting original observations.");
    }
    PreparedRawArchiveReader? TryHistorical(string contract, DateOnly date, long cutoff)
    {
        RequirePrepared();
        if (!options.Sources.Any(source => source.ContractId == contract) && !observed.HasContract(contract))
            throw new RawArchiveCoverageException("The requested ES contract has no qualified definition mapping.");
        return Volatile.Read(ref prepared)!.TryGetValue((contract, date), out var reader) ? reader.WithEvaluationCutoff(cutoff) : null;
    }
    internal async Task<IReadOnlyList<BootstrapTradeRow>> LatestTradesAsync(string contract, DateOnly date, long cutoff, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var history = TryHistorical(contract, date, cutoff);
        var latest = observed.Trades(contract, date, cutoff);
        var original = history is null ? Array.Empty<BootstrapTradeRow>() : await history.GetLatestRawFuturesTradesAsync(contract, date, token).ConfigureAwait(false);
        // At most two 64-row sets; raw windows/aggregates never use this observed-only selection.
        return original.Concat(latest.Select(e => e.Row.Trade!)).OrderByDescending(t => t.EventNanoseconds)
            .ThenByDescending(t => t.ReceiveNanoseconds).ThenByDescending(t => t.Sequence).Take(64).ToArray();
    }
    internal async Task<global::TomasAI.IFM.Domain.MarketData.Feed.Shared.ViewModels.FuturesTickDataV2ReadModel?> LatestTickAsync(string contract, DateOnly date, long cutoff)
    {
        var history = TryHistorical(contract, date, cutoff); var actual = observed.Trades(contract, date, cutoff).FirstOrDefault();
        var prior = history is null ? Array.Empty<BootstrapTradeRow>() : await history.GetLatestRawFuturesTradesAsync(contract, date).ConfigureAwait(false);
        if (actual is not null && (prior.Count == 0 || actual.Row.Trade!.EventNanoseconds >= prior[0].EventNanoseconds))
            return ObservedRawArchiveCache.Tick(contract, date, actual);
        if (history is null) return null; // No actual current observation yet; this never claims complete historical coverage.
        return await history.GetLastFuturesTickDataAsync(contract, date).ConfigureAwait(false);
    }
    internal async Task<FuturesTickDataId?> LatestTickIdAsync(string contract, DateOnly date, long cutoff)
    {
        var tick = await LatestTickAsync(contract, date, cutoff).ConfigureAwait(false);
        return tick is null ? null : new(contract, date, tick.TickId);
    }
    internal async Task<global::TomasAI.IFM.Domain.MarketData.Feed.Shared.ViewModels.FuturesTickDataV2ReadModel?> TickAsync(FuturesTickDataId id, long cutoff)
    {
        var history = TryHistorical(id.ContractId, id.ValueDate, cutoff);
        var actual = observed.Trades(id.ContractId, id.ValueDate, cutoff).FirstOrDefault(e => e.ObservationId == id.TickId);
        if (actual is not null) return ObservedRawArchiveCache.Tick(id.ContractId, id.ValueDate, actual);
        if (history is null) throw new RawArchiveCoverageException("Requested original tick is not in prepared history or the bounded observed cache.");
        return await history.GetFuturesTickDataAsync(id).ConfigureAwait(false);
    }
    /// <summary>Latest observed book state only; this does not assert complete quote coverage or replace historical as-of reads.</summary>
    public RawArchiveQuoteResult GetLatestObservedQuote(string contract, DateOnly date, long cutoff, long maximumAgeNs)
    {
        RequirePrepared();
        return observed.Quote(contract, date, cutoff, maximumAgeNs);
    }

    static long UtcNowNs() => checked((DateTimeOffset.UtcNow.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100);
    static void ValidateScopes(FileArchiveRawStoreOptions options)
    {
        if (!Path.IsPathFullyQualified(options.RootDirectory) || options.PreparationBudgetSeconds is <= 0 or > 1800
            || options.MaximumPreparedRecords <= 0 || options.Scopes.Count == 0)
            throw new ArgumentException("Explicit file root, bounded preparation and at least one qualified scope are required.");
        var identities = new HashSet<(string, DateOnly)>();
        foreach (var scope in options.Scopes)
            if (!IsContract(scope.ContractId) || scope.ValueDate == default || scope.SessionStartNs <= 0
                || scope.SessionStartNs >= scope.SessionEndNs || !identities.Add((scope.ContractId, scope.ValueDate)))
                throw new ArgumentException("ES file scopes require exact contracts and unique ordered value-date windows.");
            else if (scope.InitialCoverageEndNs is { } initial && (initial <= scope.SessionStartNs || initial > scope.SessionEndNs)
                )
                throw new ArgumentException("Live continuation requires an explicit qualified archive-prefix endpoint within the scope.");
    }

    static bool IsContract(string id) => id.Length == 10 && id.StartsWith("ES", StringComparison.Ordinal)
        && DateOnly.TryParseExact(id.AsSpan(2), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    public static string ResolveRelativePath(string root, string relative)
    {
        if (!Path.IsPathFullyQualified(root) || string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative))
            throw new ArgumentException("Archive paths must be explicit relative paths under an absolute configured root.");
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var path = Path.GetFullPath(Path.Combine(fullRoot, relative));
        if (!path.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Archive path escapes its configured root.");
        for (var check = new FileInfo(path) as FileSystemInfo; check is not null; check = check switch { FileInfo f => f.Directory, DirectoryInfo d => d.Parent, _ => null })
            if ((check.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Archive root/path cannot traverse a symbolic link or junction.");
        return path;
    }

    static IEnumerable<RawDbnArchiveFile> ResolveFiles(FileArchiveRawStoreOptions options)
    {
        ValidateScopes(options);
        return options.Sources.Select(source => new RawDbnArchiveFile(source.SourceId,
            ResolveRelativePath(options.RootDirectory, source.RelativePath), source.Bytes, "GLBX.MDP3", source.Schema,
            source.InstrumentId, source.PublisherId, source.CoverageStartNs, source.CoverageEndNs, source.ContractId,
            source.IncludeTrades, source.IncludeQuotes, source.ContainsOtherInstruments, source.TickIdBase)).ToArray();
    }

    static async Task ValidateDefinitionAsync(string root, FileArchiveSourceOptions source, CancellationToken token)
    {
        var proof = source.Definition;
        if (!IsContract(source.ContractId) || proof.InstrumentId != source.InstrumentId || proof.PublisherId != source.PublisherId
            || proof.InstrumentId == 0 || proof.PublisherId == 0 || proof.ExpirationNs <= 0 || proof.Bytes <= 0
            || proof.Sha256.Length != 64 || string.IsNullOrWhiteSpace(proof.RawSymbol) || !proof.RawSymbol.StartsWith("ES", StringComparison.Ordinal))
            throw new InvalidDataException("Actual ES definition instrument, publisher and expiry proof are required for each file source.");
        var expiry = DateOnly.FromDateTime(DateTimeOffset.UnixEpoch.AddTicks(proof.ExpirationNs / 100).UtcDateTime);
        if (source.ContractId != "ES" + expiry.ToString("yyyyMMdd", CultureInfo.InvariantCulture))
            throw new InvalidDataException("Actual definition expiry does not match the application contract.");
        await using var file = new FileStream(ResolveRelativePath(root, proof.RelativePath), FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length != proof.Bytes || !string.Equals(Convert.ToHexString(await SHA256.HashDataAsync(file, token).ConfigureAwait(false)), proof.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Qualified instrument-definition file differs from its retained proof.");
    }

    sealed class Loaded(RawArchivePreparedData data) : IRawArchiveLoader
    { public Task<RawArchivePreparedData> LoadAsync(RawArchiveScope scope, CancellationToken token = default) => Task.FromResult(data); }
}

/// <summary>Adapts the legacy combined repository interface; only its typed read surface is supported.</summary>
public class FileArchiveTradeContext : DispatchProxy
{
    FileArchiveRawStore store = null!;
    Func<long> cutoff = null!;
    Func<Func<string, ulong, long, bool>>? captureRecordAdmission;
    ITradeTickQuoteDbContext self = null!;
    internal static ITradeTickQuoteDbContext Create(FileArchiveRawStore store, Func<long> cutoff,
        Func<Func<string, ulong, long, bool>>? captureRecordAdmission)
    {
        var result = Create<ITradeTickQuoteDbContext, FileArchiveTradeContext>();
        var proxy = (FileArchiveTradeContext)(object)result;
        proxy.store = store; proxy.cutoff = cutoff; proxy.captureRecordAdmission = captureRecordAdmission; proxy.self = result; return result;
    }
    protected override object? Invoke(MethodInfo? method, object?[]? arguments)
    {
        ArgumentNullException.ThrowIfNull(method); arguments ??= [];
        if (method.Name is "get_DbReader" or "get_DbWriter") return self;
        if (method.Name == "get_SupportsRawFuturesTradeStreaming") return true;
        if (method.Name.Contains("Option", StringComparison.Ordinal)) throw new NotSupportedException("The selected ES file workload does not provide options.");
        if (method.DeclaringType != typeof(ITradeTickQuoteDbReadContext) && method.DeclaringType != typeof(IStreamingRawFuturesTradeReader))
            throw new NotSupportedException($"{method.Name} is unavailable on the immutable ES file raw store; ingestion uses the binary raw batch owner.");
        var (contract, date) = arguments[0] switch
        {
            string id => (id, (DateOnly)arguments[1]!),
            global::TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesTickDataId id => (id.ContractId, id.ValueDate),
            global::TomasAI.IFM.Domain.MarketData.Shared.FuturesDataId id => (id.ContractId, id.ValueDate),
            _ => throw new NotSupportedException("Unknown raw read identity.")
        };
        var cut = cutoff();
        store.RequirePrepared();
        if (captureRecordAdmission is null)
        {
            if (method.Name == "GetLatestRawFuturesTradesAsync") return store.LatestTradesAsync(contract, date, cut, (CancellationToken)arguments[2]!);
            if (method.Name == "GetLastFuturesTickDataAsync") return store.LatestTickAsync(contract, date, cut);
            if (method.Name == "GetLastFuturesTickDataIdAsync") return store.LatestTickIdAsync(contract, date, cut);
            if (method.Name == "GetFuturesTickDataAsync") return store.TickAsync((FuturesTickDataId)arguments[0]!, cut);
        }
        var reader = store.ReadScope(contract, date, cut);
        if (captureRecordAdmission is not null) reader = reader.WithRecordAdmission(captureRecordAdmission());
        try { return method.Invoke(reader, arguments); }
        catch (TargetInvocationException error) when (error.InnerException is not null)
        { ExceptionDispatchInfo.Capture(error.InnerException).Throw(); throw; }
    }
}
