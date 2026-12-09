using TomasAI.IFM.Application.Api.Server.Core.Hosting.Modes;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.Application;

/// <summary>Run hosts must bind every existing durable owner, including owners
/// that are currently quiet. Disabling a writer does not authorize shared paths.</summary>
public static class BacktestingRunStoragePaths
{
    public static IReadOnlyDictionary<string, string?> Create(string mutableDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mutableDirectory);
        if (!Path.IsPathFullyQualified(mutableDirectory)) throw new ArgumentException("An absolute run directory is required.", nameof(mutableDirectory));
        var root = Path.GetFullPath(mutableDirectory);
        var result = HistoricalSessionReplay.OwnerPathKeys.ToDictionary(key => key, key => (string?)Path.Combine(root,
            "owners", key.Replace(':', '_')), StringComparer.OrdinalIgnoreCase);
        result["TradeBroker:Emulator:LedgerPath"] = Path.Combine(root, "emulator-ledger.json");
        return result;
    }

    /// <summary>Checks the complete inventory before registration can construct
    /// a journal/recovery owner. No missing key may fall back to Development.</summary>
    public static void Require(IConfiguration configuration, string mutableDirectory)
    {
        var prefix = Path.GetFullPath(mutableDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        foreach (var key in HistoricalSessionReplay.OwnerPathKeys)
        {
            var path = configuration[key];
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)
                || !Path.GetFullPath(path).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("BACKTEST.SHARED_OWNER_PATH_FORBIDDEN:" + key);
        }
    }
}
