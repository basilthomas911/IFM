using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Research;
using TomasAI.IFM.Application.Backtesting.Research.Runner;

if(args.Contains(HistoricalSnapshotComparisonRoute.InputOption,StringComparer.Ordinal))return await HistoricalSnapshotComparisonRoute.RunAsync(args);
var arguments = ResearchArguments.Parse(args);
var configurationPath = arguments.ConfigurationPath;
var output = arguments.OutputDirectory;
var noCharts = arguments.NoCharts;
var configuredBytes = File.ReadAllBytes(configurationPath);
var options = new JsonSerializerOptions(ResearchConfiguration.Json) { UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow };
var configuration = JsonSerializer.Deserialize<ResearchConfiguration>(configuredBytes, options) ?? throw new InvalidDataException("Empty Research configuration.");
configuration.Validate();
// A directory may already hold the immutable configuration prepared by the UI, but never another run's evidence.
Directory.CreateDirectory(output);
if (Directory.EnumerateFileSystemEntries(output).Any(x => Path.GetFullPath(x) != configurationPath))
    throw new InvalidOperationException("RESEARCH.OUTPUT_NOT_FRESH");
using var lease = new FileStream(Path.Combine(output, "run.lock"), FileMode.CreateNew, FileAccess.Write, FileShare.None);
var configHash = Convert.ToHexStringLower(SHA256.HashData(configuredBytes));
var sourceHash = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(configuration.Files, ResearchConfiguration.Json)));
var engineReferences = new[]
{
    typeof(ResearchReplay).Assembly, typeof(ResearchMetricsAccumulator).Assembly,
    typeof(TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session.EsDailySessionCalculation).Assembly,
    typeof(TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model.EsDailyOriginalAsymmetricDetector).Assembly,
    typeof(TomasAI.IFM.Application.MarketData.Databento.Historical.CmeFuturesMarketSessionCalendar).Assembly
}.Distinct().OrderBy(a => a.GetName().Name, StringComparer.Ordinal).Select(a => new
{ name = a.GetName().Name, sha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(a.Location))) }).ToArray();
var engineHash = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(engineReferences, ResearchConfiguration.Json)));
var identity = new ResearchRunIdentity(Guid.NewGuid(), 1, sourceHash, configHash, engineHash);
File.WriteAllBytes(Path.Combine(output, "identity.json"), JsonSerializer.SerializeToUtf8Bytes(identity, ResearchConfiguration.Json));
File.WriteAllBytes(Path.Combine(output, "engine-references.json"), JsonSerializer.SerializeToUtf8Bytes(engineReferences, ResearchConfiguration.Json));
if (configurationPath != Path.Combine(output, "configuration.json"))
    File.WriteAllBytes(Path.Combine(output, "configuration.json"), configuredBytes);
var requestedStop = false;
Console.CancelKeyPress += (_, e) => { e.Cancel = true; Volatile.Write(ref requestedStop, true); };
using var fills = new StreamWriter(new FileStream(Path.Combine(output, "simulated-fills.jsonl"), FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536));
using var markers = new StreamWriter(new FileStream(Path.Combine(output, "iti-and-position-markers.jsonl"), FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536));
using var snapshots = new SnapshotPublisher(Path.Combine(output, "snapshot.json"));
var process = Process.GetCurrentProcess(); var cpu = process.TotalProcessorTime; var allocated = GC.GetTotalAllocatedBytes();
var timer = Stopwatch.StartNew();
var replay = new ResearchReplay(configuration, identity, snapshot =>
{
    // A calculation ending is not yet a successfully finalized run. Publish terminal state only after its exports commit.
    if (snapshot.Status is "Completed" or "Stopped") return;
    snapshots.Publish(noCharts ? snapshot with { PricePoints = [], EquityPoints = [] } : snapshot);
}, fill => fills.WriteLine(JsonSerializer.Serialize(fill, ResearchConfiguration.Json)),
    () => Volatile.Read(ref requestedStop) || File.Exists(Path.Combine(output, "stop.request")),
    marker => markers.WriteLine(JsonSerializer.Serialize(marker, ResearchConfiguration.Json)),
    day =>
    {
        var path = Path.Combine(output, $"chart-{day.ValueDate:yyyy-MM-dd}.json");
        var temporary = path + ".writing";
        File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(day, ResearchConfiguration.Json));
        File.Move(temporary, path, overwrite: false);
    });
try
{
    var final = replay.Run(); fills.Flush(); markers.Flush();
    File.WriteAllBytes(Path.Combine(output, "generated-context.json"), JsonSerializer.SerializeToUtf8Bytes(new
    { identity, sessions = replay.GeneratedHistory, guards = replay.GeneratedGuards }, ResearchConfiguration.Json));
    var allPeriodMetrics = replay.CaptureAllPeriodMetrics();
    ResearchExports.Write(output, replay.Metrics.CaptureTrades(), final with { PeriodMetrics = allPeriodMetrics });
    var report = new
    {
        version = 1, mode = "Research", identity, status = final.Status, configuration.StartDate, configuration.EndDateInclusive,
        replay.Rows, replay.CompletedDays, replay.CandidateCount,
        wallMilliseconds = timer.Elapsed.TotalMilliseconds, cpuMilliseconds = (process.TotalProcessorTime - cpu).TotalMilliseconds,
        managedAllocatedBytes = GC.GetTotalAllocatedBytes() - allocated, peakWorkingSetBytes = process.PeakWorkingSet64,
        observationsPerSecond = replay.Rows / Math.Max(.000001, timer.Elapsed.TotalSeconds),
        final.Metrics, periodMetrics = allPeriodMetrics, final.StrategyMetrics, trades = replay.Metrics.CaptureTrades(), dailyEquity = replay.Metrics.CaptureDailyEquity(),
        final.Coverage, paidData = false, liveOrders = false, applicationAcceptance = false,
        chartSnapshotReplacements = snapshots.Replacements, noCharts,
        timingBasis = "ValidatedInputThroughCalculationsContextAndCsvExports;FinalJsonSnapshotAndConsoleExcluded"
    };
    var resultPath = Path.Combine(output, "result.json");
    File.WriteAllBytes(resultPath + ".writing", JsonSerializer.SerializeToUtf8Bytes(report, ResearchConfiguration.Json));
    File.Move(resultPath + ".writing", resultPath, overwrite: false);
    snapshots.Publish(noCharts ? final with { PricePoints = [], EquityPoints = [] } : final);
    snapshots.Finish();
    Console.WriteLine(JsonSerializer.Serialize(new { status = final.Status, replay.Rows, replay.CompletedDays, output }, ResearchConfiguration.Json));
    return final.Status == "Completed" ? 0 : 2;
}
catch (Exception error)
{
    ResearchFailureEvidence.Write(output, identity, error, replay.Rows, fills.Flush, markers.Flush, snapshots.Finish);
    Console.Error.WriteLine("Research failed: " + error.Message);
    return 1;
}

internal static class ResearchExports
{
    static string Cell(object? value)
    {
        var text = value is IFormattable formatted ? formatted.ToString(null, System.Globalization.CultureInfo.InvariantCulture) : value?.ToString() ?? "";
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }
    public static void Write(string output, IReadOnlyList<ResearchTrade> trades, ResearchSnapshot snapshot)
    {
        using (var csv = new StreamWriter(new FileStream(Path.Combine(output, "trades.csv"), FileMode.CreateNew, FileAccess.Write, FileShare.Read)))
        {
            csv.WriteLine("positionId,policy,contract,direction,quantity,openQuantity,entryNs,exitNs,entryPrice,exitPrice,grossUsd,feesUsd,modeledSlippageUsd,netUsd,status,outcome,dcNs,signalNs,lockedThreshold,atrAtDc,atrAtEntry,exitReason");
            foreach (var t in trades)
                csv.WriteLine(string.Join(',', new object?[] { t.PositionId, t.Policy, t.Contract, t.Direction, t.Quantity, t.OpenQuantity,
                    t.EntryNs, t.ExitNs, t.EntryPrice, t.ExitPrice, t.GrossUsd, t.FeesUsd, t.ModeledSlippageUsd, t.NetUsd,
                    t.Status, t.Outcome, t.Context?.DcNs, t.Context?.SignalNs, t.Context?.LockedThreshold, t.Context?.AtDc?.Atr,
                    t.Context?.AtEntry?.Atr, t.Context?.ExitReason }.Select(Cell)));
        }
        using var metrics = new StreamWriter(new FileStream(Path.Combine(output, "metrics.csv"), FileMode.CreateNew, FileAccess.Write, FileShare.Read));
        metrics.WriteLine("scope,metric,value,unit,basis,unavailableReason");
        void Scope(string scope, IReadOnlyDictionary<string, ResearchMetric> values)
        {
            foreach (var (key, value) in values.OrderBy(x => x.Key, StringComparer.Ordinal))
                metrics.WriteLine(string.Join(',', new object?[] { scope, key, value.Value, value.Unit, value.Basis, value.UnavailableReason }.Select(Cell)));
        }
        Scope("Combined", snapshot.Metrics);
        foreach (var (key, value) in snapshot.PeriodMetrics) Scope("Period:" + key, value);
        foreach (var (key, value) in snapshot.StrategyMetrics) Scope("AttributedPolicy:" + key, value);
    }
}

/// <summary>Bounded latest-value observer: replay never waits on disk, JSON or a viewer.</summary>
sealed class SnapshotPublisher : IDisposable
{
    readonly string path;
    readonly AutoResetEvent changed = new(false);
    readonly Task worker;
    ResearchSnapshot? pending;
    bool complete;
    Exception? failure;
    long replacements;
    int disposed;
    public long Replacements => Interlocked.Read(ref replacements);
    public SnapshotPublisher(string path) { this.path = path; worker = Task.Run(WriteLoop); }
    public void Publish(ResearchSnapshot value)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        if (Volatile.Read(ref failure) is { } error) throw new IOException("RESEARCH.SNAPSHOT_WRITE_FAILED", error);
        if (Interlocked.Exchange(ref pending, value) is not null) Interlocked.Increment(ref replacements);
        changed.Set();
    }
    void WriteLoop()
    {
        try
        {
            while (true)
            {
                changed.WaitOne();
                while (Interlocked.Exchange(ref pending, null) is { } snapshot)
                {
                    var temporary = path + ".writing";
                    File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(snapshot, ResearchConfiguration.Json));
                    File.Move(temporary, path, overwrite: true);
                }
                if (Volatile.Read(ref complete)) return;
            }
        }
        catch (Exception error) { Volatile.Write(ref failure, error); }
    }
    public void Finish()
    {
        if (Volatile.Read(ref disposed) == 0) Join();
        if (Volatile.Read(ref failure) is { } error) throw new IOException("RESEARCH.SNAPSHOT_WRITE_FAILED", error);
    }
    void Join()
    {
        Volatile.Write(ref complete, true); changed.Set(); worker.GetAwaiter().GetResult();
    }
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        try { Join(); }
        catch { /* A prior observer error must not replace the original run failure during disposal. */ }
        finally { changed.Dispose(); }
    }
}

internal sealed record ResearchArguments(string ConfigurationPath, string OutputDirectory, bool NoCharts)
{
    internal static ResearchArguments Parse(string[] args)
    {
        string? configuration = null, output = null;
        var noCharts = false;
        for (var i = 0; i < args.Length; i++)
        {
            var option = args[i];
            if (option == "--no-charts" && !noCharts) { noCharts = true; continue; }
            if (option is not ("--configuration" or "--output") || ++i >= args.Length)
                throw new ArgumentException("RESEARCH.ARGUMENTS_INVALID");
            var path = args[i];
            if (!Path.IsPathFullyQualified(path) || path.Any(char.IsControl))
                throw new ArgumentException("RESEARCH.ABSOLUTE_PATH_REQUIRED");
            if (option == "--configuration" && configuration is null) configuration = Path.GetFullPath(path);
            else if (option == "--output" && output is null) output = Path.GetFullPath(path);
            else throw new ArgumentException("RESEARCH.DUPLICATE_ARGUMENT");
        }
        if (configuration is null || output is null) throw new ArgumentException("RESEARCH.ARGUMENTS_INVALID");
        return new(configuration, output, noCharts);
    }
}

internal static class ResearchFailureEvidence
{
    internal static void Write(string output, ResearchRunIdentity identity, Exception original, long rows, params Action[] cleanup)
    {
        foreach (var action in cleanup)
            try { action(); }
            catch { /* Preserve the original exception, not a secondary flush/observer error. */ }
        try
        {
            var path = Path.Combine(output, "failure.json");
            var temporary = path + ".writing";
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(new
            { identity, status = "Failed", error = original.Message, errorType = original.GetType().FullName, rows }, ResearchConfiguration.Json));
            File.Move(temporary, path, overwrite: false);
        }
        catch { /* Best effort when output itself is unwritable; the original failure remains the process result. */ }
    }
}
