using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Reset;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Control;

/// <summary>Backend-selected files; paths are never accepted from HTTP input.</summary>
public sealed record BacktestingLocalInput(BacktestingInputChoice Choice, string SourceManifestPath, string StrategyPresetPath);
public sealed record BacktestingFrozenRunInput(int Version, BacktestingStartInput Input, PreparedBacktestingControlStart Prepared);

/// <summary>Freezes operational Start inputs before actor acceptance, without
/// resetting stores or starting business work. Retries/restart reuse exactly the
/// same target/predecessor identity. Worker qualification is a separate gate.</summary>
public sealed class BacktestingFrozenInputPreparation : IBacktestingControlInputPreparation, IDisposable
{
    readonly BacktestingControlGateway gateway;
    readonly string instance, root;
    readonly IReadOnlyDictionary<string, string> containers;
    readonly BacktestingLocalInput[] catalog;
    readonly SemaphoreSlim serial = new(1, 1);
    static readonly JsonSerializerOptions Json = new() { UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow };

    public BacktestingFrozenInputPreparation(BacktestingControlGateway gateway, string infrastructureInstance,
        string stateRoot, IReadOnlyDictionary<string, string> containerIds, IReadOnlyList<BacktestingLocalInput> inputs)
    {
        this.gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
        ArgumentNullException.ThrowIfNull(containerIds); ArgumentNullException.ThrowIfNull(inputs);
        if (infrastructureInstance is not { Length: 32 } || !infrastructureInstance.All(char.IsAsciiHexDigitLower)
            || !Path.IsPathFullyQualified(stateRoot) || inputs.Count > 128
            || !containerIds.Keys.Order(StringComparer.Ordinal).SequenceEqual(new[] { "ifm-backtest-nats", "ifm-backtest-postgres", "ifm-backtest-scylla" })
            || containerIds.Values.Any(id => id is not { Length: 64 } || !id.All(char.IsAsciiHexDigitLower)))
            throw new ArgumentException("Verified dedicated infrastructure and bounded backend-owned inputs are required.");
        instance = infrastructureInstance; root = Path.GetFullPath(stateRoot);
        containers = containerIds.OrderBy(pair => pair.Key, StringComparer.Ordinal).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        catalog = inputs.ToArray();
        if (catalog.Any(entry => entry is null || !Path.IsPathFullyQualified(entry.SourceManifestPath)
            || !Path.IsPathFullyQualified(entry.StrategyPresetPath) || entry.Choice.FirstDate > entry.Choice.LastDate)
            || catalog.Select(entry => (entry.Choice.SourceManifestSha256, entry.Choice.StrategyPresetSha256)).Distinct().Count() != catalog.Length)
            throw new ArgumentException("Distinct immutable source/preset pairs and absolute backend paths are required.", nameof(inputs));
    }

    public async Task<IReadOnlyList<BacktestingInputChoice>> ListAsync(CancellationToken token)
    {
        var result = new List<BacktestingInputChoice>(catalog.Length);
        foreach (var entry in catalog)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                await QualifyAsync(entry, entry.Choice.FirstDate, entry.Choice.LastDate, token).ConfigureAwait(false);
                using var preset = JsonDocument.Parse(await ReadAsync(entry.StrategyPresetPath, token).ConfigureAwait(false));
                result.Add(entry.Choice with { EffectiveSettings = preset.RootElement.Clone() });
            }
            catch (Exception error) when (UnavailableSource(error))
            {
                // Retain the original private catalog for historical Output
                // resolution. One old invalid choice cannot hide valid inputs.
            }
        }
        return result;
    }

    public async Task<PreparedBacktestingControlStart> PrepareAsync(BacktestingStartInput input, CancellationToken token)
    {
        var fingerprint = BacktestingInputFingerprint.Compute(input);
        await serial.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var selected = catalog.SingleOrDefault(entry => entry.Choice.SourceManifestSha256 == input.SourceManifestSha256
                && entry.Choice.StrategyPresetSha256 == input.StrategyPresetSha256)
                ?? throw new BacktestingControlFailure(422, "BACKTEST.INPUT.LOCAL_SOURCE_OR_PRESET_UNAVAILABLE");
            await QualifyAsync(selected, input.StartDate, input.EndDateInclusive, token).ConfigureAwait(false);
            var path = OperationPath(input.OperationId);
            if (File.Exists(path))
            {
                var prior = await ReadOperationAsync(path, token).ConfigureAwait(false);
                if (prior.Prepared.RequestSha256 != fingerprint || prior.Input.OperationId != input.OperationId)
                    throw new BacktestingControlFailure(409, "BACKTEST.INPUT.OPERATION_CONFLICT");
                await VerifyTargetAsync(prior.Prepared, token).ConfigureAwait(false);
                return prior.Prepared;
            }
            var status = await gateway.GetStatusAsync(token).ConfigureAwait(false);
            if (status.ActiveRun is not null || status.CurrentRun is { IsTerminal: false })
                throw new BacktestingControlFailure(409, "BACKTEST.INPUT.RUN_ALREADY_ACTIVE");
            var current = status.CurrentRun;
            var id = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes("IFM.Backtesting.Operation.v1:" + instance + ":" + input.OperationId.ToString("N"))).AsSpan(0, 16));
            var targets = new BacktestingRunTargets(new ReplayGeneration(id, 1), instance, root);
            var previous = current is null ? null : new { RunId = current.Id.Value, current.Generation, TargetSha256 = current.TargetRegistrySha256 };
            var manifest = JsonSerializer.SerializeToUtf8Bytes(new { Version = 1, Targets = targets, Containers = containers, PreviousRun = previous });
            var targetHash = Hash(manifest);
            await WriteOrVerifyAsync(ManifestPath(id), manifest, token).ConfigureAwait(false);
            var evidence = JsonSerializer.SerializeToUtf8Bytes(new { Version = 1, RunId = id, RequestSha256 = fingerprint,
                TargetRegistrySha256 = targetHash, input.SourceManifestSha256, input.StrategyPresetSha256 });
            var prepared = new PreparedBacktestingControlStart(new(id), 1, input.OperationId, fingerprint, targetHash, Hash(evidence), instance,
                "Frozen ES/Daily emulator input; no reset, worker startup or order has occurred.", new(current?.Id.Value, current?.TargetRegistrySha256 ?? ""));
            await WriteOrVerifyAsync(ManifestPath(id) + ".input-evidence.json", evidence, token).ConfigureAwait(false);
            await WriteOrVerifyAsync(path, JsonSerializer.SerializeToUtf8Bytes(new BacktestingFrozenRunInput(1, input, prepared)), token).ConfigureAwait(false);
            return prepared;
        }
        finally { serial.Release(); }
    }

    public async Task<BacktestingFrozenRunInput> ReadForRunAsync(BacktestingRun run, CancellationToken token)
    {
        var frozen = await ReadOperationAsync(OperationPath(run.OperationId), token).ConfigureAwait(false);
        var prepared = frozen.Prepared;
        if (prepared.RunId != run.Id || prepared.Generation != run.Generation || prepared.RequestSha256 != run.RequestSha256
            || prepared.TargetRegistrySha256 != run.TargetRegistrySha256 || prepared.InfrastructureInstance != run.InfrastructureInstance
            || !run.PredecessorFenceRequired || run.PreviousRunId != prepared.Predecessor?.RunId
            || run.PreviousTargetSha256 != prepared.Predecessor?.TargetRegistrySha256)
            throw new InvalidDataException("BACKTEST.INPUT.COMMITTED_RUN_FENCED");
        await VerifyTargetAsync(prepared, token).ConfigureAwait(false); return frozen;
    }
    internal Task<BacktestingRun> ReadCommittedRunAsync(Guid runId, CancellationToken token)
        => gateway.GetRunAsync(new(runId), token);

    public string ManifestPath(Guid runId)
    { if (runId == Guid.Empty) throw new ArgumentException("A run identity is required."); return Path.Combine(root, "control", "manifests", runId.ToString("N") + ".json"); }
    string OperationPath(Guid operation)
    { if (operation == Guid.Empty) throw new ArgumentException("An operation identity is required."); return Path.Combine(root, "control", "operations", operation.ToString("N") + ".json"); }
    public string FrozenOperationPath(Guid operation) => OperationPath(operation);
    public async Task<BacktestingLocalInput> ResolveLocalAsync(BacktestingRun run, CancellationToken token)
    {
        var frozen = await ReadForRunAsync(run, token).ConfigureAwait(false);
        var selected = catalog.SingleOrDefault(entry => entry.Choice.SourceManifestSha256 == frozen.Input.SourceManifestSha256
            && entry.Choice.StrategyPresetSha256 == frozen.Input.StrategyPresetSha256)
            ?? throw new InvalidDataException("BACKTEST.INPUT.FROZEN_SOURCE_UNAVAILABLE");
        await VerifyLocalAsync(selected, token).ConfigureAwait(false);
        return selected;
    }
    async Task VerifyTargetAsync(PreparedBacktestingControlStart prepared, CancellationToken token)
    {
        if (prepared.InfrastructureInstance != instance || prepared.Generation != 1
            || Hash(await ReadAsync(ManifestPath(prepared.RunId.Value), token).ConfigureAwait(false)) != prepared.TargetRegistrySha256
            || Hash(await ReadAsync(ManifestPath(prepared.RunId.Value) + ".input-evidence.json", token).ConfigureAwait(false)) != prepared.EvidenceSha256)
            throw new InvalidDataException("BACKTEST.INPUT.FROZEN_TARGET_OR_EVIDENCE_CHANGED");
    }
    static async Task<BacktestingFrozenRunInput> ReadOperationAsync(string path, CancellationToken token)
    {
        var value = JsonSerializer.Deserialize<BacktestingFrozenRunInput>(await ReadAsync(path, token).ConfigureAwait(false), Json)
            ?? throw new InvalidDataException("BACKTEST.INPUT.FROZEN_OPERATION_INVALID");
        if (value.Version != 1 || value.Input.OperationId != value.Prepared.OperationId
            || BacktestingInputFingerprint.Compute(value.Input) != value.Prepared.RequestSha256)
            throw new InvalidDataException("BACKTEST.INPUT.FROZEN_OPERATION_CHANGED");
        return value;
    }
    static async Task VerifyLocalAsync(BacktestingLocalInput entry, CancellationToken token)
    {
        if (Hash(await ReadAsync(entry.SourceManifestPath, token, 1048576).ConfigureAwait(false)) != entry.Choice.SourceManifestSha256
            || Hash(await ReadAsync(entry.StrategyPresetPath, token).ConfigureAwait(false)) != entry.Choice.StrategyPresetSha256)
            throw new BacktestingControlFailure(422, "BACKTEST.INPUT.LOCAL_MANIFEST_CHANGED");
    }
    static async Task QualifyAsync(BacktestingLocalInput entry, DateOnly start, DateOnly end, CancellationToken token)
    {
        try
        {
            var source = await ReadAsync(entry.SourceManifestPath, token, 1048576).ConfigureAwait(false);
            var preset = await ReadAsync(entry.StrategyPresetPath, token).ConfigureAwait(false);
            if (Hash(source) != entry.Choice.SourceManifestSha256
                || Hash(preset) != entry.Choice.StrategyPresetSha256)
                throw new BacktestingControlFailure(422, "BACKTEST.INPUT.LOCAL_MANIFEST_CHANGED");
            using var settings = JsonDocument.Parse(preset);
            if (settings.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("REPLAY.TECHNICAL_PRESET_OBJECT_REQUIRED");
            if (settings.RootElement.TryGetProperty("QuoteProjection", out var projection) && projection.ValueKind != JsonValueKind.Null)
                (projection.Deserialize<ReplayQuoteProjectionSettings>()
                    ?? throw new InvalidDataException("REPLAY.QUOTE_PROJECTION_POLICY_UNSUPPORTED")).Validate();
            await BacktestingSourceQualification.ValidateAsync(source, entry.Choice, start, end, token).ConfigureAwait(false);
        }
        catch (Exception error) when (UnavailableSource(error))
        {
            throw new BacktestingControlFailure(422, "BACKTEST.INPUT.SOURCE_NOT_QUALIFIED");
        }
    }
    static bool UnavailableSource(Exception error) => error is IOException or InvalidDataException or UnauthorizedAccessException
        or JsonException or ArgumentException or BacktestingControlFailure;
    static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    static async Task<byte[]> ReadAsync(string path, CancellationToken token, int maximumBytes = 65536)
    {
        await using var file = TomasAI.IFM.Application.Backtesting.CaseAccess.NormalFileEffects.OpenStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length > maximumBytes) throw new InvalidDataException("BACKTEST.INPUT.FILE_TOO_LARGE");
        using var buffer = new MemoryStream(); await file.CopyToAsync(buffer, token).ConfigureAwait(false); return buffer.ToArray();
    }
    static async Task WriteOrVerifyAsync(string path, byte[] bytes, CancellationToken token)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path))
        {
            if (!(await ReadAsync(path, token).ConfigureAwait(false)).AsSpan().SequenceEqual(bytes))
                throw new InvalidDataException("BACKTEST.INPUT.FROZEN_FILE_CONFLICT");
            return;
        }
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".pending";
        await using (var output = TomasAI.IFM.Application.Backtesting.CaseAccess.NormalFileEffects.OpenStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        { await output.WriteAsync(bytes, token).ConfigureAwait(false); output.Flush(flushToDisk: true); }
        File.Move(temporary, path, overwrite: false);
    }
    public void Dispose() => serial.Dispose();
}
