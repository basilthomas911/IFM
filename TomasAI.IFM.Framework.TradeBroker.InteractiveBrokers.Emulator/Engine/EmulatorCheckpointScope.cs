using System.Security.Cryptography;
using System.Text.Json;

namespace TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

/// <summary>Explicit migration boundary for backed-up checkpoints that predate ledger isolation.</summary>
public static class EmulatorCheckpointScope
{
    public static string Hash(EmulatorLedgerCheckpoint checkpoint) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(checkpoint)));

    public static EmulatorLedgerCheckpoint BindLegacy(EmulatorLedgerCheckpoint checkpoint, EmulatorScenario scenario, string expectedHash)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        ArgumentNullException.ThrowIfNull(scenario);
        if (checkpoint.IsolationScope is not null || checkpoint.AccountAlias is not null || Hash(checkpoint) != expectedHash ||
            string.IsNullOrWhiteSpace(scenario.IsolationScope) || checkpoint.Orders.Any(x => x.Request.AccountAlias != scenario.AccountAlias) ||
            checkpoint.Observations.Any(x => x.AccountAlias != scenario.AccountAlias))
            throw new InvalidDataException("Legacy migration requires the exact backed-up checkpoint and a single matching account.");
        return checkpoint with { IsolationScope = scenario.IsolationScope, AccountAlias = scenario.AccountAlias };
    }
}
