using System.Diagnostics;
using System.Text.Json;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;

namespace TomasAI.IFM.Application.Backtesting.Control;

public sealed class BacktestingWorkerProcessFailure(BacktestingWorkerFailure failure)
    : InvalidOperationException(failure.Code + ": " + failure.Detail)
{
    public BacktestingWorkerFailure Failure { get; } = failure;
}

public interface IBacktestingWorkerProcess
{
    Task<BacktestingWorkerReadiness> PrepareAsync(BacktestingWorkerInvocation invocation, string invocationPath, CancellationToken token);
    Task<BacktestingWorkerCompletion> ReplayAsync(BacktestingWorkerInvocation invocation, Guid operationId, CancellationToken token);
    Task<IReadOnlyList<StackProcessIdentity>> QuiesceAsync(IReadOnlyList<BacktestingWorkerOwnership> workers, Guid operationId, CancellationToken token);
}

/// <summary>Owns real child handles and joins physical exit before quiescence.
/// An abandoned controller never resumes an old replay. Stdin EOF is also Stop;
/// an unresponsive exactly identified owned child is terminated, not called healthy.</summary>
public sealed class BacktestingOwnedWorkerProcess : IBacktestingWorkerProcess, IAsyncDisposable
{
    sealed record Child(Process Process, BacktestingWorkerInvocation Invocation, Task Output, Task Error,
        BacktestingChildProcessJob Job, StackProcessIdentity? Identity = null);
    readonly BacktestingHostOptions options;
    readonly StackSessionLease lease;
    readonly Dictionary<Guid, Child> children = [];
    readonly IStackProcessInspector inspector = new StackProcessInspector();
    readonly SemaphoreSlim serial = new(1, 1);
    public BacktestingOwnedWorkerProcess(BacktestingHostOptions options, StackSessionLease lease)
        => (this.options, this.lease) = (options, lease);

    public async Task<BacktestingWorkerReadiness> PrepareAsync(BacktestingWorkerInvocation invocation, string invocationPath, CancellationToken token)
    {
        await serial.WaitAsync(token).ConfigureAwait(false);
        try
        {
            lease.AssertOwned(); RequireInvocation(invocation);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(invocation);
            await BacktestingControlEvidence.WriteOrVerifyAsync(invocationPath, bytes, token).ConfigureAwait(false);
            if (!children.TryGetValue(invocation.Run.Id.Value, out var child))
            {
                if (File.Exists(OwnershipPath(invocation))) throw new InvalidOperationException("BACKTEST.WORKER.PREVIOUS_PROCESS_CANNOT_RESUME");
                // Only a newly launched child uses this protocol. Never retrofit
                // evidence onto an abandoned legacy worker/invocation.
                await BacktestingReplayAdmissionEvidence.RecordProtocolAsync(invocation, token).ConfigureAwait(false);
                var start = new ProcessStartInfo(options.WorkerExecutablePath) { UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    WorkingDirectory = options.Workspace };
                if (options.WorkerAssemblyPath is { } assembly) start.ArgumentList.Add(assembly);
                start.ArgumentList.Add("--backtesting-worker"); start.ArgumentList.Add(invocationPath);
                BacktestingChildEnvironment.Sanitize(start);
                BacktestingChildEnvironment.ApplyWorkerQualificationOptions(start);
                start.Environment["DOTNET_ENVIRONMENT"] = "Backtesting";
                start.Environment["ASPNETCORE_ENVIRONMENT"] = "Backtesting";
                var job = new BacktestingChildProcessJob();
                Process process;
                try { process = Process.Start(start) ?? throw new InvalidOperationException("BACKTEST.WORKER.START_FAILED"); }
                catch { job.Dispose(); throw; }
                child = new(process, invocation, DrainAsync(process.StandardOutput), DrainAsync(process.StandardError), job);
                children.Add(invocation.Run.Id.Value, child);
                try
                {
                    child.Job.Assign(process);
                    var identity = StackProcessIdentity.Capture(process); lease.TrackChild(identity);
                    child = child with { Identity = identity }; children[invocation.Run.Id.Value] = child;
                    var ownership = new BacktestingWorkerOwnership(1, invocation.Run.Id.Value, invocation.Run.Generation,
                        invocation.Run.TargetRegistrySha256, lease.Token, invocation.Controller, identity, BacktestingControlEvidence.Hash(bytes));
                    await BacktestingControlEvidence.WriteOrVerifyAsync(OwnershipPath(invocation), JsonSerializer.SerializeToUtf8Bytes(ownership), token).ConfigureAwait(false);
                }
                catch { await StopChildAsync(child, Guid.NewGuid(), CancellationToken.None).ConfigureAwait(false); throw; }
            }
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token); deadline.CancelAfter(options.WorkerReadinessTimeout);
            try
            {
                while (!File.Exists(invocation.ReadinessReceiptPath))
                {
                    if (child.Process.HasExited) throw await FailureAsync(invocation, "BACKTEST.WORKER.EXITED_BEFORE_READY", deadline.Token).ConfigureAwait(false);
                    await Task.Delay(TimeSpan.FromMilliseconds(50), TimeProvider.System, deadline.Token).ConfigureAwait(false);
                }
                var ready = await ReadinessAsync(invocation, deadline.Token).ConfigureAwait(false);
                if (child.Identity != ready.Worker || inspector.Inspect(ready.Worker) != ProcessIdentityStatus.Live)
                    throw new InvalidDataException("BACKTEST.WORKER.READINESS_PROCESS_MISMATCH");
                return ready;
            }
            catch (Exception error)
            {
                await StopChildAsync(child, Guid.NewGuid(), CancellationToken.None).ConfigureAwait(false);
                if (error is not OperationCanceledException && File.Exists(FailurePath(invocation)))
                    throw await FailureAsync(invocation, "BACKTEST.WORKER.PREPARATION_FAILED", CancellationToken.None).ConfigureAwait(false);
                throw;
            }
        }
        finally { serial.Release(); }
    }

    public async Task<BacktestingWorkerCompletion> ReplayAsync(BacktestingWorkerInvocation invocation, Guid operationId, CancellationToken token)
    {
        RequireInvocation(invocation);
        if (!children.TryGetValue(invocation.Run.Id.Value, out var child)) throw new InvalidOperationException("BACKTEST.WORKER.NOT_OWNED");
        if (File.Exists(invocation.CompletionReceiptPath)) return await CompletionAsync(invocation, operationId, token).ConfigureAwait(false);
        await BacktestingReplayAdmissionEvidence.RecordAsync(invocation, operationId, token).ConfigureAwait(false);
        await SendAsync(child, operationId, "Replay", token).ConfigureAwait(false);
        try
        {
            while (!File.Exists(invocation.CompletionReceiptPath))
            {
                if (child.Process.HasExited) throw await FailureAsync(invocation, "BACKTEST.WORKER.EXITED_WITHOUT_COMPLETION", token).ConfigureAwait(false);
                await Task.Delay(TimeSpan.FromMilliseconds(50), TimeProvider.System, token).ConfigureAwait(false);
            }
            var completion = await CompletionAsync(invocation, operationId, token).ConfigureAwait(false);
            if (completion.Outcome != "Completed") throw new InvalidOperationException("BACKTEST.WORKER.REPLAY_NOT_COMPLETED");
            return completion;
        }
        catch (Exception error)
        {
            await StopChildAsync(child, operationId, CancellationToken.None).ConfigureAwait(false);
            if (error is not OperationCanceledException && File.Exists(FailurePath(invocation)))
                throw await FailureAsync(invocation, "BACKTEST.WORKER.REPLAY_FAILED", CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    public async Task<IReadOnlyList<StackProcessIdentity>> QuiesceAsync(IReadOnlyList<BacktestingWorkerOwnership> workers, Guid operationId, CancellationToken token)
    {
        lease.AssertOwned(); var result = new List<StackProcessIdentity>();
        foreach (var owned in workers)
        {
            if (owned.Version != 1 || owned.Worker.ProcessId <= 0 || owned.Controller == owned.Worker)
                throw new InvalidDataException("BACKTEST.WORKER.OWNERSHIP_INVALID");
            if (children.TryGetValue(owned.RunId, out var child))
            {
                if (child.Identity != owned.Worker) throw new InvalidDataException("BACKTEST.WORKER.IDENTITY_CHANGED");
                await StopChildAsync(child, operationId, token).ConfigureAwait(false);
            }
            else
            {
                var state = inspector.Inspect(owned.Worker);
                if (state == ProcessIdentityStatus.Live)
                {
                    // Only an abandoned controller's exact child may be fenced.
                    if (!StackProcessInspector.IsOriginalProcessAbsent(inspector.Inspect(owned.Controller)))
                        throw new InvalidOperationException("BACKTEST.WORKER.OTHER_CONTROLLER_ACTIVE");
                    using var process = Process.GetProcessById(owned.Worker.ProcessId);
                    if (StackProcessIdentity.Capture(process) != owned.Worker) throw new InvalidOperationException("BACKTEST.WORKER.IDENTITY_CHANGED");
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync(token).WaitAsync(options.WorkerStopTimeout, TimeProvider.System, token).ConfigureAwait(false);
                }
            }
            if (!StackProcessInspector.IsOriginalProcessAbsent(inspector.Inspect(owned.Worker)))
                throw new InvalidOperationException("BACKTEST.WORKER.EXIT_UNVERIFIED");
            result.Add(owned.Worker);
        }
        return result;
    }

    async Task StopChildAsync(Child child, Guid operation, CancellationToken token)
    {
        if (!child.Process.HasExited)
        {
            try { await SendAsync(child, operation, "Stop", token).ConfigureAwait(false); }
            catch (Exception error) when (error is IOException or OperationCanceledException) { } // Exit remains mandatory even if stdin closed/cancelled.
            try { await child.Process.WaitForExitAsync().WaitAsync(options.WorkerStopTimeout, TimeProvider.System, token).ConfigureAwait(false); }
            catch (Exception error) when (error is TimeoutException or OperationCanceledException)
            {
                if (!child.Process.HasExited) child.Process.Kill(entireProcessTree: true);
                await child.Process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20), TimeProvider.System, CancellationToken.None).ConfigureAwait(false);
            }
        }
        await child.Job.TerminateAndJoinAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(false);
        await Task.WhenAll(child.Output, child.Error).WaitAsync(TimeSpan.FromSeconds(20), TimeProvider.System, CancellationToken.None).ConfigureAwait(false);
        if (!child.Process.HasExited) throw new InvalidOperationException("BACKTEST.WORKER.EXIT_UNVERIFIED");
    }
    static Task SendAsync(Child child, Guid operation, string kind, CancellationToken token)
        => child.Process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new BacktestingWorkerCommand(1,
            child.Invocation.Run.Id.Value, child.Invocation.Run.Generation, operation, kind)).AsMemory(), token);
    static async Task DrainAsync(StreamReader reader)
    { var buffer = new char[4096]; while (await reader.ReadAsync(buffer).ConfigureAwait(false) != 0) { } }
    public static string OwnershipPath(BacktestingWorkerInvocation invocation) => invocation.ReadinessReceiptPath + ".ownership.json";
    public static string FailurePath(BacktestingWorkerInvocation invocation) => Path.Combine(invocation.MutableDirectory, "worker-failure.json");
    public static async Task<BacktestingWorkerFailure?> ReadFailureAsync(BacktestingWorkerInvocation invocation, CancellationToken token)
    {
        if (!File.Exists(FailurePath(invocation))) return null;
        return ParseFailure(invocation, await BacktestingControlEvidence.ReadAsync(FailurePath(invocation), token).ConfigureAwait(false));
    }
    internal static BacktestingWorkerFailure ParseFailure(BacktestingWorkerInvocation invocation, byte[] bytes)
    {
        var failure = JsonSerializer.Deserialize<BacktestingWorkerFailure>(bytes)
            ?? throw new InvalidDataException("BACKTEST.WORKER.FAILURE_RECEIPT_FENCED");
        if (failure.Version != 1 || failure.RunId != invocation.Run.Id.Value || failure.Generation != invocation.Run.Generation
            || failure.RequestSha256 != invocation.Run.RequestSha256 || failure.TargetRegistrySha256 != invocation.Run.TargetRegistrySha256
            || string.IsNullOrWhiteSpace(failure.Code) || failure.Code.Length > 128
            || failure.Code.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('.' or '_'))
            || failure.Detail is null || failure.Detail.Length > 4096)
            throw new InvalidDataException("BACKTEST.WORKER.FAILURE_RECEIPT_FENCED");
        return failure;
    }
    static async Task<Exception> FailureAsync(BacktestingWorkerInvocation invocation, string fallback, CancellationToken token)
        => await ReadFailureAsync(invocation, token).ConfigureAwait(false) is { } failure
            ? new BacktestingWorkerProcessFailure(failure) : new InvalidOperationException(fallback);

    public static async Task<BacktestingWorkerReadiness> ReadinessAsync(BacktestingWorkerInvocation invocation, CancellationToken token)
    {
        var ready = await BacktestingControlEvidence.ReadAsync<BacktestingWorkerReadiness>(invocation.ReadinessReceiptPath, token).ConfigureAwait(false);
        if (ready.Version != 1 || ready.RunId != invocation.Run.Id.Value || ready.Generation != invocation.Run.Generation
            || ready.RequestSha256 != invocation.Run.RequestSha256 || ready.TargetRegistrySha256 != invocation.Run.TargetRegistrySha256
            || ready.ApplicationState != "Running" || !ready.FeedsAndSeedsReady || !ready.CapitalReady || !ready.ReplayAdmissionClosed)
            throw new InvalidDataException("BACKTEST.WORKER.READINESS_FENCED");
        await VerifyEvidenceAsync(invocation, ready.EvidencePath, ready.EvidenceSha256, token).ConfigureAwait(false); return ready;
    }
    static async Task<BacktestingWorkerCompletion> CompletionAsync(BacktestingWorkerInvocation invocation, Guid operation, CancellationToken token)
    {
        var result = await BacktestingControlEvidence.ReadAsync<BacktestingWorkerCompletion>(invocation.CompletionReceiptPath, token).ConfigureAwait(false);
        if (result.Version != 1 || result.RunId != invocation.Run.Id.Value || result.Generation != invocation.Run.Generation || result.OperationId != operation
            || result.RequestSha256 != invocation.Run.RequestSha256 || result.TargetRegistrySha256 != invocation.Run.TargetRegistrySha256
            || !result.AdmissionStopped || !result.CausalWorkDrained || result.Outcome is not ("Completed" or "Stopped" or "Failed")
            || result.Outcome != "Failed" && !result.FinancialReconciled)
            throw new InvalidDataException("BACKTEST.WORKER.COMPLETION_FENCED");
        await VerifyEvidenceAsync(invocation, result.EvidencePath, result.EvidenceSha256, token).ConfigureAwait(false); return result;
    }
    static async Task VerifyEvidenceAsync(BacktestingWorkerInvocation invocation, string path, string hash, CancellationToken token)
    {
        BacktestingControlEvidence.RequireWithin(path, invocation.MutableDirectory);
        if (BacktestingControlEvidence.Hash(await BacktestingControlEvidence.ReadAsync(path, token, 4 * 1024 * 1024).ConfigureAwait(false)) != hash)
            throw new InvalidDataException("BACKTEST.WORKER.EVIDENCE_CHANGED");
    }
    void RequireInvocation(BacktestingWorkerInvocation invocation)
    {
        lease.AssertOwned();
        if (invocation.Version != 1 || invocation.StackOwnerToken != lease.Token || invocation.Run.Id.Value == Guid.Empty
            || invocation.Input.OperationId != invocation.Run.OperationId || invocation.Run.RequestSha256 != BacktestingInputFingerprint.Compute(invocation.Input))
            throw new InvalidDataException("BACKTEST.WORKER.INVOCATION_FENCED");
    }
    public async ValueTask DisposeAsync()
    {
        foreach (var child in children.Values)
        { await StopChildAsync(child, Guid.NewGuid(), CancellationToken.None).ConfigureAwait(false); child.Job.Dispose(); child.Process.Dispose(); }
        children.Clear(); serial.Dispose();
    }
}
