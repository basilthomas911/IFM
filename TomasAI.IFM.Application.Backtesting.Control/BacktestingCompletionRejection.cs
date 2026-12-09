using System.Text.Json;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Control;

/// <summary>Only process effects can attach a retained, verified writer-exit receipt.
/// This is not a worker completion, financial result, or causal-drain assertion.</summary>
public sealed class BacktestingCompletionRejection : InvalidOperationException
{
    internal BacktestingCompletionRejection(BacktestingRunEffectReceipt quiescence, string reason, string rejectionSha256, Exception inner)
        : base(reason, inner) => (Quiescence, RejectionSha256) = (quiescence, rejectionSha256);
    public BacktestingRunEffectReceipt Quiescence { get; }
    public string RejectionSha256 { get; }
}

/// <summary>Durable transport intent before the first Replay write. A crash between
/// intent and send is ambiguous admission and must never become a successful Stop.</summary>
internal static class BacktestingReplayAdmissionEvidence
{
    sealed record Admission(int Version, Guid RunId, long Generation, string RequestSha256,
        string TargetRegistrySha256, Guid OperationId, string InvocationSha256);
    sealed record Protocol(int Version, Guid RunId, long Generation, string RequestSha256,
        string TargetRegistrySha256, string InvocationSha256);
    static string PathFor(BacktestingWorkerInvocation invocation) =>
        Path.Combine(Path.GetDirectoryName(invocation.CompletionReceiptPath)!, "replay-admission.json");
    static Admission Expected(BacktestingWorkerInvocation invocation, Guid operation) => new(1, invocation.Run.Id.Value,
        invocation.Run.Generation, invocation.Run.RequestSha256, invocation.Run.TargetRegistrySha256, operation,
        BacktestingControlEvidence.Hash(JsonSerializer.SerializeToUtf8Bytes(invocation)));
    static Protocol ExpectedProtocol(BacktestingWorkerInvocation invocation) => new(1, invocation.Run.Id.Value,
        invocation.Run.Generation, invocation.Run.RequestSha256, invocation.Run.TargetRegistrySha256,
        BacktestingControlEvidence.Hash(JsonSerializer.SerializeToUtf8Bytes(invocation)));

    internal static Task RecordProtocolAsync(BacktestingWorkerInvocation invocation, CancellationToken token) =>
        BacktestingControlEvidence.WriteOrVerifyAsync(Path.Combine(Path.GetDirectoryName(PathFor(invocation))!, "replay-transport-protocol.json"),
            JsonSerializer.SerializeToUtf8Bytes(ExpectedProtocol(invocation)), token);

    internal static async Task<bool> IsKnownPreparationOnlyAsync(BacktestingWorkerInvocation invocation, CancellationToken token)
    {
        var path = Path.Combine(Path.GetDirectoryName(PathFor(invocation))!, "replay-transport-protocol.json");
        // Older controllers had no durable replay-intent protocol. Missing both
        // files on such an invocation cannot prove replay was never admitted.
        if (!File.Exists(path)) return false;
        if (await BacktestingControlEvidence.ReadAsync<Protocol>(path, token).ConfigureAwait(false) != ExpectedProtocol(invocation))
            throw new InvalidDataException("BACKTEST.WORKER.REPLAY_PROTOCOL_FENCED");
        return !await ExistsAsync(invocation, token).ConfigureAwait(false);
    }

    internal static async Task RecordAsync(BacktestingWorkerInvocation invocation, Guid operation, CancellationToken token)
    {
        if (operation != BacktestingRunEffect.Create(invocation.Run, BacktestingRunStage.Replaying.ToString()).OperationId)
            throw new InvalidDataException("BACKTEST.WORKER.REPLAY_ADMISSION_FENCED");
        await BacktestingControlEvidence.WriteOrVerifyAsync(PathFor(invocation), JsonSerializer.SerializeToUtf8Bytes(Expected(invocation, operation)), token)
            .ConfigureAwait(false);
    }
    internal static async Task<bool> ExistsAsync(BacktestingWorkerInvocation invocation, CancellationToken token)
    {
        var path = PathFor(invocation);
        if (!File.Exists(path)) return false;
        var actual = await BacktestingControlEvidence.ReadAsync<Admission>(path, token).ConfigureAwait(false);
        if (actual != Expected(invocation, BacktestingRunEffect.Create(invocation.Run, BacktestingRunStage.Replaying.ToString()).OperationId))
            throw new InvalidDataException("BACKTEST.WORKER.REPLAY_ADMISSION_FENCED");
        return true;
    }
}
