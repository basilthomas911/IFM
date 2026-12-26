using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;

namespace TomasAI.IFM.Application.Backtesting.Control;

public sealed record BacktestingPreparedStoreSelection(long SelectionVersion, BacktestingPreparedSavedConfiguration Configuration);

/// <summary>Saved data operations only. No method prepares, qualifies or starts a run.</summary>
public interface IBacktestingPreparedStore
{
    Task<BacktestingPreparedStoreSelection?> LoadSelectedAsync(CancellationToken token = default);
    Task<IReadOnlyList<BacktestingPreparedSavedConfiguration>> ListAsync(CancellationToken token = default);
    Task<BacktestingPreparedSessionPayload> LoadSessionAsync(Guid profileId, long revision, DateOnly session, CancellationToken token = default);
    Task<BacktestingPreparedStoreSelection> SaveCompletedAsync(long expectedSelectionVersion,
        BacktestingPreparedSavedConfiguration configuration, ImmutableArray<BacktestingPreparedSessionPayload> newPayloads,
        CancellationToken token = default);
    Task<BacktestingPreparedStoreSelection> SelectAsync(long expectedSelectionVersion, Guid profileId, long revision,
        DateOnly session, ImmutableArray<string> strategies, CancellationToken token = default);
}

/// <summary>Encoding occurs during explicit prepare/save, never as a source requalification on load or Run.</summary>
public static class BacktestingPreparedPayloadEncoding
{
    public static byte[] Encode(BacktestingPreparedSessionPayload payload) => JsonSerializer.SerializeToUtf8Bytes(payload);
    public static string Sha256(BacktestingPreparedSessionPayload payload)
        => Convert.ToHexStringLower(SHA256.HashData(Encode(payload)));
}
