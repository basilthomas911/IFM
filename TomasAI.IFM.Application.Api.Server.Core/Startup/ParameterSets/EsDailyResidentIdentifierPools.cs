using TomasAI.IFM.Shared.Identity;
using TomasAI.IFM.Application.Identity;
using TomasAI.IFM.Framework.SequenceId;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

public sealed record EsDailyResidentIdentifierPools(ICachedSequenceIdPool Openings,
    ICachedSequenceIdPool Closings, ICachedSequenceIdPool Trades, SequenceIdPoolOptions Options);

public sealed partial class EsDailyResidentExecutionHost
{
    readonly Guid identifierOwner = Guid.NewGuid();
    ISequenceIdApi? identifierApi;
    EsDailyResidentIdentifierPools? identifierPools;
    bool identifiersReady;
    public EsDailyResidentIdentifierPools IdentifierPools => Volatile.Read(ref identifiersReady)
        ? identifierPools! : throw new InvalidOperationException("ES_DAILY.EXECUTION.RESIDENT_IDENTIFIERS_NOT_PREPARED");

    /// <summary>Explicit application startup preparation. Runs reuse these exact pools;
    /// ordinary low-watermark refill remains asynchronous execution work.</summary>
    public async Task PrepareIdentifierPoolsAsync(ISequenceIdApi api, SequenceIdPoolOptions budget, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(api); ArgumentNullException.ThrowIfNull(budget); budget.Validate();
        await lifetime.WaitAsync(token).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(stopping || stopped, this);
            if (identifierPools is not null && (identifierPools.Options != budget || !ReferenceEquals(identifierApi, api)))
                throw new InvalidOperationException("ES_DAILY.EXECUTION.RESIDENT_IDENTIFIER_CONFIGURATION_CHANGED");
            if (identifiersReady) return;
            if (attached is not null) throw new InvalidOperationException("ES_DAILY.EXECUTION.RESIDENT_IDENTIFIER_PREPARATION_DURING_RUN");
            if (identifierPools is null)
            {
                var prefix = $"ES.Daily/Resident/{identifierOwner:N}/";
                var prepared = new EsDailyResidentIdentifierPools(api.GetOrCreatePool(prefix + "open", SequenceName.Trade_OrderId, budget),
                    api.GetOrCreatePool(prefix + "close", SequenceName.Trade_OrderId, budget),
                    api.GetOrCreatePool(prefix + "trade", SequenceName.Trade_TradeId, budget), budget);
                if (ReferenceEquals(prepared.Openings, prepared.Closings) ||
                    prepared.Openings.Owner != prefix + "open" || prepared.Closings.Owner != prefix + "close" ||
                    prepared.Trades.Owner != prefix + "trade" ||
                    prepared.Openings.Sequence != SequenceName.Trade_OrderId ||
                    prepared.Closings.Sequence != SequenceName.Trade_OrderId ||
                    prepared.Trades.Sequence != SequenceName.Trade_TradeId)
                    throw new InvalidOperationException("ES_DAILY.EXECUTION_IDENTIFIER_POOLS_INVALID");
                identifierPools = prepared;
                identifierApi = api;
            }
            foreach (var pool in new[] { identifierPools.Closings, identifierPools.Openings, identifierPools.Trades })
            {
                if (pool.Available <= budget.LowWatermark) await pool.ReplenishAsync(token).ConfigureAwait(false);
                if (pool.Available <= budget.LowWatermark)
                    throw new InvalidOperationException("ES_DAILY.EXECUTION_IDENTIFIERS_UNAVAILABLE");
            }
            Volatile.Write(ref identifiersReady, true);
        }
        finally { lifetime.Release(); }
    }
}
