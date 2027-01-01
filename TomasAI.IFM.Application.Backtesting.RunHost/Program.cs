using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseData;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.RunHost;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

// Explicit offline preparation is file-only; it never enters worker admission or opens infrastructure.
if(args.Length==5 && args[0]=="--prepare-history-fixture")
{
    var output=Path.GetFullPath(args[4]);var allowed=Path.GetFullPath("E:/IFM/Backtesting/prepared-history");
    if(output!=allowed && !output.StartsWith(allowed+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
        throw new ArgumentException("Prepared history output must be under E:/IFM/Backtesting/prepared-history.");
    using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(30));
    var result=await EsDailyPreparedHistoryFixture.PrepareAsync(args[1],args[2],
        DateOnly.ParseExact(args[3],"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture),output,
        (count,total)=> { if(count%20==0 || count==total)Console.WriteLine(JsonSerializer.Serialize(new {PreparedSessions=count,TotalSessions=total})); },deadline.Token);
    Console.WriteLine(JsonSerializer.Serialize(result));return 0;
}

var startupQualificationOnly=args.Length==3&&args[2]=="--qualify-startup-only";
if (args.Length != (startupQualificationOnly?3:2) || args[0] != "--backtesting-worker")
    throw new ArgumentException("Expected --backtesting-worker <owned invocation path>.");
var invocation = await ReplayWorkerInvocationGuard.ValidateAsync(args[1], CancellationToken.None);
try
{
var json = new JsonSerializerOptions { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    RespectRequiredConstructorParameters = true, Converters = { new HarnessCaseConverter() } };
var presetBytes = await File.ReadAllBytesAsync(invocation.StrategyPresetPath);
HarnessCaseReader.RejectDuplicateProperties(presetBytes);
var preset = JsonSerializer.Deserialize<ReplayApplicationPreset>(presetBytes, json)
    ?? throw new InvalidDataException("BACKTEST.WORKER.PRESET_MISSING");
var sources = await ReplayFrozenSessionSource.ReadAsync(invocation.SourceManifestPath,CancellationToken.None);
await using var history = await VerifiedReplayArchive.OpenAsync(preset.HistoricalManifest.Path,
    preset.HistoricalManifest.Bytes, preset.HistoricalManifest.Sha256, CancellationToken.None);
using var channel = new ReplayWorkerCommandChannel(invocation);
using var channelLifetime = new CancellationTokenSource();
var run = new ReplayWorkerRun(invocation, preset, sources, channel,startupQualificationOnly);
await using var controlInput = new ReplayWorkerStandardInput();
var channelTask = channel.RunAsync(controlInput, channelLifetime.Token);
var exitCode = 1;
try
{
exitCode = await ReplayApplicationHost.RunAsync(invocation.SourceManifestPath, invocation.TargetManifestPath,
    invocation.GenerationMetadataPath, Path.Combine(invocation.MutableDirectory, "worker-execution.json"),
    preset.HistoricalManifest.Path, run);
}
finally
{
await channelLifetime.CancelAsync();
await controlInput.DisposeAsync(); // Actual synchronous pipe read is cancelled and physically joined.
try { await channelTask.WaitAsync(TimeSpan.FromSeconds(5), TimeProvider.System); }
catch (OperationCanceledException) when (channelLifetime.IsCancellationRequested) { }
catch (TimeoutException) { exitCode = 1; }
}
if (exitCode != 0)
{
    var reportPath = Path.Combine(invocation.MutableDirectory, "worker-execution.json");
    var detail = "The run host failed; inspect its retained redacted execution report.";
    if (File.Exists(reportPath))
    {
        using var report = JsonDocument.Parse(await File.ReadAllBytesAsync(reportPath));
        if (report.RootElement.TryGetProperty("Error", out var error) && error.ValueKind == JsonValueKind.String)
            detail = error.GetString() ?? detail;
    }
    await RetainFailureAsync(invocation, detail);
}
return exitCode;
}
catch (Exception error)
{
    // The guard has already established the exact owned writable directory.
    // Preset/source parsing has no credentials; host diagnostics redact its
    // runtime keys before returning. Raw stderr is never a control response.
    await RetainFailureAsync(invocation, error.Message);
    return 1;
}

static async Task RetainFailureAsync(BacktestingWorkerInvocation invocation, string detail)
{
    var path = BacktestingOwnedWorkerProcess.FailurePath(invocation);
    if (File.Exists(path)) return;
    var match = System.Text.RegularExpressions.Regex.Match(detail, @"(?:BACKTEST|REPLAY)\.[A-Z0-9_.]+");
    var code = match.Success ? match.Value : "BACKTEST.WORKER.START_FAILED";
    var failure = new BacktestingWorkerFailure(1, invocation.Run.Id.Value, invocation.Run.Generation,
        invocation.Run.RequestSha256, invocation.Run.TargetRegistrySha256, code,
        detail.Length > 4096 ? detail[..4096] : detail);
    await ReplayWorkerRun.WriteAtomicAsync(path, JsonSerializer.SerializeToUtf8Bytes(failure), CancellationToken.None);
}
