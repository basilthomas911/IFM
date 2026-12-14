using System.Text.Json;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Control;

public sealed record BacktestingWorkerEndpoint(Guid RunId, long Generation, string BaseUrl, string CapabilityFile);
public sealed record BacktestingCompletionUnavailable(string Code, string OriginalReceiptPath, string RejectionEvidencePath,
    string RejectionSha256);
public sealed record BacktestingFailureUnavailable(string Code, string OriginalReceiptPath, string RetainedReceiptPath);
public sealed record BacktestingRunOutput(BacktestingRunReceipt Run, BacktestingStartInput EffectiveInput,
    JsonElement EffectiveSettings, BacktestingWorkerReadiness? Readiness, BacktestingWorkerCompletion? Completion,
    BacktestingWorkerEndpoint? Worker, JsonElement? Results = null, BacktestingWorkerFailure? Failure = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    BacktestingCompletionUnavailable? CompletionUnavailable = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    BacktestingFailureUnavailable? FailureUnavailable = null);

/// <summary>Read-only current-generation output. Missing worker discovery remains
/// absent; reconnect never starts or resumes a run.</summary>
public sealed class BacktestingControlOutput(BacktestingFrozenInputPreparation inputs, BacktestingProcessRunEffects effects,
    BacktestingHostOptions options)
{
    public Task<JsonElement?> ReadChartsAsync(BacktestingRun run, DateOnly? date, string? after, int limit, CancellationToken token)
        => BacktestingRetainedCharts.ReadAsync(run, Path.Combine(options.StateRoot, "control", "workers", run.Id.Value.ToString("N")), date, after, limit, token);
    readonly IStackProcessInspector inspector = new StackProcessInspector();
    public async Task<BacktestingWorkerEndpoint?> GetEndpointAsync(BacktestingRun run, CancellationToken token)
    {
        var path = Path.Combine(options.StateRoot, "control", "workers", run.Id.Value.ToString("N"), "invocation.json");
        if (!File.Exists(path)) return null;
        var invocation = await effects.ReadInvocationAsync(run, token).ConfigureAwait(false);
        if (!File.Exists(invocation.ReadinessReceiptPath)) return null;
        var ready = await BacktestingControlEvidence.ReadAsync<BacktestingWorkerReadiness>(invocation.ReadinessReceiptPath, token).ConfigureAwait(false);
        if (ready.RunId != run.Id.Value || ready.Generation != run.Generation || ready.TargetRegistrySha256 != run.TargetRegistrySha256)
            throw new InvalidDataException("BACKTEST.OUTPUT.READINESS_FENCED");
        if (inspector.Inspect(ready.Worker) != ProcessIdentityStatus.Live || ready.RunApiBaseUrl is not { } url || ready.RunApiCapabilityFile is not { } capability) return null;
        await BacktestingOwnedWorkerProcess.ReadinessAsync(invocation, token).ConfigureAwait(false);
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "http" || !uri.IsLoopback
            || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0 || uri.AbsolutePath != "/")
            throw new InvalidDataException("BACKTEST.OUTPUT.ENDPOINT_NOT_LOOPBACK");
        BacktestingControlEvidence.RequireWithin(capability, invocation.MutableDirectory);
        return File.Exists(capability) ? new(run.Id.Value, run.Generation, url, capability) : null;
    }
    public async Task<BacktestingRunOutput> ReadAsync(BacktestingRun run, CancellationToken token)
    {
        var frozen = await inputs.ReadForRunAsync(run, token).ConfigureAwait(false);
        var local = await inputs.ResolveLocalAsync(run, token).ConfigureAwait(false);
        using var preset = JsonDocument.Parse(await BacktestingControlEvidence.ReadAsync(local.StrategyPresetPath, token).ConfigureAwait(false));
        BacktestingWorkerReadiness? ready = null; BacktestingWorkerCompletion? complete = null; BacktestingWorkerEndpoint? endpoint = null;
        JsonElement? results = null;
        BacktestingWorkerFailure? failure = null;
        BacktestingFailureUnavailable? failureUnavailable = null;
        var unavailable = await ReadCompletionUnavailableAsync(run, token).ConfigureAwait(false);
        var invocationPath = Path.Combine(options.StateRoot, "control", "workers", run.Id.Value.ToString("N"), "invocation.json");
        if (File.Exists(invocationPath))
        {
            var invocation = await effects.ReadInvocationAsync(run, token).ConfigureAwait(false);
            try { failure = await BacktestingRetainedWorkerFailure.ReadAsync(invocation, Path.GetDirectoryName(invocationPath)!, token).ConfigureAwait(false); }
            catch (Exception error) when (error is InvalidDataException or JsonException or IOException or UnauthorizedAccessException
                or KeyNotFoundException or FormatException or InvalidOperationException or ArgumentException)
            {
                var code = error.Message.StartsWith("BACKTEST.", StringComparison.Ordinal) && error.Message.Length <= 128
                    ? error.Message : "BACKTEST.WORKER.RETAINED_FAILURE_UNREADABLE";
                failureUnavailable = new(code, BacktestingOwnedWorkerProcess.FailurePath(invocation),
                    Path.Combine(Path.GetDirectoryName(invocationPath)!, "worker-failure.retained.json"));
            }
            if (File.Exists(invocation.ReadinessReceiptPath))
            {
                ready = await BacktestingControlEvidence.ReadAsync<BacktestingWorkerReadiness>(invocation.ReadinessReceiptPath, token).ConfigureAwait(false);
                if (ready.RunId != run.Id.Value || ready.Generation != run.Generation || ready.TargetRegistrySha256 != run.TargetRegistrySha256)
                    throw new InvalidDataException("BACKTEST.OUTPUT.READINESS_FENCED");
                endpoint = await GetEndpointAsync(run, token).ConfigureAwait(false);
            }
            if (unavailable is null && File.Exists(invocation.CompletionReceiptPath))
            {
                complete = await BacktestingControlEvidence.ReadAsync<BacktestingWorkerCompletion>(invocation.CompletionReceiptPath, token).ConfigureAwait(false);
                if (complete.RunId != run.Id.Value || complete.Generation != run.Generation || complete.TargetRegistrySha256 != run.TargetRegistrySha256
                    || complete.RequestSha256 != run.RequestSha256)
                    throw new InvalidDataException("BACKTEST.OUTPUT.COMPLETION_FENCED");
                BacktestingControlEvidence.RequireWithin(complete.EvidencePath, invocation.MutableDirectory);
                var reportPath = complete.EvidencePath;
                if (!File.Exists(reportPath))
                {
                    var replay = BacktestingRunEffect.Create(run, "Replaying");
                    reportPath = Path.Combine(options.StateRoot, "control", "effects", run.Id.Value.ToString("N"), replay.OperationId.ToString("N") + ".financial-evidence.json");
                }
                if (File.Exists(reportPath))
                {
                    var bytes = await BacktestingControlEvidence.ReadAsync(reportPath, token, 4 * 1024 * 1024).ConfigureAwait(false);
                    if (BacktestingControlEvidence.Hash(bytes) != complete.EvidenceSha256) throw new InvalidDataException("BACKTEST.OUTPUT.RESULTS_CHANGED");
                    using var report = JsonDocument.Parse(bytes); results = report.RootElement.Clone();
                }
            }
        }
        return new(BacktestingRunReceipt.From(run)!, frozen.Input, preset.RootElement.Clone(), ready, complete, endpoint, results, failure, unavailable, failureUnavailable);
    }

    async Task<BacktestingCompletionUnavailable?> ReadCompletionUnavailableAsync(BacktestingRun run, CancellationToken token)
    {
        if (run.Stage != BacktestingRunStage.Failed || run.LastCommandId == Guid.Empty) return null;
        var prefix = Path.Combine(options.StateRoot, "control", "effects", run.Id.Value.ToString("N"), run.LastCommandId.ToString("N"));
        var path = prefix + ".completion-rejection.json";
        if (!File.Exists(path)) return null;
        var bytes = await BacktestingControlEvidence.ReadAsync(path, token).ConfigureAwait(false);
        if (!run.Detail.Contains("CompletionRejectionSha256=" + BacktestingControlEvidence.Hash(bytes), StringComparison.Ordinal))
            throw new InvalidDataException("BACKTEST.OUTPUT.COMPLETION_REJECTION_FENCED");
        using var document = JsonDocument.Parse(bytes); var value = document.RootElement;
        if (value.GetProperty("Version").GetInt32() != 1 || value.GetProperty("RunId").GetGuid() != run.Id.Value
            || value.GetProperty("Generation").GetInt64() != run.Generation || value.GetProperty("OperationId").GetGuid() != run.LastCommandId
            || value.GetProperty("RequestSha256").GetString() != run.RequestSha256
            || value.GetProperty("TargetRegistrySha256").GetString() != run.TargetRegistrySha256
            || value.GetProperty("QuiescenceEvidenceSha256").GetString() != run.EvidenceSha256
            || BacktestingControlEvidence.Hash(await BacktestingControlEvidence.ReadAsync(prefix + ".evidence.json", token).ConfigureAwait(false)) != run.EvidenceSha256)
            throw new InvalidDataException("BACKTEST.OUTPUT.COMPLETION_REJECTION_FENCED");
        var rejectedRun = value.GetProperty("RejectedWorkerRunId").GetGuid();
        var rejectedGeneration = value.GetProperty("RejectedWorkerGeneration").GetInt64();
        var rejectedTarget = value.GetProperty("RejectedWorkerTargetRegistrySha256").GetString();
        if (rejectedRun == run.Id.Value
                ? rejectedGeneration != run.Generation || rejectedTarget != run.TargetRegistrySha256
                : rejectedRun != run.PreviousRunId || rejectedTarget != run.PreviousTargetSha256 || rejectedGeneration <= 0)
            throw new InvalidDataException("BACKTEST.OUTPUT.COMPLETION_REJECTION_FENCED");
        var expected = Path.Combine(options.StateRoot, "control", "workers", rejectedRun.ToString("N"), "completed.json");
        var original = value.GetProperty("CompletionReceiptPath").GetString();
        if (original is null || !Path.IsPathFullyQualified(original) || !string.Equals(Path.GetFullPath(original), Path.GetFullPath(expected),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
            || value.GetProperty("Reason").GetString() is not { Length: > 0 and <= 128 } reason
            || !reason.StartsWith("BACKTEST.", StringComparison.Ordinal))
            throw new InvalidDataException("BACKTEST.OUTPUT.COMPLETION_REJECTION_FENCED");
        // Preserve the original invalid bytes. This bounded rejection metadata
        // authorizes neither financial output nor a validated completion/archive.
        return new(reason, original, path, BacktestingControlEvidence.Hash(bytes));
    }
}
