using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using System.Diagnostics;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Reset;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Runs before Core DI or opening any run store. Invocation arguments
/// cannot select Development resources or borrow another controller's lease.</summary>
public static class ReplayWorkerInvocationGuard
{
    public static async Task<BacktestingWorkerInvocation> ValidateAsync(string invocationPath, CancellationToken token = default)
    {
        var kernel=(WorkerV2Kernel)(WorkerEpochProtocolScope.Current??throw new InvalidOperationException("WORKER.V2.KERNEL_REQUIRED"));
        var access=CaseAccessComposition.RequireProcessOwner(kernel.Invocation);
        access.RequireCompleteNormalCoverage();
        var result=await ValidatePreparedPayloadAsync(kernel.Invocation,invocationPath,token);
        await kernel.RequireAsync(WorkerEpochEffect.Startup,token);return result;
    }
    public static async Task<BacktestingWorkerInvocation> ValidatePreparedPayloadAsync(WorkerV2Invocation protocol,string invocationPath,CancellationToken token=default)
    {
        WorkerV2Files.VerifyConfiguration(protocol);
        WorkerV2Files.Verify(protocol.NormalInvocation);WorkerV2Files.Verify(protocol.SourceManifest);WorkerV2Files.Verify(protocol.StrategyPreset);
        WorkerV2Files.Verify(protocol.TargetManifest);WorkerV2Files.Verify(protocol.GenerationMetadata);
        RequirePath(invocationPath,protocol.NormalInvocation.Path);
        var invocationBytes = await BacktestingControlEvidence.ReadAsync(invocationPath, token).ConfigureAwait(false);
        WorkerV2Files.RejectDuplicateProperties(invocationBytes);
        var invocation = JsonSerializer.Deserialize<BacktestingWorkerInvocation>(invocationBytes,new JsonSerializerOptions{RespectRequiredConstructorParameters=true})
            ?? throw new InvalidDataException("BACKTEST.WORKER.INVOCATION_INVALID");
        if (invocation.Version != 1 || invocation.Run.Stage != BacktestingRunStage.Reset || invocation.Run.Generation <= 0
            || invocation.StackOwnerToken == Guid.Empty || invocation.Run.OperationId != invocation.Input.OperationId
            || invocation.Run.RequestSha256 != BacktestingInputFingerprint.Compute(invocation.Input))
            throw new InvalidDataException("BACKTEST.WORKER.INVOCATION_FENCED");
        var stateRoot=protocol.RuntimeStateRoot??throw new InvalidDataException("WORKER.V2.STATE_ROOT_REQUIRED");
        if(protocol.RunId!=invocation.Run.Id.Value||protocol.Generation!=invocation.Run.Generation)throw new InvalidDataException("WORKER.V2.NORMAL_IDENTITY_MISMATCH");
        var targets = new BacktestingRunTargets(new ReplayGeneration(invocation.Run.Id.Value, invocation.Run.Generation), invocation.Run.InfrastructureInstance, stateRoot);
        var control = Path.Combine(stateRoot, "control");
        RequirePath(invocation.MutableDirectory, targets.MutableDirectory);
        WorkerV2Files.Within(invocation.MutableDirectory,invocation.ReadinessReceiptPath);
        WorkerV2Files.Within(invocation.MutableDirectory,invocation.CompletionReceiptPath);
        RequirePath(invocation.SourceManifestPath,protocol.SourceManifest.Path);
        RequirePath(invocation.StrategyPresetPath,protocol.StrategyPreset.Path);
        RequirePath(invocation.TargetManifestPath,protocol.TargetManifest.Path);
        RequirePath(invocation.GenerationMetadataPath,protocol.GenerationMetadata.Path);
        var targetBytes = await BacktestingControlEvidence.ReadAsync(invocation.TargetManifestPath, token).ConfigureAwait(false);
        if (BacktestingControlEvidence.Hash(targetBytes) != invocation.Run.TargetRegistrySha256)
            throw new InvalidDataException("BACKTEST.WORKER.TARGET_MANIFEST_CHANGED");
        using (var target = JsonDocument.Parse(targetBytes))
        {
            var actual = target.RootElement.GetProperty("Targets");
            var expected = JsonSerializer.SerializeToElement(targets);
            if (!JsonElement.DeepEquals(actual, expected)) throw new InvalidDataException("BACKTEST.WORKER.TARGETS_NOT_OWNED");
        }
        foreach (var pair in new[] { (invocation.SourceManifestPath, invocation.Input.SourceManifestSha256), (invocation.StrategyPresetPath, invocation.Input.StrategyPresetSha256) })
            if (BacktestingControlEvidence.Hash(await BacktestingControlEvidence.ReadAsync(pair.Item1, token).ConfigureAwait(false)) != pair.Item2)
                throw new InvalidDataException("BACKTEST.WORKER.SOURCE_OR_PRESET_CHANGED");
        await RequireMetadataAsync(invocation, targets, token).ConfigureAwait(false);
        return invocation;
    }
    static async Task RequireMetadataAsync(BacktestingWorkerInvocation invocation, BacktestingRunTargets targets, CancellationToken token)
    {
        if (Path.GetFileName(invocation.GenerationMetadataPath) != Path.GetFileName(targets.MutableDirectory) + ".json")
            throw new InvalidDataException("BACKTEST.WORKER.GENERATION_METADATA_PATH_CHANGED");
        using var metadata = JsonDocument.Parse(await BacktestingControlEvidence.ReadAsync(invocation.GenerationMetadataPath, token).ConfigureAwait(false));
        if (metadata.RootElement.GetProperty("State").GetString() != "Prepared") throw new InvalidDataException("BACKTEST.WORKER.GENERATION_NOT_PREPARED");
        using var marker = JsonDocument.Parse(metadata.RootElement.GetProperty("Owner").GetString()!);
        var owner = marker.RootElement;
        if (owner.GetProperty("Instance").GetString() != targets.InfrastructureInstance || owner.GetProperty("RunId").GetGuid() != targets.Identity.RunId
            || owner.GetProperty("Generation").GetInt64() != targets.Identity.Generation || owner.GetProperty("TargetSha256").GetString() != invocation.Run.TargetRegistrySha256)
            throw new InvalidDataException("BACKTEST.WORKER.GENERATION_OWNER_CHANGED");
        var secrets = metadata.RootElement.GetProperty("Secrets");
        var cqlNotSelected=metadata.RootElement.TryGetProperty("SelectedResources",out var resources)
            &&resources.TryGetProperty("Scylla",out var selection)&&selection.GetString()=="NotSelected.FileReplay";
        if(cqlNotSelected)
        {
            using var preset=JsonDocument.Parse(await BacktestingControlEvidence.ReadAsync(invocation.StrategyPresetPath,token).ConfigureAwait(false));
            var source=await ReplayFrozenSessionSource.ReadAsync(invocation.SourceManifestPath,token).ConfigureAwait(false);
            if(!preset.RootElement.TryGetProperty("WorkloadProfile",out var workload)||workload.GetString()!=TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy.DailyFuturesProfile
                ||source.First is not{ReplayExecutable:not null,MarketArchives.Count:>0})
                throw new InvalidDataException("HARNESS.RESOURCES.CQL_EXCLUSION_REQUIRES_DAILY_FILE_REPLAY");
        }
        var requiredSecrets=cqlNotSelected?new[]{"nats","pg"}:new[]{"nats","pg","scylla"};
        if (!secrets.EnumerateObject().Select(value => value.Name).Order(StringComparer.Ordinal).SequenceEqual(requiredSecrets))
            throw new InvalidDataException("BACKTEST.WORKER.RUNTIME_CREDENTIAL_SCOPE_INVALID");
        foreach (var name in requiredSecrets)
        {
            var secret = secrets.GetProperty(name).GetString();
            if (secret is not { Length: 64 } || !secret.All(char.IsAsciiHexDigitLower)) throw new InvalidDataException("BACKTEST.WORKER.GENERATION_CREDENTIAL_INVALID");
        }
        using var mutableMarker = JsonDocument.Parse(await BacktestingControlEvidence.ReadAsync(Path.Combine(targets.MutableDirectory, ".ifm-backtesting-owner.json"), token).ConfigureAwait(false));
        if (!JsonElement.DeepEquals(mutableMarker.RootElement, owner)) throw new InvalidDataException("BACKTEST.WORKER.MUTABLE_OWNER_CHANGED");
    }
    static void RequirePath(string actual, string expected)
    {
        if (!Path.IsPathFullyQualified(actual) || !string.Equals(Path.GetFullPath(actual), Path.GetFullPath(expected),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new InvalidDataException("BACKTEST.WORKER.PATH_NOT_OWNED");
    }
    static async Task<StackOwnerReceipt> ReadStackOwnerAsync(string path, CancellationToken token)
    {
        // The parent deliberately retains its ReadWrite lease handle. A reader
        // must share that existing writer; opening with FileShare.Read alone
        // fails even though the child's own requested access is read-only.
        await using var input = TomasAI.IFM.Application.Backtesting.CaseAccess.NormalFileEffects.OpenStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (input.Length > 65536) throw new InvalidDataException("BACKTEST.WORKER.STACK_RECEIPT_TOO_LARGE");
        return await JsonSerializer.DeserializeAsync<StackOwnerReceipt>(input, cancellationToken: token).ConfigureAwait(false)
            ?? throw new InvalidDataException("BACKTEST.WORKER.STACK_RECEIPT_INVALID");
    }
}
