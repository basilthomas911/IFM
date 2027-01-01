using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.Composition;
using TomasAI.IFM.Application.Storage.TradeTickQuoteDb.FileArchive;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Shared.Workloads;

// Isolated normal storage startup. No API server, provider, database or financial owner is registered.
if (args.Length == 4 && args[1] == "--configuration")
{
    await ConfiguredFileStoreQualification.RunAsync(args[0], args[2], args[3]);
    return;
}
if (args.Length != 3) throw new ArgumentException("Usage: FileStoreStartupQualification <candidate-native-dll> <existing-December23-archive-directory> <new-result-path>; or <candidate-native-dll> --configuration <absolute-configuration-path> <new-result-path>");
var library = Path.GetFullPath(args[0]); var root = Path.GetFullPath(args[1]); var output = Path.GetFullPath(args[2]);
if (File.Exists(output)) throw new IOException("Qualification result must be a new file.");
const string dataName = "2025-12-23T1425-2105.mbp-1.dbn.zst";
const string definitionName = "2025-12-22T0000-2025-12-23T1430.definition.dbn.zst";
var definition = Path.Combine(root, definitionName);
using (var file = File.OpenRead(Path.Combine(root, dataName)))
    if (Convert.ToHexString(SHA256.HashData(file)) != "8E58514B6E76988CB50B64EA9956CC1ABA4E5F7C8E11C0E429A084CF92250381")
        throw new InvalidDataException("Original MBP-1 archive differs from its preserved receipt.");
var definitionDigest = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(definition)));
const long start = 1766499900000000000, end = 1766523900000000000;
const string contract = "ES20260320";
var valueDate = new DateOnly(2025, 12, 23);
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = [], DisableDefaults = true });
builder.Logging.ClearProviders();
builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
{
    ["Storage:RawStore"] = "FileArchive", [TradingWorkloadPolicy.ConfigurationKey] = TradingWorkloadPolicy.EsOnlyProfile,
    ["Storage:FileArchive:RootDirectory"] = root, ["Storage:FileArchive:NativeLibraryPath"] = library,
    ["Storage:FileArchive:PreparationBudgetSeconds"] = "120", ["Storage:FileArchive:MaximumPreparedRecords"] = "3200000",
    ["Storage:FileArchive:Scopes:0:ContractId"] = contract, ["Storage:FileArchive:Scopes:0:ValueDate"] = "2025-12-23",
    ["Storage:FileArchive:Scopes:0:SessionStartNs"] = start.ToString(), ["Storage:FileArchive:Scopes:0:SessionEndNs"] = end.ToString(),
    ["Storage:FileArchive:Sources:0:SourceId"] = "original-ESH6-20251223", ["Storage:FileArchive:Sources:0:RelativePath"] = dataName,
    ["Storage:FileArchive:Sources:0:Bytes"] = "54729358", ["Storage:FileArchive:Sources:0:Schema"] = "1",
    ["Storage:FileArchive:Sources:0:InstrumentId"] = "42140878", ["Storage:FileArchive:Sources:0:PublisherId"] = "1",
    ["Storage:FileArchive:Sources:0:CoverageStartNs"] = start.ToString(), ["Storage:FileArchive:Sources:0:CoverageEndNs"] = end.ToString(),
    ["Storage:FileArchive:Sources:0:ContractId"] = contract,
    // Explicit qualification-only archive identity range; DBN does not contain legacy Scylla row IDs.
    ["Storage:FileArchive:Sources:0:TickIdBase"] = "1000000",
    ["Storage:FileArchive:Sources:0:Definition:RelativePath"] = definitionName,
    ["Storage:FileArchive:Sources:0:Definition:Bytes"] = new FileInfo(definition).Length.ToString(),
    ["Storage:FileArchive:Sources:0:Definition:Sha256"] = definitionDigest,
    ["Storage:FileArchive:Sources:0:Definition:RawSymbol"] = "ESH6",
    ["Storage:FileArchive:Sources:0:Definition:InstrumentId"] = "42140878",
    ["Storage:FileArchive:Sources:0:Definition:PublisherId"] = "1",
    // Actual definition record decoded by inspect_es_archive, not inferred from ESH6.
    ["Storage:FileArchive:Sources:0:Definition:ExpirationNs"] = "1774013400000000000"
});
var selection = FileArchiveStorageComposition.Configure(builder.Services, builder.Configuration);
if (selection.RequiresScylla || !selection.UsesNormalFileArchive) throw new InvalidOperationException("Normal file selection was not applied.");
var trap = new NoDatabaseResolver();
builder.Services.AddSingleton<IDbContextResolver>(trap);
builder.Services.AddSingleton<IDbContextFactory, DbContextFactory>();
var watch = Stopwatch.StartNew();
using var host = builder.Build();
using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(120));
await host.StartAsync(deadline.Token);
var startupSeconds = watch.Elapsed.TotalSeconds;
var store = host.Services.GetRequiredService<FileArchiveRawStore>();
var factory = host.Services.GetRequiredService<IDbContextFactory>();
if (!store.IsPrepared) throw new InvalidOperationException("Shared normal startup did not prepare the store.");
watch.Restart();
var cutoff = start + 300_000_000_000;
var raw = store.CreateContext(() => cutoff).DbReader;
var first = await raw.GetRawFuturesTradeWindowAsync(contract, valueDate, new(14,25), new TimeOnly(14,30).Add(TimeSpan.FromTicks(-1)), deadline.Token);
var streamed = 0;
await foreach (var trade in raw.StreamRawFuturesTradeWindowAsync(contract, valueDate, new(14,25), new TimeOnly(14,30).Add(TimeSpan.FromTicks(-1)), deadline.Token)) streamed++;
if (first.Count == 0 || first.Count != streamed) throw new InvalidDataException("Historical startup reads disagree.");
var repeated = await raw.GetRawFuturesTradeWindowAsync(contract, valueDate, new(14,25), new TimeOnly(14,30).Add(TimeSpan.FromTicks(-1)), deadline.Token);
if (!first.SequenceEqual(repeated)) throw new InvalidDataException("Resident reuse changed original trades.");
await store.PrepareAsync(deadline.Token); // Resident no-op; same host and source.
var last = await factory.TradeTickQuoteDb.DbReader.GetLastFuturesTickDataAsync(contract, valueDate);
if (last?.IsValid != true) throw new InvalidDataException("Normal factory did not supply latest mapped tick.");
var quotes = store.ReadScope(contract, valueDate, cutoff).GetQuoteAtOrBefore(cutoff - 100, 60_000_000_000);
if (quotes.Status != RawArchiveQuoteStatus.Usable) throw new InvalidDataException($"Expected genuine usable quote; observed {quotes.Status}.");
try { _ = factory.TradeTickQuoteSchema; throw new InvalidOperationException("Raw SQL schema must be unavailable."); }
catch (NotSupportedException) { }
if (trap.Calls != 0) throw new InvalidOperationException("A database resolver was called.");
var querySeconds = watch.Elapsed.TotalSeconds;
await host.StopAsync(deadline.Token);
var result = new { Status = "Passed", Scope = "Isolated normal storage startup and genuine historical ES reads", Contract = contract,
    ValueDate = valueDate, CoverageStartNs = start, CoverageEndNs = end, OriginalArchiveBytes = 54_729_358,
    OriginalInstrumentId = 42_140_878, OriginalPublisherId = 1, HistoricalFiveMinuteTrades = first.Count,
    StreamedFiveMinuteTrades = streamed, SameResidentRepeat = true, QuoteStatus = quotes.Status.ToString(),
    StartupSeconds = startupSeconds, QueriesSeconds = querySeconds, DatabaseResolutions = trap.Calls,
    ProviderRequests = 0, FinancialExecution = false, DevelopmentStarted = false, TickIdentity = "Explicit qualification archive range, not original Scylla IDs" };
Directory.CreateDirectory(Path.GetDirectoryName(output)!);
await File.WriteAllTextAsync(output, JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine(JsonSerializer.Serialize(result));

sealed class NoDatabaseResolver : IDbContextResolver
{
    public int Calls { get; private set; }
    public IObjectRepository<TRepo> Resolve<TRepo>() where TRepo : IObjectRepository
    { Calls++; throw new InvalidOperationException("No database is available to this isolated file-store qualification host."); }
}

static class ConfiguredFileStoreQualification
{
    public static async Task RunAsync(string nativeLibrary, string configurationPath, string resultPath)
    {
        if (!Path.IsPathFullyQualified(nativeLibrary) || !Path.IsPathFullyQualified(configurationPath)
            || !Path.IsPathFullyQualified(resultPath))
            throw new ArgumentException("Explicit absolute library, configuration and new result paths are required.");
        if (File.Exists(resultPath)) throw new IOException("Qualification result must be a new file.");
        var configBytes = await File.ReadAllBytesAsync(configurationPath);
        var configHash = Convert.ToHexString(SHA256.HashData(configBytes));
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = [], DisableDefaults = true });
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Storage:RawStore"] = "FileArchive",
            [TradingWorkloadPolicy.ConfigurationKey] = TradingWorkloadPolicy.EsOnlyProfile,
            ["Storage:FileArchive:ConfigurationPath"] = configurationPath,
            ["Storage:FileArchive:NativeLibraryPath"] = nativeLibrary
        });
        var selection = FileArchiveStorageComposition.Configure(builder.Services, builder.Configuration);
        if (selection.RequiresScylla || !selection.UsesNormalFileArchive)
            throw new InvalidOperationException("The external configuration did not select the normal file owner.");
        var trap = new NoDatabaseResolver();
        builder.Services.AddSingleton<IDbContextResolver>(trap);
        builder.Services.AddSingleton<IDbContextFactory, DbContextFactory>();
        var watch = Stopwatch.StartNew();
        using var host = builder.Build();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        await host.StartAsync(deadline.Token);
        var startupSeconds = watch.Elapsed.TotalSeconds;
        var store = host.Services.GetRequiredService<FileArchiveRawStore>();
        var options = host.Services.GetRequiredService<FileArchiveRawStoreOptions>();
        var factory = host.Services.GetRequiredService<IDbContextFactory>();
        if (!store.IsPrepared) throw new InvalidOperationException("Shared normal startup did not prepare the external configuration.");
        watch.Restart();
        List<object> scopes = [];
        foreach (var scope in options.Scopes)
        {
            var start = At(scope.SessionStartNs); var end = At(scope.SessionEndNs);
            if (end - start > TimeSpan.FromDays(1))
                throw new InvalidDataException("UTC time-only legacy windows require a single futures session of at most one day.");
            var raw = store.CreateContext(() => scope.SessionEndNs).DbReader;
            var tradeCount = 0; var streamCount = 0; var utcDates = new HashSet<DateOnly>();
            List<object> windows = [];
            // The legacy raw port takes UTC times within a value-date partition. Split at UTC midnight,
            // retaining the exchange value date and avoiding an invalid 23:00-to-22:00 time-only range.
            for (var cursor = start; cursor < end;)
            {
                var midnight = new DateTimeOffset(cursor.UtcDateTime.Date.AddDays(1), TimeSpan.Zero);
                var until = midnight < end ? midnight : end;
                var fromTime = TimeOnly.FromDateTime(cursor.UtcDateTime);
                var throughTime = TimeOnly.FromDateTime(until.AddTicks(-1).UtcDateTime);
                var first = await raw.GetRawFuturesTradeWindowAsync(scope.ContractId, scope.ValueDate, fromTime, throughTime, deadline.Token);
                var repeated = await raw.GetRawFuturesTradeWindowAsync(scope.ContractId, scope.ValueDate, fromTime, throughTime, deadline.Token);
                if (!first.SequenceEqual(repeated)) throw new InvalidDataException("Resident repeat changed the original source rows.");
                var index = 0;
                await foreach (var row in raw.StreamRawFuturesTradeWindowAsync(scope.ContractId, scope.ValueDate, fromTime, throughTime, deadline.Token))
                {
                    if (index >= first.Count || row != first[index]) throw new InvalidDataException("Streamed original rows differ from the materialized window.");
                    utcDates.Add(DateOnly.FromDateTime(At(row.EventNanoseconds).UtcDateTime));
                    index++;
                }
                if (index != first.Count) throw new InvalidDataException("Streamed original rows ended early.");
                tradeCount += first.Count; streamCount += index;
                windows.Add(new { StartUtc = cursor, ExclusiveEndUtc = until, OriginalTrades = first.Count, SameResidentRepeat = true });
                cursor = until;
            }
            if (tradeCount == 0) throw new InvalidDataException("The selected historical qualification scope contains no original trades.");
            await store.PrepareAsync(deadline.Token); // Same resident owner; no preparation or actor reset.
            var latest = await factory.TradeTickQuoteDb.DbReader.GetLastFuturesTickDataAsync(scope.ContractId, scope.ValueDate);
            if (latest?.IsValid != true || !options.Sources.Any(source => source.ContractId == scope.ContractId
                && source.TickIdBase is { } tickBase && latest.TickId > tickBase && latest.TickId - tickBase < (1L << 32)))
                throw new InvalidDataException("Latest tick did not retain an explicitly allocated archive import identity.");
            var hasQuoteSource = options.Sources.Any(source => source.ContractId == scope.ContractId && source.IncludeQuotes
                && source.CoverageStartNs < scope.SessionEndNs && source.CoverageEndNs > scope.SessionStartNs);
            string quoteStatus; string quoteEvidence;
            try
            {
                var quote = store.ReadScope(scope.ContractId, scope.ValueDate, scope.SessionEndNs)
                    .GetQuoteAtOrBefore(scope.SessionEndNs - 100, 60_000_000_000);
                if (!hasQuoteSource) throw new InvalidDataException("Trades-only sources unexpectedly supplied quote coverage.");
                quoteStatus = quote.Status.ToString(); quoteEvidence = "Selected original quote source";
            }
            catch (RawArchiveCoverageException) when (!hasQuoteSource)
            {
                quoteStatus = "Missing"; quoteEvidence = "Explicit uncovered-quote exception; trades-only data was not converted into quotes";
            }
            scopes.Add(new { scope.ContractId, scope.ValueDate, scope.SessionStartNs, scope.SessionEndNs,
                OriginalTrades = tradeCount, StreamedOriginalTrades = streamCount, SameResidentRepeat = true,
                CrossedUtcMidnight = utcDates.Count > 1, UtcTradeDates = utcDates.Order().ToArray(), Windows = windows,
                LatestTickId = latest.TickId, ArchiveImportIdentityValid = true, QuoteCoverage = hasQuoteSource,
                QuoteStatus = quoteStatus, QuoteEvidence = quoteEvidence });
        }
        try { _ = factory.TradeTickQuoteSchema; throw new InvalidOperationException("Raw SQL schema must be unavailable."); }
        catch (NotSupportedException) { }
        if (trap.Calls != 0) throw new InvalidOperationException("A database resolver was called.");
        var querySeconds = watch.Elapsed.TotalSeconds;
        await host.StopAsync(deadline.Token);
        var result = new { Status = "Passed", Scope = "Isolated shared normal file startup from external configuration",
            ConfigurationPath = configurationPath, ConfigurationSha256 = configHash, options.RootDirectory,
            Scopes = scopes, StartupSeconds = startupSeconds, QueriesSeconds = querySeconds, DatabaseResolutions = trap.Calls,
            ProviderRequests = 0, FinancialExecution = false, DevelopmentStarted = false,
            TickIdentity = "Explicit archive import namespace; not provider sequence or original Scylla row identity" };
        Directory.CreateDirectory(Path.GetDirectoryName(resultPath)!);
        await using (var output = new FileStream(resultPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            await JsonSerializer.SerializeAsync(output, result, new JsonSerializerOptions { WriteIndented = true }, deadline.Token);
        Console.WriteLine(JsonSerializer.Serialize(result));
    }
    static DateTimeOffset At(long nanoseconds) => DateTimeOffset.UnixEpoch.AddTicks(nanoseconds / 100);
}
