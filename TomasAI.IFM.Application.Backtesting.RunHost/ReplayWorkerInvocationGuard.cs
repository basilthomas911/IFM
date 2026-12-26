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
        var invocationBytes = await BacktestingControlEvidence.ReadAsync(invocationPath, token).ConfigureAwait(false);
        var invocation = JsonSerializer.Deserialize<BacktestingWorkerInvocation>(invocationBytes)
            ?? throw new InvalidDataException("BACKTEST.WORKER.INVOCATION_INVALID");
        if (invocation.Version != 1 || invocation.Run.Stage != BacktestingRunStage.Reset || invocation.Run.Generation <= 0
            || invocation.StackOwnerToken == Guid.Empty || invocation.Run.OperationId != invocation.Input.OperationId
            || invocation.Run.RequestSha256 != BacktestingInputFingerprint.Compute(invocation.Input))
            throw new InvalidDataException("BACKTEST.WORKER.INVOCATION_FENCED");
        const string stateRoot = "E:/IFM/Backtesting";
        var targets = new BacktestingRunTargets(new ReplayGeneration(invocation.Run.Id.Value, invocation.Run.Generation), invocation.Run.InfrastructureInstance, stateRoot);
        var control = Path.Combine(stateRoot, "control");
        var ownershipRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TomasAI", "IFM", "StackOwnership");
        RequirePath(invocation.StackOwnerReceiptPath, StackSessionLease.ReceiptPath(Environment.CurrentDirectory, ownershipRoot));
        RequirePath(invocationPath, Path.Combine(control, "workers", invocation.Run.Id.Value.ToString("N"), "invocation.json"));
        RequirePath(invocation.TargetManifestPath, Path.Combine(control, "manifests", invocation.Run.Id.Value.ToString("N") + ".json"));
        RequirePath(invocation.FrozenOperationPath, Path.Combine(control, "operations", invocation.Run.OperationId.ToString("N") + ".json"));
        RequirePath(invocation.MutableDirectory, targets.MutableDirectory);
        RequirePath(invocation.ReadinessReceiptPath, Path.Combine(control, "workers", invocation.Run.Id.Value.ToString("N"), "ready.json"));
        RequirePath(invocation.CompletionReceiptPath, Path.Combine(control, "workers", invocation.Run.Id.Value.ToString("N"), "completed.json"));
        var targetBytes = await BacktestingControlEvidence.ReadAsync(invocation.TargetManifestPath, token).ConfigureAwait(false);
        if (BacktestingControlEvidence.Hash(targetBytes) != invocation.Run.TargetRegistrySha256)
            throw new InvalidDataException("BACKTEST.WORKER.TARGET_MANIFEST_CHANGED");
        using (var target = JsonDocument.Parse(targetBytes))
        {
            var actual = target.RootElement.GetProperty("Targets");
            var expected = JsonSerializer.SerializeToElement(targets);
            if (!JsonElement.DeepEquals(actual, expected)) throw new InvalidDataException("BACKTEST.WORKER.TARGETS_NOT_OWNED");
        }
        var frozen = await BacktestingControlEvidence.ReadAsync<BacktestingFrozenRunInput>(invocation.FrozenOperationPath, token).ConfigureAwait(false);
        if (frozen.Version != 1 || frozen.Input != invocation.Input || frozen.Prepared.RunId != invocation.Run.Id
            || frozen.Prepared.Generation != invocation.Run.Generation || frozen.Prepared.TargetRegistrySha256 != invocation.Run.TargetRegistrySha256
            || frozen.Prepared.RequestSha256 != invocation.Run.RequestSha256 || frozen.Prepared.InfrastructureInstance != invocation.Run.InfrastructureInstance)
            throw new InvalidDataException("BACKTEST.WORKER.FROZEN_INPUT_CHANGED");
        foreach (var pair in new[] { (invocation.SourceManifestPath, invocation.Input.SourceManifestSha256), (invocation.StrategyPresetPath, invocation.Input.StrategyPresetSha256) })
            if (BacktestingControlEvidence.Hash(await BacktestingControlEvidence.ReadAsync(pair.Item1, token).ConfigureAwait(false)) != pair.Item2)
                throw new InvalidDataException("BACKTEST.WORKER.SOURCE_OR_PRESET_CHANGED");
        await RequireMetadataAsync(invocation, targets, token).ConfigureAwait(false);
        using var current = Process.GetCurrentProcess(); var identity = StackProcessIdentity.Capture(current);
        var inspector = new StackProcessInspector();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token); deadline.CancelAfter(TimeSpan.FromSeconds(10));
        while (true)
        {
            if (inspector.Inspect(invocation.Controller) != ProcessIdentityStatus.Live)
                throw new InvalidOperationException("BACKTEST.WORKER.CONTROLLER_NOT_LIVE");
            StackOwnerReceipt? owner;
            try { owner = await ReadStackOwnerAsync(invocation.StackOwnerReceiptPath, deadline.Token).ConfigureAwait(false); }
            catch (JsonException)
            { await Task.Delay(TimeSpan.FromMilliseconds(20), TimeProvider.System, deadline.Token).ConfigureAwait(false); continue; }
            if (owner.Version != 1 || owner.Token != invocation.StackOwnerToken || owner.Mode != StackMode.Backtesting
                || owner.Released || owner.Owner != invocation.Controller)
                throw new InvalidDataException("BACKTEST.WORKER.STACK_OWNER_FENCED");
            if (owner.Children.Contains(identity) && File.Exists(BacktestingOwnedWorkerProcess.OwnershipPath(invocation))) break;
            await Task.Delay(TimeSpan.FromMilliseconds(20), TimeProvider.System, deadline.Token).ConfigureAwait(false);
        }
        var ownership = await BacktestingControlEvidence.ReadAsync<BacktestingWorkerOwnership>(BacktestingOwnedWorkerProcess.OwnershipPath(invocation), deadline.Token).ConfigureAwait(false);
        if (ownership.Version != 1 || ownership.RunId != invocation.Run.Id.Value || ownership.Generation != invocation.Run.Generation
            || ownership.TargetRegistrySha256 != invocation.Run.TargetRegistrySha256 || ownership.Worker != identity
            || ownership.Controller != invocation.Controller || ownership.StackOwnerToken != invocation.StackOwnerToken
            || ownership.InvocationSha256 != BacktestingControlEvidence.Hash(invocationBytes))
            throw new InvalidDataException("BACKTEST.WORKER.PROCESS_OWNERSHIP_CHANGED");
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
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (input.Length > 65536) throw new InvalidDataException("BACKTEST.WORKER.STACK_RECEIPT_TOO_LARGE");
        return await JsonSerializer.DeserializeAsync<StackOwnerReceipt>(input, cancellationToken: token).ConfigureAwait(false)
            ?? throw new InvalidDataException("BACKTEST.WORKER.STACK_RECEIPT_INVALID");
    }
}
