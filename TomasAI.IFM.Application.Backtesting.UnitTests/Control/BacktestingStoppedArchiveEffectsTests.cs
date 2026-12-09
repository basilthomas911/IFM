using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Queries;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;

public sealed partial class BacktestingProcessRunEffectsTests
{
    sealed class PythonFactAttribute : FactAttribute
    { public PythonFactAttribute() { if (!File.Exists("C:/Python312/python.exe")) Skip = "Requires the explicitly synthetic local process fixture."; } }
    sealed class PythonTheoryAttribute : TheoryAttribute
    { public PythonTheoryAttribute() { if (!File.Exists("C:/Python312/python.exe")) Skip = "Requires the explicitly synthetic local process fixture."; } }

    static async Task<(BacktestingRun Stop, BacktestingWorkerInvocation Invocation, Task Replay)> StartArchiveWorker(Fixture f)
    {
        await f.InitializeAsync(); await f.Effects.PrepareAsync(f.Effect, default);
        var replay = f.Effect.Run with { Stage = BacktestingRunStage.Replaying, Revision = 4 };
        var invocation = await f.Effects.ReadInvocationAsync(replay, default);
        var task = f.Effects.ReplayAndDrainAsync(BacktestingRunEffect.Create(replay, "Replaying"), default);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!File.Exists(Path.Combine(invocation.MutableDirectory, "replay-seen.json"))) await Task.Delay(10, timeout.Token);
        return (replay with { Stage = BacktestingRunStage.Stopping, Revision = 5 }, invocation, task);
    }

    [PythonTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ActualQuiescedChildRetainsItsTerminalOutcomeAndHistoryThroughHttpAfterMutableReset(bool failed)
    {
        var script = failed ? FailedArchiveWorker : ArchiveWorker;
        using var f = new Fixture(script); var (stop, invocation, replay) = await StartArchiveWorker(f);
        await f.Effects.QuiesceAsync(BacktestingRunEffect.Create(stop, "Stopping"), default);
        var stoppedReplay = await Assert.ThrowsAsync<InvalidOperationException>(async () => await replay);
        Assert.Equal("BACKTEST.WORKER.REPLAY_NOT_COMPLETED", stoppedReplay.Message);
        var completion = await BacktestingControlEvidence.ReadAsync<BacktestingWorkerCompletion>(invocation.CompletionReceiptPath, default);
        Assert.Equal(failed ? "Failed" : "Stopped", completion.Outcome); // Never relabel it as Completed.
        Assert.Equal(!failed, completion.FinancialReconciled);
        var originalCompletion = File.ReadAllBytes(invocation.CompletionReceiptPath);
        var owner = await BacktestingControlEvidence.ReadAsync<BacktestingWorkerOwnership>(BacktestingOwnedWorkerProcess.OwnershipPath(invocation), default);
        Assert.Equal(ProcessIdentityStatus.Missing, new StackProcessInspector().Inspect(owner.Worker));
        Assert.StartsWith(Path.GetFullPath(f.Root) + Path.DirectorySeparatorChar, Path.GetFullPath(invocation.MutableDirectory));
        Directory.Delete(invocation.MutableDirectory, true); // Simulate retirement of this exact test-owned generation.
        var stopped = stop with { Stage = failed ? BacktestingRunStage.Failed : BacktestingRunStage.Stopped, Revision = 6 };
        // A reconstructed controller must be able to quiesce and retain the
        // already exited failed worker using only the original retained bytes.
        var reconstructed = new BacktestingProcessRunEffects(f.Inputs, new(f.Resources), f.Workers, f.Options, f.Lease);
        await reconstructed.QuiesceAsync(BacktestingRunEffect.Create(stopped, "Stopping"), default);
        Assert.Equal(originalCompletion, File.ReadAllBytes(invocation.CompletionReceiptPath));
        f.Actors.RequestAsync<BacktestingRun, GetSystemAdminBacktestingRunQuery>(Arg.Any<GetSystemAdminBacktestingRunQuery>(), Arg.Any<CancellationToken>())
            .Returns(_ => ValueTask.FromResult<ServiceResult<BacktestingRun>>(new ServiceOk<BacktestingRun>(stopped)));
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Backtesting", Args = [] });
        builder.Logging.ClearProviders(); builder.WebHost.UseKestrel(server => server.Listen(IPAddress.Loopback, 0));
        var ready = new Ready(); builder.Services.AddSingleton(f.Actors);
        builder.Services.AddSingleton<IBacktestingControlReadiness>(ready); builder.Services.AddSingleton<IBacktestingRunAdmissionReadiness>(ready);
        builder.Services.AddSingleton<BacktestingControlGateway>(); builder.Services.AddSingleton(f.Inputs);
        builder.Services.AddSingleton<IBacktestingControlInputPreparation>(f.Inputs); builder.Services.AddSingleton(f.Effects);
        builder.Services.AddSingleton(f.Options); builder.Services.AddSingleton<BacktestingControlOutput>();
        await using var app = builder.Build(); const string token = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        app.MapBacktestingControl(new(token)); await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new(app.Urls.Single()) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        client.DefaultRequestHeaders.Add("X-IFM-Backtesting-Run", stopped.Id.Value.ToString());
        client.DefaultRequestHeaders.Add("X-IFM-Backtesting-Generation", stopped.Generation.ToString());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/backtesting/status")).StatusCode);
        var response = await client.GetAsync($"/api/backtesting/runs/{stopped.Id.Value}/charts"); Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var page = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(stopped.Id.Value, page.RootElement.GetProperty("runId").GetGuid());
        Assert.True(page.RootElement.GetProperty("history").GetProperty("complete").GetBoolean());
        Assert.Single(page.RootElement.GetProperty("charts").GetProperty("cash").GetProperty("series")[0].GetProperty("points").EnumerateArray());
        client.DefaultRequestHeaders.Remove("X-IFM-Backtesting-Generation"); client.DefaultRequestHeaders.Add("X-IFM-Backtesting-Generation", "2");
        Assert.Equal(HttpStatusCode.Conflict, (await client.GetAsync($"/api/backtesting/runs/{stopped.Id.Value}/charts")).StatusCode);
        await app.StopAsync();
    }

    [PythonTheory]
    [InlineData("unknown-outcome")]
    [InlineData("admission-open")]
    [InlineData("work-undrained")]
    [InlineData("unreconciled-stopped")]
    [InlineData("unreconciled-completed")]
    public async Task FinancialFailureRetentionDoesNotWaiveOutcomeAdmissionOrDrainGuards(string defect)
    {
        var script = defect switch
        {
            "unknown-outcome" => FailedArchiveWorker.Replace("Outcome='Failed'", "Outcome='Unknown'", StringComparison.Ordinal),
            "admission-open" => FailedArchiveWorker.Replace("AdmissionStopped=True", "AdmissionStopped=False", StringComparison.Ordinal),
            "work-undrained" => FailedArchiveWorker.Replace("CausalWorkDrained=True", "CausalWorkDrained=False", StringComparison.Ordinal),
            "unreconciled-stopped" => FailedArchiveWorker.Replace("Outcome='Failed'", "Outcome='Stopped'", StringComparison.Ordinal),
            "unreconciled-completed" => FailedArchiveWorker.Replace("Outcome='Failed'", "Outcome='Completed'", StringComparison.Ordinal),
            _ => throw new InvalidOperationException("Unknown fixture defect.")
        };
        using var f = new Fixture(script);
        var (stop, invocation, replay) = await StartArchiveWorker(f);
        await Assert.ThrowsAnyAsync<Exception>(() => f.Effects.QuiesceAsync(BacktestingRunEffect.Create(stop, "Stopping"), default));
        await Assert.ThrowsAnyAsync<Exception>(async () => await replay);
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(invocation.CompletionReceiptPath)!, "charts.json")));
    }

    static string FailedArchiveWorker => ArchiveWorker
        .Replace("Outcome='Stopped'", "Outcome='Failed'", StringComparison.Ordinal)
        .Replace("FinancialReconciled=True", "FinancialReconciled=False", StringComparison.Ordinal);

    [PythonTheory]
    [InlineData("foreign-run")][InlineData("stale-generation")][InlineData("foreign-request")][InlineData("foreign-target")]
    [InlineData("foreign-operation")][InlineData("missing-archive")][InlineData("corrupt-sha")][InlineData("foreign-archive")][InlineData("stale-archive")]
    public async Task StopCannotRetainMissingCorruptForeignOrStaleCompletionArchives(string defect)
    {
        using var f = new Fixture(ArchiveWorker.Replace("fault='none'", "fault='" + defect + "'", StringComparison.Ordinal));
        var (stop, invocation, replay) = await StartArchiveWorker(f);
        var error = await Record.ExceptionAsync(() => f.Effects.QuiesceAsync(BacktestingRunEffect.Create(stop, "Stopping"), default));
        var rejected = Assert.IsType<BacktestingCompletionRejection>(error);
        rejected.Quiescence.Require(BacktestingRunEffect.Create(stop, "Stopping"));
        Assert.True(rejected.InnerException is InvalidDataException or FileNotFoundException, rejected.ToString());
        await Assert.ThrowsAnyAsync<Exception>(async () => await replay);
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(invocation.CompletionReceiptPath)!, "charts.json")));
    }

    [PythonFact]
    public async Task SuccessorQuiescenceBackfillsAValidPreviouslyStoppedArchiveBeforeResetAuthority()
    {
        using var f = new Fixture(ArchiveWorker); var (stop, invocation, replay) = await StartArchiveWorker(f);
        var owner = await BacktestingControlEvidence.ReadAsync<BacktestingWorkerOwnership>(BacktestingOwnedWorkerProcess.OwnershipPath(invocation), default);
        // Reproduce a predecessor stopped by the previous control version,
        // which joined its child but omitted archive retention.
        await f.Workers.QuiesceAsync([owner], Guid.NewGuid(), default);
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await replay);
        var directory = Path.GetDirectoryName(invocation.CompletionReceiptPath)!;
        Assert.False(File.Exists(Path.Combine(directory, "charts.json")));
        var previous = stop with { Stage = BacktestingRunStage.Stopped, Revision = 6 };
        f.Actors.RequestAsync<BacktestingControlStatus, GetSystemAdminBacktestingStatusQuery>(Arg.Any<GetSystemAdminBacktestingStatusQuery>(), Arg.Any<CancellationToken>())
            .Returns(_ => ValueTask.FromResult<ServiceResult<BacktestingControlStatus>>(new ServiceOk<BacktestingControlStatus>(new(null, previous))));
        var choice = Assert.Single(await f.Inputs.ListAsync(default));
        var prepared = await f.Inputs.PrepareAsync(new(Guid.NewGuid(), choice.FirstDate, choice.LastDate, 50_000,
            choice.SourceManifestSha256, choice.StrategyPresetSha256), default);
        var next = new BacktestingRun { Id = prepared.RunId, Generation = prepared.Generation, OperationId = prepared.OperationId,
            Revision = 1, Stage = BacktestingRunStage.Accepted, RequestSha256 = prepared.RequestSha256,
            TargetRegistrySha256 = prepared.TargetRegistrySha256, InfrastructureInstance = prepared.InfrastructureInstance,
            PredecessorFenceRequired = true, PreviousRunId = previous.Id.Value, PreviousTargetSha256 = previous.TargetRegistrySha256 };
        var effect = BacktestingRunEffect.Create(next, "Accepted");
        (await f.Effects.QuiesceAsync(effect, default)).Require(effect);
        Assert.True(File.Exists(Path.Combine(directory, "charts.json")));
        Assert.True(File.Exists(Path.ChangeExtension(f.Inputs.ManifestPath(next.Id.Value), ".quiescence.json")));
        Assert.Empty(f.Resources.ReceivedCalls()); // Reset cannot precede this retention step.
        var retained = File.ReadAllBytes(Path.Combine(directory, "charts.json"));
        var originalCompletion = File.ReadAllBytes(invocation.CompletionReceiptPath);
        Directory.Delete(invocation.MutableDirectory, true); // Only this GUID fixture's retired generation.
        for (var restart = 0; restart < 2; restart++)
        {
            // New concrete effects model successor-controller reconstruction;
            // no in-memory completion/archive cache may be required.
            var reconstructed = new BacktestingProcessRunEffects(f.Inputs, new(f.Resources), f.Workers, f.Options, f.Lease);
            (await reconstructed.QuiesceAsync(effect, default)).Require(effect);
            Assert.Equal(retained, File.ReadAllBytes(Path.Combine(directory, "charts.json")));
            Assert.Equal(originalCompletion, File.ReadAllBytes(invocation.CompletionReceiptPath));
            var page = await BacktestingRetainedCharts.ReadAsync(previous, directory, null, null, 2048, default);
            Assert.Equal(previous.Id.Value, page!.Value.GetProperty("runId").GetGuid());
        }
        Assert.False(Directory.Exists(invocation.MutableDirectory));
        Assert.Empty(f.Resources.ReceivedCalls());
    }

    [PythonTheory]
    [InlineData("missing-completion")][InlineData("missing-financial")][InlineData("corrupt-financial")][InlineData("missing-descriptor")]
    [InlineData("foreign-run")][InlineData("stale-generation")][InlineData("foreign-request")][InlineData("foreign-target")]
    [InlineData("foreign-path")][InlineData("wrong-length")][InlineData("wrong-sha")][InlineData("missing-archive")][InlineData("corrupt-archive")]
    public async Task RetiredMutableHistoryCannotBeReusedWithoutEveryExistingQualifiedProof(string defect)
    {
        using var f = new Fixture(ArchiveWorker); var (stop, invocation, replay) = await StartArchiveWorker(f);
        var effect = BacktestingRunEffect.Create(stop, "Stopping"); await f.Effects.QuiesceAsync(effect, default);
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await replay);
        var directory = Path.GetDirectoryName(invocation.CompletionReceiptPath)!;
        var descriptor = Path.Combine(directory, "charts.json"); var evidence = Path.Combine(directory, "completion-evidence.json");
        var saved = await BacktestingControlEvidence.ReadAsync<BacktestingRetainedChartArchive>(descriptor, default);
        var completion = File.ReadAllBytes(invocation.CompletionReceiptPath);
        Directory.Delete(invocation.MutableDirectory, true);
        switch (defect)
        {
            case "missing-completion": File.Delete(invocation.CompletionReceiptPath); break;
            case "missing-financial": File.Delete(evidence); break;
            case "corrupt-financial": File.AppendAllText(evidence, "changed"); break;
            case "missing-descriptor": File.Delete(descriptor); break;
            case "missing-archive": File.Delete(saved.Archive.Path); break;
            case "corrupt-archive":
                var bytes = File.ReadAllBytes(saved.Archive.Path); bytes[^1] ^= 1; File.WriteAllBytes(saved.Archive.Path, bytes); break;
            default:
                saved = defect switch
                {
                    "foreign-run" => saved with { RunId = Guid.NewGuid() },
                    "stale-generation" => saved with { Generation = saved.Generation + 1 },
                    "foreign-request" => saved with { RequestSha256 = new('a', 64) },
                    "foreign-target" => saved with { TargetRegistrySha256 = new('a', 64) },
                    "foreign-path" => saved with { Archive = saved.Archive with { Path = Path.Combine(f.Root, "unowned.zip") } },
                    "wrong-length" => saved with { Archive = saved.Archive with { Bytes = saved.Archive.Bytes + 1 } },
                    "wrong-sha" => saved with { Archive = saved.Archive with { Sha256 = new('a', 64) } },
                    _ => throw new InvalidOperationException("Unknown fixture defect.")
                };
                File.WriteAllBytes(descriptor, JsonSerializer.SerializeToUtf8Bytes(saved)); break;
        }
        var reconstructed = new BacktestingProcessRunEffects(f.Inputs, new(f.Resources), f.Workers, f.Options, f.Lease);
        var error = await Record.ExceptionAsync(() => reconstructed.QuiesceAsync(effect, default));
        var rejected = Assert.IsType<BacktestingCompletionRejection>(error);
        rejected.Quiescence.Require(effect);
        Assert.True(rejected.InnerException is InvalidDataException or FileNotFoundException or DirectoryNotFoundException, rejected.ToString());
        if (defect == "missing-completion") Assert.False(File.Exists(invocation.CompletionReceiptPath));
        else Assert.Equal(completion, File.ReadAllBytes(invocation.CompletionReceiptPath));
        Assert.False(Directory.Exists(invocation.MutableDirectory)); Assert.Empty(f.Resources.ReceivedCalls());
    }

    const string ArchiveWorker = """
import sys,json,os,time,hashlib,uuid,zipfile
fault='none'
i=json.load(open(sys.argv[2],encoding='utf-8'));r=i['Run'];run=r['Id']['Value'];root=i['MutableDirectory'];os.makedirs(root,exist_ok=True)
owner=i['ReadinessReceiptPath']+'.ownership.json'
while not os.path.exists(owner):time.sleep(.01)
w=json.load(open(owner))['Worker']
def write(path,value):
 # Publish a closed immutable inode without a rename/delete handle racing
 # the controller's strict FileShare.Read open on Windows. Test-owned pending
 # links are deliberately retained until fixture disposal after child join.
 pending=path+'.'+uuid.uuid4().hex+'.pending'
 with open(pending,'x') as f:
  json.dump(value,f);f.flush();os.fsync(f.fileno())
 os.link(pending,path)
def evidence(name):
 p=os.path.join(root,name);b=b'{"Scope":"SyntheticStoppedArchiveProcessMechanicsOnly","NotHistoricalTradingProof":true}'
 open(p,'wb').write(b);return p,hashlib.sha256(b).hexdigest()
p,h=evidence('ready-evidence.json');write(i['ReadinessReceiptPath'],dict(Version=1,RunId=run,Generation=r['Generation'],RequestSha256=r['RequestSha256'],TargetRegistrySha256=r['TargetRegistrySha256'],Worker=w,ApplicationState='Running',FeedsAndSeedsReady=True,CapitalReady=True,ReplayAdmissionClosed=True,EvidencePath=p,EvidenceSha256=h))
operation=None
for line in sys.stdin:
 c=json.loads(line)
 if c['Kind']=='Replay':operation=c['OperationId'];write(os.path.join(root,'replay-seen.json'),c);continue
 if c['Kind']!='Stop':raise RuntimeError('Unknown command')
 if operation is None:break
 epoch=str(uuid.uuid4());worker=str(uuid.uuid4());archiveRun=str(uuid.uuid4()) if fault=='foreign-archive' else run
 generation=r['Generation']+1 if fault=='stale-archive' else r['Generation'];at='2026-11-04T14:30:00Z'
 manifest=dict(version=1,runId=archiveRun,generation=generation,workerGeneration=worker,revision=1,pointCount=1,complete=True,epoch=epoch,sessions=[dict(runId=archiveRun,generation=generation,workerGeneration=worker,sessionEpoch=worker,contract='ES20261218',valueDate='2026-11-04',logicalUtc=at)])
 snapshot=dict(runId=run,generation=r['Generation'],workerGeneration=worker,sessionEpoch=worker,revision=1,logicalUtc=at,valueDate='2026-11-04',availableValueDates=['2026-11-04'],financial=None,calendar=[],outlook=None,noCoverage={'fixture':'Synthetic process mechanics only'},history=dict(complete=True,hasMore=False,consistency='Synthetic fixture'),metrics={})
 path=os.path.join(root,'charts.zip')
 with zipfile.ZipFile(path,'w',zipfile.ZIP_DEFLATED) as z:
  z.writestr('manifest.json',json.dumps(manifest));z.writestr('20261104/snapshot.json',json.dumps(snapshot));z.writestr('20261104/index.json',json.dumps([dict(start=0,count=1,file='page.json')]))
  z.writestr('20261104/page.json',json.dumps([dict(identity='synthetic',chart='cash',series='Synthetic fixture',color='#ffffff',sourceUtc=at,value=50000)]))
 data=open(path,'rb').read();a=dict(Path=path,Bytes=len(data),Sha256=hashlib.sha256(data).hexdigest(),PointCount=1,Revision=1)
 if fault=='missing-archive':os.remove(path)
 if fault=='corrupt-sha':a['Sha256']='0'*64
 p,h=evidence('completion-evidence.json');result=dict(Version=1,RunId=run,Generation=r['Generation'],OperationId=operation,RequestSha256=r['RequestSha256'],TargetRegistrySha256=r['TargetRegistrySha256'],Outcome='Stopped',AdmissionStopped=True,CausalWorkDrained=True,FinancialReconciled=True,EvidencePath=p,EvidenceSha256=h,Detail='Synthetic stopped process mechanics only',ChartArchive=a)
 if fault=='foreign-run':result['RunId']=str(uuid.uuid4())
 if fault=='stale-generation':result['Generation']+=1
 if fault=='foreign-request':result['RequestSha256']='0'*64
 if fault=='foreign-target':result['TargetRegistrySha256']='0'*64
 if fault=='foreign-operation':result['OperationId']=str(uuid.uuid4())
 write(i['CompletionReceiptPath'],result);break
""";
}
