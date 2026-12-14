using System.Text.Json;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;

namespace TomasAI.IFM.Application.Backtesting.Control;

public sealed record BacktestingRetainedFailureDescriptor(int Version, Guid RunId, long Generation,
    string RequestSha256, string TargetRegistrySha256, string InvocationSha256,
    StackProcessIdentity Worker, StackProcessIdentity Controller, string OriginalReceiptPath,
    int OriginalBytes, string OriginalSha256, string QuiescenceSha256);

/// <summary>Original bounded failure evidence survives mutable retirement. It never certifies completion or drain.</summary>
public static class BacktestingRetainedWorkerFailure
{
    const string Receipt = "worker-failure.retained.json", Body = "worker-failure.original.json", Exit = "worker-failure.quiescence.json";

    public static async Task RetainAsync(BacktestingWorkerInvocation invocation, BacktestingWorkerOwnership owner,
        string directory, byte[] exitedWritersProof, CancellationToken token)
    {
        var invocationHash = await RequireOwnerAsync(invocation, owner, directory, token).ConfigureAwait(false);
        RequireExit(exitedWritersProof, owner);
        var source = BacktestingOwnedWorkerProcess.FailurePath(invocation);
        if (!File.Exists(source))
        {
            // Missing after retirement may only reuse an already authenticated original.
            if (File.Exists(Path.Combine(directory, Receipt)) || File.Exists(Path.Combine(directory, Body)) || File.Exists(Path.Combine(directory, Exit)))
                await ReadAsync(invocation, directory, token).ConfigureAwait(false);
            return;
        }
        var bytes = await BacktestingControlEvidence.ReadAsync(source, token).ConfigureAwait(false);
        BacktestingOwnedWorkerProcess.ParseFailure(invocation, bytes);
        var descriptor = new BacktestingRetainedFailureDescriptor(1, owner.RunId, owner.Generation,
            invocation.Run.RequestSha256, owner.TargetRegistrySha256, invocationHash, owner.Worker, owner.Controller,
            source, bytes.Length, BacktestingControlEvidence.Hash(bytes), BacktestingControlEvidence.Hash(exitedWritersProof));
        // On a later quiescence the original immutable proof remains authoritative.
        if (File.Exists(Path.Combine(directory, Receipt)))
        {
            await ReadAsync(invocation, directory, token).ConfigureAwait(false);
            return;
        }
        await BacktestingControlEvidence.WriteOrVerifyAsync(Path.Combine(directory, Body), bytes, token).ConfigureAwait(false);
        await BacktestingControlEvidence.WriteOrVerifyAsync(Path.Combine(directory, Exit), exitedWritersProof, token).ConfigureAwait(false);
        await BacktestingControlEvidence.WriteOrVerifyAsync(Path.Combine(directory, Receipt), JsonSerializer.SerializeToUtf8Bytes(descriptor), token).ConfigureAwait(false);
    }

    public static async Task<BacktestingWorkerFailure?> ReadAsync(BacktestingWorkerInvocation invocation, string directory, CancellationToken token)
    {
        var receipt = Path.Combine(directory, Receipt);
        var source = BacktestingOwnedWorkerProcess.FailurePath(invocation);
        if (!File.Exists(receipt))
        {
            if (File.Exists(Path.Combine(directory, Body)) || File.Exists(Path.Combine(directory, Exit)))
                throw new InvalidDataException("BACKTEST.WORKER.FAILURE_RETENTION_INCOMPLETE");
            return await BacktestingOwnedWorkerProcess.ReadFailureAsync(invocation, token).ConfigureAwait(false);
        }
        var saved = await BacktestingControlEvidence.ReadAsync<BacktestingRetainedFailureDescriptor>(receipt, token).ConfigureAwait(false);
        var owner = await BacktestingControlEvidence.ReadAsync<BacktestingWorkerOwnership>(Path.Combine(directory, "ready.json.ownership.json"), token).ConfigureAwait(false);
        var invocationHash = await RequireOwnerAsync(invocation, owner, directory, token).ConfigureAwait(false);
        if (saved.Version != 1 || saved.RunId != owner.RunId || saved.Generation != owner.Generation
            || saved.RequestSha256 != invocation.Run.RequestSha256 || saved.TargetRegistrySha256 != owner.TargetRegistrySha256
            || saved.InvocationSha256 != invocationHash || saved.Worker != owner.Worker || saved.Controller != owner.Controller
            || saved.OriginalReceiptPath != source || saved.OriginalBytes is <= 0 or > 65536)
            throw new InvalidDataException("BACKTEST.WORKER.RETAINED_FAILURE_SCOPE_FENCED");
        var bytes = await BacktestingControlEvidence.ReadAsync(Path.Combine(directory, Body), token).ConfigureAwait(false);
        var exited = await BacktestingControlEvidence.ReadAsync(Path.Combine(directory, Exit), token).ConfigureAwait(false);
        if (bytes.Length != saved.OriginalBytes || BacktestingControlEvidence.Hash(bytes) != saved.OriginalSha256
            || BacktestingControlEvidence.Hash(exited) != saved.QuiescenceSha256)
            throw new InvalidDataException("BACKTEST.WORKER.RETAINED_FAILURE_CHANGED");
        RequireExit(exited, owner);
        if (File.Exists(source) && !(await BacktestingControlEvidence.ReadAsync(source, token).ConfigureAwait(false)).AsSpan().SequenceEqual(bytes))
            throw new InvalidDataException("BACKTEST.WORKER.FAILURE_ORIGINAL_CONFLICT");
        return BacktestingOwnedWorkerProcess.ParseFailure(invocation, bytes);
    }

    static async Task<string> RequireOwnerAsync(BacktestingWorkerInvocation invocation, BacktestingWorkerOwnership owner,
        string directory, CancellationToken token)
    {
        var bytes = await BacktestingControlEvidence.ReadAsync(Path.Combine(directory, "invocation.json"), token).ConfigureAwait(false);
        var hash = BacktestingControlEvidence.Hash(bytes);
        if (owner.Version != 1 || owner.RunId != invocation.Run.Id.Value || owner.Generation != invocation.Run.Generation
            || owner.TargetRegistrySha256 != invocation.Run.TargetRegistrySha256 || owner.InvocationSha256 != hash
            || owner.Controller != invocation.Controller || owner.StackOwnerToken != invocation.StackOwnerToken
            || owner.Worker == owner.Controller || owner.Worker.ProcessId <= 0)
            throw new InvalidDataException("BACKTEST.WORKER.FAILURE_OWNER_FENCED");
        // Hash the exact invocation, then verify the supplied object cannot substitute another attempt.
        var original = JsonSerializer.Deserialize<BacktestingWorkerInvocation>(bytes)
            ?? throw new InvalidDataException("BACKTEST.WORKER.FAILURE_INVOCATION_FENCED");
        if (original.Run.Id != invocation.Run.Id || original.Run.Generation != invocation.Run.Generation
            || original.Run.RequestSha256 != invocation.Run.RequestSha256 || original.Run.TargetRegistrySha256 != invocation.Run.TargetRegistrySha256
            || original.Run.OperationId != invocation.Run.OperationId || original.Controller != invocation.Controller
            || original.StackOwnerToken != invocation.StackOwnerToken || original.MutableDirectory != invocation.MutableDirectory)
            throw new InvalidDataException("BACKTEST.WORKER.FAILURE_INVOCATION_FENCED");
        return hash;
    }

    static void RequireExit(byte[] bytes, BacktestingWorkerOwnership owner)
    {
        using var document = JsonDocument.Parse(bytes);
        var proof = document.RootElement;
        var current = proof.GetProperty("RunId").GetGuid() == owner.RunId
            && proof.GetProperty("Generation").GetInt64() == owner.Generation
            && proof.GetProperty("TargetSha256").GetString() == owner.TargetRegistrySha256;
        var predecessor = proof.GetProperty("RetiringRuns").EnumerateArray().Any(run => run.GetProperty("RunId").GetGuid() == owner.RunId
            && run.GetProperty("Generation").GetInt64() == owner.Generation && run.GetProperty("TargetSha256").GetString() == owner.TargetRegistrySha256);
        if (proof.GetProperty("Version").GetInt32() != 1 || proof.GetProperty("Scope").GetString() != "BacktestingWorkers"
            || !(current || predecessor) || !proof.GetProperty("TradingWorkers").Deserialize<StackProcessIdentity[]>()!.Contains(owner.Worker))
            throw new InvalidDataException("BACKTEST.WORKER.FAILURE_EXIT_PROOF_FENCED");
    }
}
