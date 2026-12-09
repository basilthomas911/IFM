using System.Diagnostics;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;

namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;

/// <summary>Actual process/pipe/exit mechanics with an explicitly synthetic
/// Python fixture. It starts no API, database, market replay, strategy or order.</summary>
[Collection("BacktestingChildEnvironment")]
public sealed class BacktestingOwnedWorkerProcessTests
{
    sealed class PythonFactAttribute : FactAttribute
    { public PythonFactAttribute() { if (!File.Exists("C:/Python312/python.exe")) Skip = "Requires the local technical Python process fixture."; } }
    sealed class Fixture : IAsyncDisposable
    {
        internal readonly string Root = Path.Combine(Path.GetTempPath(), "ifm-worker-process-unit-" + Guid.NewGuid().ToString("N"));
        internal readonly StackSessionLease Lease;
        internal readonly BacktestingOwnedWorkerProcess Worker;
        internal readonly BacktestingWorkerInvocation Invocation;
        internal string InvocationPath => Path.Combine(Root, "control", "invocation.json");
        internal Fixture(string scenario)
        {
            Directory.CreateDirectory(Root);
            Lease = StackSessionLease.Acquire(Root, StackMode.Backtesting, Path.Combine(Root, "ownership"));
            var script = Path.Combine(Root, "synthetic_protocol_fixture.py"); File.WriteAllText(script, Python);
            var options = new BacktestingHostOptions(1, Root, Root, Path.Combine(Root, "ownership"), Path.Combine(Root, "credentials.json"),
                Path.Combine(Root, "infrastructure.json"), Path.Combine(Root, "inputs.json"), "C:/Python312/python.exe", script,
                // This fixture proves ownership/protocol mechanics, not a cold
                // Python startup benchmark while parallel compiler jobs run.
                "C:/Python312/python.exe", script, Path.Combine(Root, "token"), 22545, [], TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(250));
            var input = new BacktestingStartInput(Guid.NewGuid(), new(2026, 11, 4), new(2026, 11, 4), 50_000, new('c', 64), new('d', 64));
            var run = new BacktestingRun { Id = new(Guid.NewGuid()), OperationId = input.OperationId, Generation = 1, Revision = 3,
                Stage = BacktestingRunStage.Reset, RequestSha256 = BacktestingInputFingerprint.Compute(input), TargetRegistrySha256 = new('b', 64), InfrastructureInstance = new('a', 32) };
            var source = Path.Combine(Root, "synthetic-source.json"); File.WriteAllText(source, JsonSerializer.Serialize(new { Scenario = scenario }));
            using var current = Process.GetCurrentProcess();
            Invocation = new(1, run, input, Path.Combine(Root, "frozen-operation.json"), source, Path.Combine(Root, "preset.json"),
                Path.Combine(Root, "target.json"), Path.Combine(Root, "generation.json"), Path.Combine(Root, "mutable"),
                Path.Combine(Root, "control", "ready.json"), Path.Combine(Root, "control", "completed.json"), Lease.Token,
                StackProcessIdentity.Capture(current), StackSessionLease.ReceiptPath(Root, Path.Combine(Root, "ownership")));
            Worker = new(options, Lease);
        }
        public async ValueTask DisposeAsync()
        {
            await Worker.DisposeAsync(); Lease.Dispose();
            Directory.Delete(Root, true); // Exact test-owned GUID directory, never a configured run target.
        }
    }

    [PythonFact]
    public async Task ReusedPredecessorWorkerPidProvesAbsenceWithoutTouchingItsCurrentOccupant()
    {
        await using var f = new Fixture("complete");
        using var occupant = UnrelatedProcess();
        try
        {
            var actual = StackProcessIdentity.Capture(occupant);
            var predecessor = actual with { StartedUtcTicks = actual.StartedUtcTicks - 1 };
            Assert.Equal(ProcessIdentityStatus.Reused, new StackProcessInspector().Inspect(predecessor));
            var owner = new BacktestingWorkerOwnership(1, Guid.NewGuid(), 1, new('a', 64), Guid.NewGuid(),
                f.Invocation.Controller, predecessor, new('b', 64));
            Assert.Equal(predecessor, Assert.Single(await f.Worker.QuiesceAsync([owner], Guid.NewGuid(), default)));
            Assert.False(occupant.HasExited);
            Assert.Equal(actual, StackProcessIdentity.Capture(occupant));
        }
        finally { occupant.StandardInput.Close(); await occupant.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)); }
    }

    [PythonFact]
    public async Task ExactAbandonedWorkerCanBeStoppedWhenItsOldControllerPidIsProvablyReused()
    {
        await using var f = new Fixture("complete");
        using var child = UnrelatedProcess();
        try
        {
            var actual = StackProcessIdentity.Capture(child);
            var oldController = f.Invocation.Controller with { StartedUtcTicks = f.Invocation.Controller.StartedUtcTicks - 1 };
            Assert.Equal(ProcessIdentityStatus.Reused, new StackProcessInspector().Inspect(oldController));
            var owner = new BacktestingWorkerOwnership(1, Guid.NewGuid(), 1, new('a', 64), Guid.NewGuid(), oldController, actual, new('b', 64));
            Assert.Equal(actual, Assert.Single(await f.Worker.QuiesceAsync([owner], Guid.NewGuid(), default)));
            Assert.True(child.HasExited);
        }
        finally { if (!child.HasExited) { child.StandardInput.Close(); await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)); } }
    }

    [PythonFact]
    public async Task SameCreationForeignPathIsUnverifiedAndCannotBeDeclaredQuiescent()
    {
        await using var f = new Fixture("complete");
        using var occupant = UnrelatedProcess();
        try
        {
            var actual = StackProcessIdentity.Capture(occupant);
            var unknown = actual with { ExecutablePath = Path.Combine(f.Root, "different.exe") };
            Assert.Equal(ProcessIdentityStatus.Unverified, new StackProcessInspector().Inspect(unknown));
            var owner = new BacktestingWorkerOwnership(1, Guid.NewGuid(), 1, new('a', 64), Guid.NewGuid(), f.Invocation.Controller, unknown, new('b', 64));
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => f.Worker.QuiesceAsync([owner], Guid.NewGuid(), default));
            Assert.Equal("BACKTEST.WORKER.EXIT_UNVERIFIED", error.Message); Assert.False(occupant.HasExited);
        }
        finally { occupant.StandardInput.Close(); await occupant.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)); }
    }

    [PythonFact]
    public async Task LiveOrUnverifiedOtherControllerStillPreventsTerminatingItsExactWorker()
    {
        await using var f = new Fixture("complete");
        using var child = UnrelatedProcess();
        try
        {
            var actual = StackProcessIdentity.Capture(child);
            foreach (var controller in new[] { f.Invocation.Controller,
                f.Invocation.Controller with { ExecutablePath = Path.Combine(f.Root, "unknown-controller.exe") } })
            {
                var owner = new BacktestingWorkerOwnership(1, Guid.NewGuid(), 1, new('a', 64), Guid.NewGuid(), controller, actual, new('b', 64));
                var error = await Assert.ThrowsAsync<InvalidOperationException>(() => f.Worker.QuiesceAsync([owner], Guid.NewGuid(), default));
                Assert.Equal("BACKTEST.WORKER.OTHER_CONTROLLER_ACTIVE", error.Message); Assert.False(child.HasExited);
            }
        }
        finally { child.StandardInput.Close(); await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)); }
    }

    static Process UnrelatedProcess()
    {
        var start = new ProcessStartInfo("C:/Python312/python.exe")
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true };
        start.ArgumentList.Add("-c"); start.ArgumentList.Add("import sys; sys.stdin.readline()");
        start.Environment.Clear();
        start.Environment["SystemRoot"] = Environment.GetEnvironmentVariable("SystemRoot") ?? "C:/Windows";
        return Process.Start(start) ?? throw new IOException("Synthetic occupant did not start.");
    }

    [PythonFact]
    public async Task ActualChildCannotReplayBeforeReadyAndQuiescenceJoinsItsRealExit()
    {
        await using var f = new Fixture("complete");
        var ready = await f.Worker.PrepareAsync(f.Invocation, f.InvocationPath, default);
        Assert.Equal("Running", ready.ApplicationState); Assert.True(ready.ReplayAdmissionClosed);
        Assert.False(File.Exists(f.Invocation.CompletionReceiptPath));
        var rejected = await Assert.ThrowsAsync<InvalidDataException>(() => f.Worker.ReplayAsync(f.Invocation, Guid.NewGuid(), default));
        Assert.Equal("BACKTEST.WORKER.REPLAY_ADMISSION_FENCED", rejected.Message);
        Assert.Equal(ProcessIdentityStatus.Live, new StackProcessInspector().Inspect(ready.Worker));
        Assert.False(File.Exists(f.Invocation.CompletionReceiptPath));
        var operation = BacktestingRunEffect.Create(f.Invocation.Run, BacktestingRunStage.Replaying.ToString()).OperationId;
        var completion = await f.Worker.ReplayAsync(f.Invocation, operation, default);
        Assert.Equal("Completed", completion.Outcome); Assert.True(completion.FinancialReconciled);
        Assert.Equal(completion, await f.Worker.ReplayAsync(f.Invocation, operation, default));
        var owner = await BacktestingControlEvidence.ReadAsync<BacktestingWorkerOwnership>(BacktestingOwnedWorkerProcess.OwnershipPath(f.Invocation), default);
        Assert.Equal(ready.Worker, owner.Worker);
        var stopped = await f.Worker.QuiesceAsync([owner], Guid.NewGuid(), default);
        Assert.Equal(ready.Worker, Assert.Single(stopped));
        Assert.Equal(ProcessIdentityStatus.Missing, new StackProcessInspector().Inspect(ready.Worker));
    }

    [PythonFact]
    public async Task CancelDuringPreparationStopsAndJoinsTheActualUnresponsiveChild()
    {
        await using var f = new Fixture("hang");
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Worker.PrepareAsync(f.Invocation, f.InvocationPath, cancel.Token));
        var owner = await BacktestingControlEvidence.ReadAsync<BacktestingWorkerOwnership>(BacktestingOwnedWorkerProcess.OwnershipPath(f.Invocation), default);
        Assert.Equal(ProcessIdentityStatus.Missing, new StackProcessInspector().Inspect(owner.Worker));
    }

    [PythonFact]
    public async Task ForeignReadinessCannotQualifyAndItsChildIsJoined()
    {
        await using var f = new Fixture("foreign-ready");
        await Assert.ThrowsAsync<InvalidDataException>(() => f.Worker.PrepareAsync(f.Invocation, f.InvocationPath, default));
        var owner = await BacktestingControlEvidence.ReadAsync<BacktestingWorkerOwnership>(BacktestingOwnedWorkerProcess.OwnershipPath(f.Invocation), default);
        Assert.Equal(ProcessIdentityStatus.Missing, new StackProcessInspector().Inspect(owner.Worker));
    }

    [PythonFact]
    public async Task ExitOrUnreconciledCompletionCannotBecomeACompletedRun()
    {
        await using var f = new Fixture("unreconciled");
        var ready = await f.Worker.PrepareAsync(f.Invocation, f.InvocationPath, default);
        var operation = BacktestingRunEffect.Create(f.Invocation.Run, BacktestingRunStage.Replaying.ToString()).OperationId;
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => f.Worker.ReplayAsync(f.Invocation, operation, default));
        Assert.Equal("BACKTEST.WORKER.COMPLETION_FENCED", error.Message);
        Assert.Equal(ProcessIdentityStatus.Missing, new StackProcessInspector().Inspect(ready.Worker));
    }

    [PythonFact]
    public async Task OwnedWindowsJobJoinsDescendantsAfterTheWorkerChildExits()
    {
        await using var f = new Fixture("descendant");
        await f.Worker.PrepareAsync(f.Invocation, f.InvocationPath, default);
        var pid = int.Parse(await File.ReadAllTextAsync(Path.Combine(f.Invocation.MutableDirectory, "descendant.pid")), System.Globalization.CultureInfo.InvariantCulture);
        using var descendant = Process.GetProcessById(pid); var identity = StackProcessIdentity.Capture(descendant);
        Assert.Equal(ProcessIdentityStatus.Live, new StackProcessInspector().Inspect(identity));
        var owner = await BacktestingControlEvidence.ReadAsync<BacktestingWorkerOwnership>(BacktestingOwnedWorkerProcess.OwnershipPath(f.Invocation), default);
        await f.Worker.QuiesceAsync([owner], Guid.NewGuid(), default);
        Assert.Equal(ProcessIdentityStatus.Missing, new StackProcessInspector().Inspect(identity));
    }

    [PythonFact]
    public async Task StructuredStartupFailureRetainsItsCauseAndForeignFailureCannotBeBorrowed()
    {
        await using (var f = new Fixture("failure-receipt"))
        {
            var failure = await Assert.ThrowsAsync<BacktestingWorkerProcessFailure>(() => f.Worker.PrepareAsync(f.Invocation, f.InvocationPath, default));
            Assert.Equal("REPLAY.NO_COVERAGE", failure.Failure.Code);
            Assert.Contains("Synthetic", failure.Message);
            var owner = await BacktestingControlEvidence.ReadAsync<BacktestingWorkerOwnership>(BacktestingOwnedWorkerProcess.OwnershipPath(f.Invocation), default);
            Assert.Equal(ProcessIdentityStatus.Missing, new StackProcessInspector().Inspect(owner.Worker));
        }
        await using (var f = new Fixture("foreign-failure"))
            await Assert.ThrowsAsync<InvalidDataException>(() => f.Worker.PrepareAsync(f.Invocation, f.InvocationPath, default));
    }

    [PythonFact]
    public async Task ActualChildReceivesNoParentControlStorageOrProviderCredentials()
    {
        string[] keys = ["POSTGRES_BACKTEST_KEY", "SCYLLADB_DEV_KEY", "NATS_AUTH_TOKEN", "DATABENTO_API_KEY",
            "FMP_API_KEY", "IFM_RESET_CREDENTIAL", "IFM_CONTROL_TOKEN_FILE", "ConnectionStrings__Default", "AZURE_STORAGE_CONNECTION_STRING"];
        var prior = keys.Append("DOTNET_TEST_DIAGNOSTIC_FLAG").ToDictionary(key => key, Environment.GetEnvironmentVariable);
        try
        {
            foreach (var key in keys) Environment.SetEnvironmentVariable(key, "synthetic-parent-secret-never-deliver");
            Environment.SetEnvironmentVariable("DOTNET_TEST_DIAGNOSTIC_FLAG", "diagnostic-setting-retained");
            await using var f = new Fixture("environment");
            await f.Worker.PrepareAsync(f.Invocation, f.InvocationPath, default);
            using var observed = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(f.Invocation.MutableDirectory, "environment-presence.json")));
            Assert.All(keys, key => Assert.False(observed.RootElement.GetProperty("Contains").GetProperty(key).GetBoolean()));
            Assert.Equal("diagnostic-setting-retained", observed.RootElement.GetProperty("Debug").GetString());
            Assert.True(observed.RootElement.GetProperty("HasPath").GetBoolean());
            Assert.Equal("Backtesting", observed.RootElement.GetProperty("Mode").GetString());
        }
        finally { foreach (var pair in prior) Environment.SetEnvironmentVariable(pair.Key, pair.Value); }
    }

    const string Python = """
import sys,json,os,time,hashlib,uuid,subprocess
assert sys.argv[1]=='--backtesting-worker'
i=json.load(open(sys.argv[2],encoding='utf-8')); r=i['Run']; run=r['Id']['Value']
scenario=json.load(open(i['SourceManifestPath'],encoding='utf-8'))['Scenario']
if scenario=='hang':
    while True: time.sleep(.1)
owner=i['ReadinessReceiptPath']+'.ownership.json'
while not os.path.exists(owner): time.sleep(.01)
w=json.load(open(owner,encoding='utf-8'))['Worker']
os.makedirs(i['MutableDirectory'],exist_ok=True)
if scenario=='environment':
    keys=['POSTGRES_BACKTEST_KEY','SCYLLADB_DEV_KEY','NATS_AUTH_TOKEN','DATABENTO_API_KEY','FMP_API_KEY',
          'IFM_RESET_CREDENTIAL','IFM_CONTROL_TOKEN_FILE','ConnectionStrings__Default','AZURE_STORAGE_CONNECTION_STRING']
    with open(os.path.join(i['MutableDirectory'],'environment-presence.json'),'w') as f:
        json.dump(dict(Contains={k:k in os.environ for k in keys},Debug=os.environ.get('DOTNET_TEST_DIAGNOSTIC_FLAG'),
            HasPath=bool(os.environ.get('PATH')),Mode=os.environ.get('DOTNET_ENVIRONMENT')),f)
if scenario=='descendant':
    child=subprocess.Popen([sys.executable,'-c','import time;time.sleep(90)'])
    with open(os.path.join(i['MutableDirectory'],'descendant.pid'),'w') as f: f.write(str(child.pid))
def write(path,value):
    with open(path+'.pending','w',encoding='utf-8') as f: json.dump(value,f)
    os.replace(path+'.pending',path)
if scenario in ['failure-receipt','foreign-failure']:
    write(os.path.join(i['MutableDirectory'],'worker-failure.json'),dict(Version=1,
        RunId=str(uuid.uuid4()) if scenario=='foreign-failure' else run,Generation=r['Generation'],RequestSha256=r['RequestSha256'],
        TargetRegistrySha256=r['TargetRegistrySha256'],Code='REPLAY.NO_COVERAGE',Detail='Synthetic fixture source is absent.'))
    sys.exit(23)
def evidence(name):
    p=os.path.join(i['MutableDirectory'],name)
    b=b'{"Scope":"SyntheticProcessProtocolMechanicsOnly","NoHistoricalTradingClaim":true}'
    with open(p,'wb') as f: f.write(b)
    return p,hashlib.sha256(b).hexdigest()
p,h=evidence('ready-evidence.json')
write(i['ReadinessReceiptPath'],dict(Version=1,RunId=str(uuid.uuid4()) if scenario=='foreign-ready' else run,
    Generation=r['Generation'],RequestSha256=r['RequestSha256'],TargetRegistrySha256=r['TargetRegistrySha256'],Worker=w,
    ApplicationState='Running',FeedsAndSeedsReady=True,CapitalReady=True,ReplayAdmissionClosed=True,EvidencePath=p,EvidenceSha256=h))
for line in sys.stdin:
    c=json.loads(line)
    if c['Kind']=='Stop': break
    assert c['Kind']=='Replay'
    p,h=evidence('completion-evidence.json')
    write(i['CompletionReceiptPath'],dict(Version=1,RunId=run,Generation=r['Generation'],OperationId=c['OperationId'],
        RequestSha256=r['RequestSha256'],TargetRegistrySha256=r['TargetRegistrySha256'],Outcome='Completed',AdmissionStopped=True,
        CausalWorkDrained=True,FinancialReconciled=scenario!='unreconciled',EvidencePath=p,EvidenceSha256=h,Detail='Synthetic protocol mechanics only.'))
""";
}

[CollectionDefinition("BacktestingChildEnvironment", DisableParallelization = true)]
public sealed class BacktestingChildEnvironmentCollection;
