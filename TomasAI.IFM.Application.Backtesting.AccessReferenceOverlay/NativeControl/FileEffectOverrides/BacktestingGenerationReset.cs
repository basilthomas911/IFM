using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Control;

/// <summary>Concrete reset step after committed quiescence. The accepted manifest
/// alone identifies the predecessor. The Python owner independently checks the
/// current control pointer, committed proof, dedicated servers and closed targets
/// before any mutation. This class never marks an actor stage complete itself.</summary>
public sealed class BacktestingGenerationReset(IBacktestingResourceProcess resources)
{
    public async Task<BacktestingRunEffectReceipt> ResetAsync(BacktestingRunEffect effect, string manifestPath,
        string? previousManifestPath, string receiptPath, CancellationToken physicalCancellation)
    {
        if (effect.Run.Stage != BacktestingRunStage.Quiesced || effect.Step != BacktestingRunStage.Quiesced.ToString())
            throw new InvalidOperationException("BACKTEST.RESET.COMMITTED_QUIESCENCE_REQUIRED");
        RequireAbsolute(manifestPath); RequireAbsolute(receiptPath);
        var manifest = await ReadAsync(manifestPath, physicalCancellation).ConfigureAwait(false);
        RequireManifest(effect, manifest);
        using var document = JsonDocument.Parse(manifest);
        var hasPrevious = document.RootElement.TryGetProperty("PreviousRun", out var previous) && previous.ValueKind != JsonValueKind.Null;
        if (hasPrevious != (previousManifestPath is not null))
            throw new InvalidOperationException("BACKTEST.RESET.PREVIOUS_MANIFEST_REQUIRED");
        if (hasPrevious)
        {
            RequireAbsolute(previousManifestPath!);
            var bytes = await ReadAsync(previousManifestPath!, physicalCancellation).ConfigureAwait(false);
            if (Digest(bytes) != previous.GetProperty("TargetSha256").GetString())
                throw new InvalidDataException("BACKTEST.RESET.PREVIOUS_MANIFEST_CHANGED");
            using var old = JsonDocument.Parse(bytes);
            var id = old.RootElement.GetProperty("Targets").GetProperty("Identity");
            if (id.GetProperty("RunId").GetGuid() != previous.GetProperty("RunId").GetGuid()
                || id.GetProperty("Generation").GetInt64() != previous.GetProperty("Generation").GetInt64())
                throw new InvalidDataException("BACKTEST.RESET.PREVIOUS_IDENTITY_CHANGED");
        }
        // A persisted completion can reconcile a lost actor acknowledgement.
        // Validate all fences before returning it, rather than rerunning reset.
        if (File.Exists(receiptPath))
        {
            var retained = JsonSerializer.Deserialize<BacktestingRunEffectReceipt>(await ReadAsync(receiptPath, physicalCancellation).ConfigureAwait(false))
                ?? throw new InvalidDataException("BACKTEST.RESET.RECEIPT_INVALID");
            retained.Require(effect);
            if (Digest(await ReadAsync(receiptPath + ".evidence.json", physicalCancellation).ConfigureAwait(false)) != retained.EvidenceSha256)
                throw new InvalidDataException("BACKTEST.RESET.RETAINED_EVIDENCE_CHANGED");
            return retained;
        }
        if (hasPrevious)
        {
            var retired = await resources.ExecuteAsync("retire", previousManifestPath!, manifestPath, physicalCancellation).ConfigureAwait(false);
            RequireResult(retired, "Retired", previous.GetProperty("RunId").GetGuid(), previous.GetProperty("Generation").GetInt64(),
                previous.GetProperty("TargetSha256").GetString()!);
        }
        var prepared = await resources.ExecuteAsync("prepare", manifestPath, null, physicalCancellation).ConfigureAwait(false);
        RequireResult(prepared, "Prepared", effect.Run.Id.Value, effect.Run.Generation, effect.Run.TargetRegistrySha256);
        var evidence = JsonSerializer.SerializeToUtf8Bytes(new { Version = 1, RunId = effect.Run.Id.Value, effect.Run.Generation,
            effect.OperationId, effect.Run.TargetRegistrySha256, PreviousRetired = hasPrevious, ResourcesPrepared = true });
        var receipt = new BacktestingRunEffectReceipt(effect.Run.Id.Value, effect.Run.Generation, effect.OperationId,
            effect.Run.TargetRegistrySha256, Digest(evidence), "Owned generation resources prepared; this reset step starts no business worker.");
        await WriteOrVerifyAsync(receiptPath + ".evidence.json", evidence, physicalCancellation).ConfigureAwait(false);
        await WriteOrVerifyAsync(receiptPath, JsonSerializer.SerializeToUtf8Bytes(receipt), physicalCancellation).ConfigureAwait(false);
        return receipt;
    }

    static void RequireManifest(BacktestingRunEffect effect, byte[] bytes)
    {
        if (Digest(bytes) != effect.Run.TargetRegistrySha256) throw new InvalidDataException("BACKTEST.RESET.MANIFEST_CHANGED");
        using var document = JsonDocument.Parse(bytes);
        var targets = document.RootElement.GetProperty("Targets"); var id = targets.GetProperty("Identity");
        if (document.RootElement.GetProperty("Version").GetInt32() != 1 || id.GetProperty("RunId").GetGuid() != effect.Run.Id.Value
            || id.GetProperty("Generation").GetInt64() != effect.Run.Generation
            || targets.GetProperty("InfrastructureInstance").GetString() != effect.Run.InfrastructureInstance)
            throw new InvalidDataException("BACKTEST.RESET.MANIFEST_IDENTITY_CHANGED");
    }
    static void RequireResult(string value, string status, Guid run, long generation, string target)
    {
        using var document = JsonDocument.Parse(value); var result = document.RootElement;
        if (result.GetProperty("Status").GetString() != status || result.GetProperty("RunId").GetGuid() != run
            || result.GetProperty("Generation").GetInt64() != generation || result.GetProperty("TargetSha256").GetString() != target)
            throw new InvalidDataException("BACKTEST.RESET.ADAPTER_RECEIPT_FENCED");
    }
    static void RequireAbsolute(string path)
    { if (!Path.IsPathFullyQualified(path)) throw new ArgumentException("Absolute backend-owned evidence paths are required."); }
    static string Digest(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    static async Task<byte[]> ReadAsync(string path, CancellationToken token)
    {
        await using var stream = TomasAI.IFM.Application.Backtesting.CaseAccess.NormalFileEffects.OpenStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > 65536) throw new InvalidDataException("BACKTEST.RESET.EVIDENCE_TOO_LARGE");
        using var output = new MemoryStream(); await stream.CopyToAsync(output, token).ConfigureAwait(false); return output.ToArray();
    }
    static async Task WriteOrVerifyAsync(string path, byte[] bytes, CancellationToken token)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path))
        {
            if (!(await ReadAsync(path, token).ConfigureAwait(false)).AsSpan().SequenceEqual(bytes))
                throw new InvalidDataException("BACKTEST.RESET.RECEIPT_CONFLICT");
            return;
        }
        // The controller serializes operations. Write-through plus atomic rename
        // prevents recovery from treating a partially written receipt as success.
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".pending";
        await using (var stream = TomasAI.IFM.Application.Backtesting.CaseAccess.NormalFileEffects.OpenStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        { await stream.WriteAsync(bytes, token).ConfigureAwait(false); stream.Flush(flushToDisk: true); }
        File.Move(temporary, path, overwrite: false);
    }
}
