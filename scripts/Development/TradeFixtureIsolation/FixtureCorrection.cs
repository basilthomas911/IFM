using TomasAI.IFM.Domain.Trade.Shared;

namespace IFM.TradeFixtureIsolation;

public sealed record CorrectedFixture(TradeOrderDefinition Order, OrderExecutionDefinition Execution,
    EstablishedTradeDefinition Trade, StrategyPositionSnapshot Position);

/// <summary>Repairs only the identifiable single-fill synthetic storage fixture, never a broker trade.</summary>
public static class FixtureCorrection
{
    public static CorrectedFixture Correct(TradeOrderDefinition order, OrderExecutionDefinition execution,
        EstablishedTradeDefinition trade, StrategyPositionSnapshot position, DateTime correctedAt)
    {
        var id = trade.Id;
        if (correctedAt.Kind != DateTimeKind.Utc || correctedAt <= position.AsOfUtc ||
            order.Origin != "TradeFlowStorageTests" || !string.IsNullOrEmpty(order.BrokerAccountAlias) ||
            order.Id != new TradeOrderId(id.PortfolioId,id.FundId,id.OrderId) ||
            execution.TradeOrderId != order.Id || execution.Channel != ExecutionChannel.Manual ||
            execution.Status != OrderExecutionStatus.Filled || trade.Status != EstablishedTradeStatus.Open ||
            trade.AssetFamily != TradeAssetFamily.Futures || trade.StrategyKind != TradeStrategyKind.FuturesOutright ||
            position.Id.Trade != id || trade.Legs.Length != 1 || position.Legs.Length != 1 ||
            trade.ClosingFills.Length != 0 || position.ClosingFills.Length != 0 || trade.OriginalFills.Length != 1 || execution.Fills.Length != 1)
            throw new InvalidDataException("Only an unclosed synthetic TradeFlowStorageTests fixture is eligible.");
        var leg = trade.Legs.Single(); var fill = trade.OriginalFills.Single();
        if (leg.ContractId != $"ES-{id.PortfolioId}" || leg.ContractKey != leg.ContractId ||
            fill != execution.Fills.Single() || fill.ContractId != leg.ContractId || fill.TradeLegId != leg.TradeLegId ||
            fill.ExternalExecutionId != $"manual-{id.PortfolioId}" || fill.SignedQuantity != leg.SignedQuantity ||
            fill.SignedQuantity == 0 || fill.Price <= 0 || fill.Commission < 0 ||
            trade.ExecutionAttemptId != execution.ExecutionAttemptId || trade.SourceComponentId != fill.ComponentId ||
            order.Components.Length != 1 || execution.Components.Length != 1 ||
            order.Components[0].ComponentId != fill.ComponentId || execution.Components[0].ComponentId != fill.ComponentId ||
            order.Components[0].ReservedTradeId != id.TradeId || execution.Components[0].ReservedTradeId != id.TradeId ||
            order.Components[0].Legs.Length != 1 || execution.Components[0].Legs.Length != 1 ||
            order.Components[0].Legs[0].TradeLegId != leg.TradeLegId || execution.Components[0].Legs[0].TradeLegId != leg.TradeLegId)
            throw new InvalidDataException("Synthetic contract and original opening evidence disagree.");
        var correctedLeg = leg with { CashMultiplier = 50m };
        var correctedTrade = trade with { Legs = [correctedLeg], OpeningValue = fill.SignedQuantity * fill.Price * 50m,
            OpeningCommission = fill.Commission, EvidenceRevision = checked(trade.EvidenceRevision + 1) };
        var date = trade.TradeDate!.Value;
        // The only actual execution is an ES opening fill. The old closed NQ row was a route test,
        // not an exit execution. Restore that opening only in the isolated fixture database.
        var correctedPosition = position with {
            StrategyKind = trade.StrategyKind, Phase = StrategyPositionPhase.Open, IsOpen = true,
            PositionSequence = checked(position.PositionSequence + 1), RouteGeneration = checked(position.RouteGeneration + 1),
            Legs = [new StrategyPositionLeg { TradeLegId = leg.TradeLegId, ContractId = leg.ContractId,
                ContractKey = leg.ContractKey, AssetFamily = trade.AssetFamily, SignedQuantity = fill.SignedQuantity,
                OpeningPrice = fill.Price, CurrentPrice = fill.Price, CashMultiplier = 50m,
                LastPriceAtUtc = fill.FilledAtUtc, LastSourceSequence = 1 }],
            MarketValue = correctedTrade.OpeningValue, RealizedPnl = 0, UnrealizedPnl = 0,
            ContractCashMultiplier = 50m, OpeningCommission = fill.Commission, OpeningValueDate = date,
            ValueDate = date, AsOfUtc = correctedAt, HistoryAsOfUtc = correctedAt,
            HistoryPositionSequence = checked(position.PositionSequence + 1), HistoryValuation = null,
            LastMarketObservationUtc = fill.FilledAtUtc, LatestSealedValueDate = default, CloseBoundaryUtc = null,
            DailyOpeningPnl = 0, DailyPnlPoints = 0, DailyPnl = -fill.Commission
        };
        return new(order with { Revision = checked(order.Revision + 1),
                Components = [order.Components[0] with { Legs = [correctedLeg] }] },
            execution with { Components = [execution.Components[0] with { Legs = [correctedLeg] }] },correctedTrade,correctedPosition);
    }
}
