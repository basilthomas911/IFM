using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.Json;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Control;

/// <summary>Only ES/Daily, one-contract, emulator runs are exposed. Source and
/// preset hashes identify backend-owned immutable qualified manifests.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BacktestingStartInput(Guid OperationId, DateOnly StartDate, DateOnly EndDateInclusive,
    decimal InitialCapitalUsd, string SourceManifestSha256, string StrategyPresetSha256);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BacktestingStopInput(Guid RunId, long Generation, long ExpectedRevision, Guid OperationId);

public sealed record BacktestingInputChoice(string Name, string SourceManifestSha256, string StrategyPresetSha256,
    DateOnly FirstDate, DateOnly LastDate, JsonElement? EffectiveSettings = null);

/// <summary>Explicit HTTP shape: framework strong IDs and numeric lifecycle enum
/// representations stay behind the actor boundary.</summary>
public sealed record BacktestingRunReceipt(Guid RunId, long Generation, long Revision, Guid OperationId, string Stage,
    string RequestSha256, string TargetRegistrySha256, string EvidenceSha256, string Detail,
    DateTimeOffset AcceptedAtUtc, DateTimeOffset UpdatedAtUtc, bool IsTerminal)
{
    internal static BacktestingRunReceipt? From(BacktestingRun? run) => run is null ? null : new(run.Id.Value,
        run.Generation, run.Revision, run.OperationId, run.Stage.ToString(), run.RequestSha256, run.TargetRegistrySha256,
        run.EvidenceSha256, run.Detail, run.AcceptedAtUtc, run.UpdatedAtUtc, run.IsTerminal);
}

/// <summary>Must freeze local source/preset/target identity without destructive
/// effects. An unknown required source fails; no provider acquisition is implied.</summary>
public interface IBacktestingControlInputPreparation
{
    Task<IReadOnlyList<BacktestingInputChoice>> ListAsync(CancellationToken physicalCancellation);
    Task<PreparedBacktestingControlStart> PrepareAsync(BacktestingStartInput input, CancellationToken physicalCancellation);
}

public static class BacktestingInputFingerprint
{
    public static string Compute(BacktestingStartInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.OperationId == Guid.Empty || input.StartDate.Year < 1970 || input.EndDateInclusive.Year > 2261
            || input.StartDate > input.EndDateInclusive || input.InitialCapitalUsd is <= 0 or > 100_000_000
            || decimal.Round(input.InitialCapitalUsd, 2) != input.InitialCapitalUsd
            || !Hash(input.SourceManifestSha256) || !Hash(input.StrategyPresetSha256))
            throw new BacktestingControlFailure(400, "BACKTEST.INPUT.INVALID");
        // Operational identities are separate: deliberate new operations may
        // reuse immutable specifications but always receive fresh run resources.
        var text = string.Join('\n', "IFM.Backtesting.Input.v1", "ES", "Daily", "Emulator", "1",
            input.StartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            input.EndDateInclusive.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            input.InitialCapitalUsd.ToString("G29", CultureInfo.InvariantCulture), input.SourceManifestSha256, input.StrategyPresetSha256);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }
    static bool Hash(string value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigitLower);
}
