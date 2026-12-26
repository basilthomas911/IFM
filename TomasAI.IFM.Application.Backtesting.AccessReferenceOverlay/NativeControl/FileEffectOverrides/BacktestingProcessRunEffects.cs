using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Reset;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Control;

/// <summary>Concrete orchestration of dedicated reset resources and owned run
/// processes. Every completion is an immutable receipt outside mutable run stores;
/// only the control actor may advance its committed lifecycle.</summary>
public sealed class BacktestingProcessRunEffects(BacktestingFrozenInputPreparation inputs, BacktestingGenerationReset reset,
    IBacktestingWorkerProcess workers, BacktestingHostOptions options, StackSessionLease lease) : IBacktestingRunEffects
{
    public async Task<BacktestingRunEffectReceipt> QuiesceAsync(BacktestingRunEffect effect, CancellationToken token)
    {
        lease.AssertOwned(); await inputs.ReadForRunAsync(effect.Run, token).ConfigureAwait(false);
        var owners = new List<BacktestingWorkerOwnership>();
        await AddOwnerAsync(effect.Run.Id.Value, effect.Run.Generation, effect.Run.TargetRegistrySha256, owners, token).ConfigureAwait(false);
        object[] retiring = [];
        if (effect.Run.PreviousRunId is { } previous)
        {
            using var manifest = JsonDocument.Parse(await BacktestingControlEvidence.ReadAsync(inputs.ManifestPath(effect.Run.Id.Value), token).ConfigureAwait(false));
            var before = manifest.RootElement.GetProperty("PreviousRun");
            var generation = before.GetProperty("Generation").GetInt64();
            if (before.GetProperty("RunId").GetGuid() != previous || before.GetProperty("TargetSha256").GetString() != effect.Run.PreviousTargetSha256)
                throw new InvalidDataException("BACKTEST.EFFECT.PREDECESSOR_FENCED");
            await AddOwnerAsync(previous, generation, effect.Run.PreviousTargetSha256, owners, token).ConfigureAwait(false);
            retiring = [new { RunId = previous, Generation = generation, TargetSha256 = effect.Run.PreviousTargetSha256 }];
        }
        var stopped = await workers.QuiesceAsync(owners, effect.OperationId, token).ConfigureAwait(false);
        if (stopped.Count != owners.Count || !stopped.SequenceEqual(owners.Select(owner => owner.Worker)))
            throw new InvalidDataException("BACKTEST.EFFECT.WORKER_QUIESCENCE_INCOMPLETE");
        var proof = JsonSerializer.SerializeToUtf8Bytes(new { Version = 1, RunId = effect.Run.Id.Value,
            effect.Run.Generation, TargetSha256 = effect.Run.TargetRegistrySha256,
            TradingWorkers = stopped, Scope = "BacktestingWorkers", RetiringRuns = retiring });
        // Only Accepted creates the reset authority consumed by the resource
        // adapter. Later Stop/recovery evidence never rewrites that authority.
        if (effect.Run.Stage == BacktestingRunStage.Accepted && effect.Step == BacktestingRunStage.Accepted.ToString())
            await BacktestingControlEvidence.WriteOrVerifyAsync(Path.ChangeExtension(inputs.ManifestPath(effect.Run.Id.Value), ".quiescence.json"), proof, token).ConfigureAwait(false);
        var quiescence = await RetainAsync(effect, proof, "Every recorded current/predecessor worker is proven exited; no replay was resumed.", token).ConfigureAwait(false);
        // Writer exit is independent of a worker's untrusted terminal protocol.
        // Retain that real exit proof first; a rejected completion can then fail
        // this run without making the surviving controller fault or inventing drain.
        foreach (var owner in owners)
        {
            try
            {
                var invocation = await BacktestingControlEvidence.ReadAsync<BacktestingWorkerInvocation>(InvocationPath(owner.RunId), token).ConfigureAwait(false);
                await BacktestingRetainedWorkerFailure.RetainAsync(invocation, owner, WorkerDirectory(owner.RunId), proof, token).ConfigureAwait(false);
                if (owner.RunId != effect.Run.Id.Value && await ReuseFailedPredecessorRejectionAsync(owner, token).ConfigureAwait(false)) continue;
                await RetainQuiescedCompletionAsync(owner, token).ConfigureAwait(false);
            }
            catch (Exception error) when (error is InvalidDataException or JsonException or IOException or UnauthorizedAccessException
                or KeyNotFoundException or FormatException or InvalidOperationException or ArgumentException)
            {
                var reason = error is JsonException ? "BACKTEST.WORKER.COMPLETION_INVALID_JSON"
                    : error.Message.StartsWith("BACKTEST.", StringComparison.Ordinal) && error.Message.Length <= 128
                        ? error.Message : "BACKTEST.WORKER.COMPLETION_UNREADABLE";
                var original = Path.Combine(WorkerDirectory(owner.RunId), "completed.json");
                var originalIdentity = await RejectedReceiptIdentityAsync(original, token).ConfigureAwait(false);
                var rejection = JsonSerializer.SerializeToUtf8Bytes(new { Version = 1, RunId = effect.Run.Id.Value, effect.Run.Generation,
                    effect.Run.RequestSha256, effect.Run.TargetRegistrySha256, effect.OperationId,
                    RejectedWorkerRunId = owner.RunId, RejectedWorkerGeneration = owner.Generation,
                    RejectedWorkerTargetRegistrySha256 = owner.TargetRegistrySha256,
                    owner.InvocationSha256, CompletionReceiptPath = original,
                    CompletionPresent = originalIdentity.Present, OriginalReceiptBytes = originalIdentity.Bytes,
                    OriginalReceiptSha256 = originalIdentity.Sha256, Reason = reason, QuiescenceEvidenceSha256 = quiescence.EvidenceSha256,
                    QuiescenceReceiptSha256 = BacktestingControlEvidence.Hash(JsonSerializer.SerializeToUtf8Bytes(quiescence)) });
                await BacktestingControlEvidence.WriteOrVerifyAsync(EffectPath(effect, "completion-rejection.json"), rejection, token).ConfigureAwait(false);
                throw new BacktestingCompletionRejection(quiescence, reason, BacktestingControlEvidence.Hash(rejection), error);
            }
        }
        return quiescence;
    }

    static async Task<(bool Present, long? Bytes, string? Sha256)> RejectedReceiptIdentityAsync(string path, CancellationToken token)
    {
        try
        {
            await using var file = TomasAI.IFM.Application.Backtesting.CaseAccess.NormalFileEffects.OpenStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
            // Forensic hashing is not receipt parsing. Preserve the 64KiB parser
            // cap; bound hashing too. An unhashable original cannot release a successor.
            if (file.Length > 16 * 1024 * 1024) return (true, file.Length, null);
            return (true, file.Length, Convert.ToHexStringLower(await SHA256.HashDataAsync(file, token).ConfigureAwait(false)));
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return (false, null, null); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return (true, null, null); }
    }

    async Task<bool> ReuseFailedPredecessorRejectionAsync(BacktestingWorkerOwnership owner, CancellationToken token)
    {
        var directory = Path.Combine(options.StateRoot, "control", "effects", owner.RunId.ToString("N"));
        if (!Directory.Exists(directory) || !Directory.EnumerateFiles(directory, "*.completion-rejection.json").Any()) return false;
        BacktestingRun failed;
        try { failed = await inputs.ReadCommittedRunAsync(owner.RunId, token).ConfigureAwait(false); }
        catch (BacktestingControlFailure error) when (error.Status == 404)
        { throw new InvalidDataException("BACKTEST.EFFECT.PREDECESSOR_FAILURE_AUTHORITY_MISSING", error); }
        if (failed.Stage != BacktestingRunStage.Failed) return false;
        if (failed.Id.Value != owner.RunId || failed.Generation != owner.Generation || failed.TargetRegistrySha256 != owner.TargetRegistrySha256
            || failed.LastCommandId == Guid.Empty)
            throw new InvalidDataException("BACKTEST.EFFECT.PREDECESSOR_FAILURE_AUTHORITY_FENCED");
        var prefix = Path.Combine(options.StateRoot, "control", "effects", failed.Id.Value.ToString("N"), failed.LastCommandId.ToString("N"));
        var path = prefix + ".completion-rejection.json";
        if (!File.Exists(path)) return false; // Ordinary failed completion still uses its normal strict reader.
        await inputs.ReadForRunAsync(failed, token).ConfigureAwait(false);
        var invocationBytes = await BacktestingControlEvidence.ReadAsync(InvocationPath(owner.RunId), token).ConfigureAwait(false);
        var invocation = JsonSerializer.Deserialize<BacktestingWorkerInvocation>(invocationBytes)
            ?? throw new InvalidDataException("BACKTEST.EFFECT.PREDECESSOR_FAILURE_AUTHORITY_FENCED");
        if (BacktestingControlEvidence.Hash(invocationBytes) != owner.InvocationSha256 || invocation.Run.Id != failed.Id
            || invocation.Run.Generation != failed.Generation || invocation.Run.RequestSha256 != failed.RequestSha256
            || invocation.Run.TargetRegistrySha256 != failed.TargetRegistrySha256 || invocation.Run.OperationId != failed.OperationId
            || owner.Controller != invocation.Controller || owner.StackOwnerToken != invocation.StackOwnerToken)
            throw new InvalidDataException("BACKTEST.EFFECT.PREDECESSOR_FAILURE_AUTHORITY_FENCED");
        var rejectionBytes = await BacktestingControlEvidence.ReadAsync(path, token).ConfigureAwait(false);
        if (!failed.Detail.Contains("CompletionRejectionSha256=" + BacktestingControlEvidence.Hash(rejectionBytes), StringComparison.Ordinal))
            throw new InvalidDataException("BACKTEST.EFFECT.PREDECESSOR_FAILURE_AUTHORITY_FENCED");
        using var rejection = JsonDocument.Parse(rejectionBytes);
        var value = rejection.RootElement;
        var original = Path.Combine(WorkerDirectory(owner.RunId), "completed.json");
        if (value.GetProperty("Version").GetInt32() != 1 || value.GetProperty("RunId").GetGuid() != failed.Id.Value
            || value.GetProperty("Generation").GetInt64() != failed.Generation || value.GetProperty("OperationId").GetGuid() != failed.LastCommandId
            || value.GetProperty("RequestSha256").GetString() != failed.RequestSha256 || value.GetProperty("TargetRegistrySha256").GetString() != failed.TargetRegistrySha256
            || value.GetProperty("RejectedWorkerRunId").GetGuid() != owner.RunId || value.GetProperty("RejectedWorkerGeneration").GetInt64() != owner.Generation
            || value.GetProperty("RejectedWorkerTargetRegistrySha256").GetString() != owner.TargetRegistrySha256
            || value.GetProperty("InvocationSha256").GetString() != owner.InvocationSha256 || value.GetProperty("CompletionReceiptPath").GetString() != original
            || value.GetProperty("QuiescenceEvidenceSha256").GetString() != failed.EvidenceSha256
            || BacktestingControlEvidence.Hash(await BacktestingControlEvidence.ReadAsync(prefix + ".receipt.json", token).ConfigureAwait(false))
                != value.GetProperty("QuiescenceReceiptSha256").GetString()
            || BacktestingControlEvidence.Hash(await BacktestingControlEvidence.ReadAsync(prefix + ".evidence.json", token).ConfigureAwait(false)) != failed.EvidenceSha256)
            throw new InvalidDataException("BACKTEST.EFFECT.PREDECESSOR_FAILURE_AUTHORITY_FENCED");
        using var proof = JsonDocument.Parse(await BacktestingControlEvidence.ReadAsync(prefix + ".evidence.json", token).ConfigureAwait(false));
        if (proof.RootElement.GetProperty("RunId").GetGuid() != failed.Id.Value || proof.RootElement.GetProperty("Generation").GetInt64() != failed.Generation
            || proof.RootElement.GetProperty("TargetSha256").GetString() != failed.TargetRegistrySha256
            || !proof.RootElement.GetProperty("TradingWorkers").Deserialize<StackProcessIdentity[]>()!.Contains(owner.Worker))
            throw new InvalidDataException("BACKTEST.EFFECT.PREDECESSOR_FAILURE_AUTHORITY_FENCED");
        if (value.GetProperty("CompletionPresent").GetBoolean())
        {
            var identity = await RejectedReceiptIdentityAsync(original, token).ConfigureAwait(false);
            if (identity.Bytes is null || identity.Sha256 is null || identity.Bytes != value.GetProperty("OriginalReceiptBytes").GetInt64()
                || identity.Sha256 != value.GetProperty("OriginalReceiptSha256").GetString())
                throw new InvalidDataException("BACKTEST.EFFECT.PREDECESSOR_REJECTED_RECEIPT_CHANGED");
        }
        else if (File.Exists(original) || value.GetProperty("OriginalReceiptBytes").ValueKind != JsonValueKind.Null
            || value.GetProperty("OriginalReceiptSha256").ValueKind != JsonValueKind.Null)
            throw new InvalidDataException("BACKTEST.EFFECT.PREDECESSOR_REJECTED_RECEIPT_CHANGED");
        return true;
    }

    async Task RetainQuiescedCompletionAsync(BacktestingWorkerOwnership owner, CancellationToken token)
    {
        var path = InvocationPath(owner.RunId);
        var invocation = await BacktestingControlEvidence.ReadAsync<BacktestingWorkerInvocation>(path, token).ConfigureAwait(false);
        var run = invocation.Run;
        if (run.Id.Value != owner.RunId || run.Generation != owner.Generation || run.TargetRegistrySha256 != owner.TargetRegistrySha256
            || BacktestingControlEvidence.Hash(await BacktestingControlEvidence.ReadAsync(path, token).ConfigureAwait(false)) != owner.InvocationSha256)
            throw new InvalidDataException("BACKTEST.EFFECT.COMPLETION_OWNER_FENCED");
        // A preparation-only stop has no completion/archive to manufacture.
        if (!File.Exists(invocation.CompletionReceiptPath))
        {
            if (await BacktestingReplayAdmissionEvidence.ExistsAsync(invocation, token).ConfigureAwait(false))
                throw new InvalidDataException("BACKTEST.WORKER.ADMITTED_REPLAY_COMPLETION_MISSING");
            if (!await BacktestingReplayAdmissionEvidence.IsKnownPreparationOnlyAsync(invocation, token).ConfigureAwait(false))
                throw new InvalidDataException("BACKTEST.WORKER.COMPLETION_MISSING_ADMISSION_UNKNOWN");
            var retained = WorkerDirectory(run.Id.Value);
            if (new[] { "completion-evidence.json", "charts.json", "charts.zip" }.Any(name => File.Exists(Path.Combine(retained, name))))
                throw new InvalidDataException("BACKTEST.EFFECT.COMPLETION_RECEIPT_MISSING");
            return;
        }
        var result = await BacktestingControlEvidence.ReadAsync<BacktestingWorkerCompletion>(invocation.CompletionReceiptPath, token).ConfigureAwait(false);
        if (result.Version != 1 || result.RunId != run.Id.Value || result.Generation != run.Generation
            || result.RequestSha256 != run.RequestSha256 || result.TargetRegistrySha256 != run.TargetRegistrySha256
            || result.OperationId != BacktestingRunEffect.Create(run, BacktestingRunStage.Replaying.ToString()).OperationId
            || result.Outcome is not ("Stopped" or "Completed" or "Failed") || !result.AdmissionStopped || !result.CausalWorkDrained
            || result.Outcome != "Failed" && !result.FinancialReconciled)
            throw new InvalidDataException("BACKTEST.EFFECT.QUIESCED_COMPLETION_UNQUALIFIED");
        BacktestingControlEvidence.RequireWithin(result.EvidencePath, invocation.MutableDirectory);
        var retainedDirectory = WorkerDirectory(run.Id.Value);
        var retainedEvidence = Path.Combine(retainedDirectory, "completion-evidence.json");
        if (!File.Exists(result.EvidencePath))
        {
            // A later generation legitimately retires mutable stores. Reuse only
            // the already retained original bytes and qualified archive; absence
            // of either proof remains a failure, not permission to recreate it.
            var saved = await BacktestingControlEvidence.ReadAsync(retainedEvidence, token, 4 * 1024 * 1024).ConfigureAwait(false);
            if (BacktestingControlEvidence.Hash(saved) != result.EvidenceSha256)
                throw new InvalidDataException("BACKTEST.EFFECT.RECONCILIATION_CHANGED");
            if (result.ChartArchive is { } retainedChart)
            {
                BacktestingControlEvidence.RequireWithin(retainedChart.Path, invocation.MutableDirectory);
                await BacktestingRetainedCharts.RequireRetainedAsync(run, retainedDirectory, retainedChart, token).ConfigureAwait(false);
            }
            if (result.ResultsArchive is { } retainedResults)
                await BacktestingRetainedResults.RequireRetainedAsync(run, invocation.Input, retainedDirectory, retainedResults, token).ConfigureAwait(false);
            return;
        }
        var evidence = await BacktestingControlEvidence.ReadAsync(result.EvidencePath, token, 4 * 1024 * 1024).ConfigureAwait(false);
        if (BacktestingControlEvidence.Hash(evidence) != result.EvidenceSha256)
            throw new InvalidDataException("BACKTEST.EFFECT.RECONCILIATION_CHANGED");
        if (result.ChartArchive is { } chart)
            await BacktestingRetainedCharts.RetainAsync(run, invocation.MutableDirectory, retainedDirectory, chart, token).ConfigureAwait(false);
        if (result.ResultsArchive is { } results)
            await BacktestingRetainedResults.RetainAsync(run, invocation.Input, invocation.MutableDirectory, retainedDirectory, results, token,
                result.Outcome == "Failed" && !result.FinancialReconciled, result.FinancialReconciled).ConfigureAwait(false);
        await BacktestingControlEvidence.WriteOrVerifyAsync(retainedEvidence, evidence, token).ConfigureAwait(false);
    }

    public async Task<BacktestingRunEffectReceipt> ResetAsync(BacktestingRunEffect effect, CancellationToken token)
    {
        lease.AssertOwned(); await inputs.ReadForRunAsync(effect.Run, token).ConfigureAwait(false);
        return await reset.ResetAsync(effect, inputs.ManifestPath(effect.Run.Id.Value),
            effect.Run.PreviousRunId is { } previous ? inputs.ManifestPath(previous) : null,
            EffectPath(effect, "receipt.json"), token).ConfigureAwait(false);
    }

    public async Task<BacktestingRunEffectReceipt> PrepareAsync(BacktestingRunEffect effect, CancellationToken token)
    {
        if (effect.Run.Stage != BacktestingRunStage.Reset || effect.Step != BacktestingRunStage.Reset.ToString())
            throw new InvalidOperationException("BACKTEST.EFFECT.PREPARATION_STAGE_REQUIRED");
        var invocation = await InvocationAsync(effect.Run, token).ConfigureAwait(false);
        await PrepareRuntimeMetadataAsync(invocation, token).ConfigureAwait(false);
        var ready = await workers.PrepareAsync(invocation, InvocationPath(effect.Run.Id.Value), token).ConfigureAwait(false);
        if (ready.Version != 1 || ready.RunId != effect.Run.Id.Value || ready.Generation != effect.Run.Generation
            || ready.RequestSha256 != effect.Run.RequestSha256 || ready.TargetRegistrySha256 != effect.Run.TargetRegistrySha256
            || ready.ApplicationState != "Running" || !ready.FeedsAndSeedsReady || !ready.CapitalReady || !ready.ReplayAdmissionClosed)
            throw new InvalidDataException("BACKTEST.EFFECT.PREPARATION_UNQUALIFIED");
        BacktestingControlEvidence.RequireWithin(ready.EvidencePath, invocation.MutableDirectory);
        if (BacktestingControlEvidence.Hash(await BacktestingControlEvidence.ReadAsync(ready.EvidencePath, token, 4 * 1024 * 1024).ConfigureAwait(false)) != ready.EvidenceSha256)
            throw new InvalidDataException("BACKTEST.EFFECT.READINESS_EVIDENCE_CHANGED");
        var proof = JsonSerializer.SerializeToUtf8Bytes(ready);
        return await RetainAsync(effect, proof, "Actual isolated worker startup is Running; required feeds, indicator seeds and explicit opening capital are qualified; replay admission remains closed.", token).ConfigureAwait(false);
    }

    public async Task<BacktestingRunEffectReceipt> ReplayAndDrainAsync(BacktestingRunEffect effect, CancellationToken token)
    {
        if (effect.Run.Stage != BacktestingRunStage.Replaying || effect.Step != BacktestingRunStage.Replaying.ToString())
            throw new InvalidOperationException("BACKTEST.EFFECT.REPLAY_ADMISSION_REQUIRED");
        // Reuse the original prepared invocation; its stage is not restamped by
        // a later lifecycle notification or a controller restart.
        var invocation = await ReadInvocationAsync(effect.Run, token).ConfigureAwait(false);
        var result = await workers.ReplayAsync(invocation, effect.OperationId, token).ConfigureAwait(false);
        if (result.Outcome != "Completed" || !result.AdmissionStopped || !result.CausalWorkDrained || !result.FinancialReconciled
            || result.RunId != effect.Run.Id.Value || result.Generation != effect.Run.Generation || result.OperationId != effect.OperationId
            || result.TargetRegistrySha256 != effect.Run.TargetRegistrySha256 || result.RequestSha256 != effect.Run.RequestSha256)
            throw new InvalidDataException("BACKTEST.EFFECT.COMPLETION_UNQUALIFIED");
        // Keep the actual report across the next deliberate run reset.
        BacktestingControlEvidence.RequireWithin(result.EvidencePath, invocation.MutableDirectory);
        var report = await BacktestingControlEvidence.ReadAsync(result.EvidencePath, token, 4 * 1024 * 1024).ConfigureAwait(false);
        if (BacktestingControlEvidence.Hash(report) != result.EvidenceSha256) throw new InvalidDataException("BACKTEST.EFFECT.RECONCILIATION_CHANGED");
        await BacktestingControlEvidence.WriteOrVerifyAsync(EffectPath(effect, "financial-evidence.json"), report, token).ConfigureAwait(false);
        if (result.ChartArchive is { } chart)
            await BacktestingRetainedCharts.RetainAsync(effect.Run, invocation.MutableDirectory, WorkerDirectory(effect.Run.Id.Value), chart, token).ConfigureAwait(false);
        if (result.ResultsArchive is { } results)
            await BacktestingRetainedResults.RetainAsync(effect.Run, invocation.Input, invocation.MutableDirectory, WorkerDirectory(effect.Run.Id.Value), results, token,
                result.Outcome == "Failed" && !result.FinancialReconciled, result.FinancialReconciled).ConfigureAwait(false);
        return await RetainAsync(effect, JsonSerializer.SerializeToUtf8Bytes(result), "Historical source admission stopped, causal work drained and actual financial reconciliation qualified. " + result.Detail, token).ConfigureAwait(false);
    }

    public async Task<BacktestingWorkerInvocation> ReadInvocationAsync(BacktestingRun run, CancellationToken token)
    {
        var invocation = await BacktestingControlEvidence.ReadAsync<BacktestingWorkerInvocation>(InvocationPath(run.Id.Value), token).ConfigureAwait(false);
        if (invocation.Run.Id != run.Id || invocation.Run.Generation != run.Generation || invocation.Run.TargetRegistrySha256 != run.TargetRegistrySha256
            || invocation.Run.RequestSha256 != run.RequestSha256 || invocation.Run.OperationId != run.OperationId)
            throw new InvalidDataException("BACKTEST.EFFECT.INVOCATION_CHANGED");
        return invocation;
    }
    async Task<BacktestingWorkerInvocation> InvocationAsync(BacktestingRun run, CancellationToken token)
    {
        var path = InvocationPath(run.Id.Value);
        if (File.Exists(path)) return await ReadInvocationAsync(run, token).ConfigureAwait(false);
        var frozen = await inputs.ReadForRunAsync(run, token).ConfigureAwait(false);
        var source = await inputs.ResolveLocalAsync(run, token).ConfigureAwait(false);
        var targets = new BacktestingRunTargets(new ReplayGeneration(run.Id.Value, run.Generation), run.InfrastructureInstance, options.StateRoot);
        using var controller = Process.GetCurrentProcess();
        return new(1, run, frozen.Input, inputs.FrozenOperationPath(run.OperationId), source.SourceManifestPath, source.StrategyPresetPath,
            inputs.ManifestPath(run.Id.Value), Path.Combine(Path.GetDirectoryName(options.CredentialsPath)!, "runtime", Path.GetFileName(targets.MutableDirectory) + ".json"),
            targets.MutableDirectory, Path.Combine(WorkerDirectory(run.Id.Value), "ready.json"), Path.Combine(WorkerDirectory(run.Id.Value), "completed.json"),
            lease.Token, StackProcessIdentity.Capture(controller), StackSessionLease.ReceiptPath(options.Workspace, options.OwnershipDirectory));
    }
    async Task PrepareRuntimeMetadataAsync(BacktestingWorkerInvocation invocation, CancellationToken token)
    {
        var generation = Path.Combine(Path.GetDirectoryName(options.CredentialsPath)!, "generations", Path.GetFileName(invocation.MutableDirectory) + ".json");
        using var metadata = JsonDocument.Parse(await BacktestingControlEvidence.ReadAsync(generation, token).ConfigureAwait(false));
        var root = metadata.RootElement;
        using var marker = JsonDocument.Parse(root.GetProperty("Owner").GetString()!);
        var owner = marker.RootElement;
        if (root.GetProperty("State").GetString() != "Prepared" || owner.GetProperty("RunId").GetGuid() != invocation.Run.Id.Value
            || owner.GetProperty("Generation").GetInt64() != invocation.Run.Generation
            || owner.GetProperty("Instance").GetString() != invocation.Run.InfrastructureInstance
            || owner.GetProperty("TargetSha256").GetString() != invocation.Run.TargetRegistrySha256)
            throw new InvalidDataException("BACKTEST.EFFECT.GENERATION_METADATA_FENCED");
        var runtimeSecrets = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in new[] { "pg", "scylla", "nats" })
        {
            var secret = root.GetProperty("Secrets").GetProperty(key).GetString();
            if (secret is not { Length: 64 } || !secret.All(char.IsAsciiHexDigitLower)) throw new InvalidDataException("BACKTEST.EFFECT.RUNTIME_CREDENTIAL_INVALID");
            runtimeSecrets.Add(key, secret);
        }
        // This inherits the protected infrastructure-secret directory ACL. A
        // run child receives no reset/admin principal or reset bus password.
        await BacktestingControlEvidence.WriteOrVerifyAsync(invocation.GenerationMetadataPath,
            JsonSerializer.SerializeToUtf8Bytes(new { Owner = root.GetProperty("Owner").GetString(), State = "Prepared", Secrets = runtimeSecrets }), token).ConfigureAwait(false);
    }
    async Task AddOwnerAsync(Guid run, long generation, string target, List<BacktestingWorkerOwnership> owners, CancellationToken token)
    {
        var path = Path.Combine(WorkerDirectory(run), "ready.json.ownership.json");
        if (!File.Exists(path)) return;
        var owner = await BacktestingControlEvidence.ReadAsync<BacktestingWorkerOwnership>(path, token).ConfigureAwait(false);
        if (owner.Version != 1 || owner.RunId != run || owner.Generation != generation || owner.TargetRegistrySha256 != target)
            throw new InvalidDataException("BACKTEST.EFFECT.WORKER_OWNERSHIP_CHANGED");
        if (BacktestingControlEvidence.Hash(await BacktestingControlEvidence.ReadAsync(InvocationPath(run), token).ConfigureAwait(false)) != owner.InvocationSha256)
            throw new InvalidDataException("BACKTEST.EFFECT.WORKER_INVOCATION_CHANGED");
        owners.Add(owner);
    }
    async Task<BacktestingRunEffectReceipt> RetainAsync(BacktestingRunEffect effect, byte[] proof, string detail, CancellationToken token)
    {
        var receipt = new BacktestingRunEffectReceipt(effect.Run.Id.Value, effect.Run.Generation, effect.OperationId,
            effect.Run.TargetRegistrySha256, BacktestingControlEvidence.Hash(proof), detail[..Math.Min(detail.Length, 4096)]);
        await BacktestingControlEvidence.WriteOrVerifyAsync(EffectPath(effect, "evidence.json"), proof, token).ConfigureAwait(false);
        await BacktestingControlEvidence.WriteOrVerifyAsync(EffectPath(effect, "receipt.json"), JsonSerializer.SerializeToUtf8Bytes(receipt), token).ConfigureAwait(false);
        return receipt;
    }
    string WorkerDirectory(Guid run) => Path.Combine(options.StateRoot, "control", "workers", run.ToString("N"));
    string InvocationPath(Guid run) => Path.Combine(WorkerDirectory(run), "invocation.json");
    string EffectPath(BacktestingRunEffect effect, string suffix) => Path.Combine(options.StateRoot, "control", "effects", effect.Run.Id.Value.ToString("N"), effect.OperationId.ToString("N") + "." + suffix);
}
