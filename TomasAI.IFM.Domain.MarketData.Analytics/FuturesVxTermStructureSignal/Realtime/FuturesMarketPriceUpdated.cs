using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesVxTermStructureSignal.Realtime.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesVxTermStructureSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ServiceApi;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.MarketData.Analytics.FuturesVxTermStructureSignal.Realtime;

/// <summary>Translates eligible routed VX trades into durable Command actor updates.</summary>
public static class FuturesMarketPriceUpdated
{
    /// <summary>Filters the shared futures route before requiring VX-specific startup metadata.</summary>
    internal static bool IsCandidate(FuturesMarketPriceUpdatedRealtimeEvent value) =>
        value.Price.AssetTypeId == AssetTypeId.Futures
        && value.Price.ContractId?.StartsWith("VX", StringComparison.Ordinal) == true
        && value.UpdateSource == FuturesMarketPriceUpdateSource.Trade
        && value.Price.Trade is { LastPrice: > 0 } trade
        && trade.NormalizedTradeAction is not (NormalizedTradeAction.Cancel or NormalizedTradeAction.Clear or NormalizedTradeAction.None);

    extension(FuturesMarketPriceUpdatedRealtimeEvent @event)
    {
        /// <summary>Forwards one front or back VX trade without retaining calculation state.</summary>
        public async ValueTask<bool> ExecuteAsync(
            IFuturesVxTermStructureSignalRealtimeContext context,
            FuturesTermStructureContracts contracts,
            ILogger logger)
        {
            ArgumentNullException.ThrowIfNull(@event);
            ArgumentNullException.ThrowIfNull(context);
            if (!IsCandidate(@event)) return true;
            var trade = @event.Price.Trade!.Value;
            var contract = (StringComparer.Ordinal.Equals(@event.Price.ContractId, contracts.Front.ContractId)) switch
            {
                true => contracts.Front,
                false => StringComparer.Ordinal.Equals(@event.Price.ContractId, contracts.Back.ContractId) ? contracts.Back : null
            };
            if (contract is null) return true;
            var leg = StringComparer.Ordinal.Equals(contract.ContractId, contracts.Front.ContractId)
                ? FuturesVxTermStructureLeg.Front : FuturesVxTermStructureLeg.Back;
            var configuration = FuturesVxTermStructureConfiguration.Standard;
            var entityId = new FuturesVxTermStructureSignalEntityId(
                @event.Price.ValueDate, contracts.Front.ContractId, contracts.Back.ContractId,
                configuration.ConfigurationId);
            var observation = new FuturesVxTermStructureLegObservation
            {
                Leg = leg,
                ContractId = contract.ContractId,
                Expiry = contract.LastTradeDate,
                Price = trade.LastPrice,
                SourceSequence = trade.SourceSequence,
                SourceTimestampUtc = trade.EventTimestamp.ToUniversalTime(),
                StreamEpochId = trade.StreamEpochId
            };
            var result = await context.UpdateFuturesVxTermStructureSignalAsync(
                entityId, observation, configuration).ConfigureAwait(false);
            if (result is ServiceFailed<GuidResult>)
                global::TomasAI.IFM.Domain.MarketData.Analytics.ActorLifecycleDiagnosticLog.Write31(logger, null, leg, contract.ContractId, trade.SourceSequence);
            return result is not ServiceFailed<GuidResult>;
        }
    }
}
