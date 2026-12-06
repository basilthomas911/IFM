using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Trade.Shared;

namespace TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;

/// <summary>Full one-contract futures closure releases the original accepted vector, without reassessing its risk.</summary>
public static class ExecutionCapacityClosure
{
    public static ExecutionCapacityAdjustment? Create(OrderExecutionDefinition closing, OrderExecutionDefinition opening, Guid sourceCommand)
    {
        if (opening.Order.StrategyWorkflowId is null || opening.PositionType != TradeOrderPositionType.Opening
            || opening.Order.Components is not [var component] || component.StrategyKind != TradeStrategyKind.FuturesOutright
            || component.Legs.Length != 1
            || opening.OrderQuantity != 1 || opening.CumulativeFilledQuantity != 1 || opening.Status != OrderExecutionStatus.Filled)
            return null;
        var position = StrategyPositionId.Create(new(opening.TradeOrderId.PortfolioId, opening.TradeOrderId.FundId,
            opening.TradeOrderId.OrderId, component.ReservedTradeId), TradeStrategyKind.FuturesOutright);
        if (sourceCommand == Guid.Empty || closing.PositionType != TradeOrderPositionType.Closing || closing.Order.PositionType != TradeOrderPositionType.Closing
            || closing.Status != OrderExecutionStatus.Filled || closing.OrderQuantity != 1 || closing.CumulativeFilledQuantity != 1
            || closing.TargetPositionId != position || closing.Order.TargetPositionId != position
            || opening.Order.BrokerEnvironment != BrokerEnvironment.Emulator || closing.Order.BrokerEnvironment != BrokerEnvironment.Emulator
            || opening.TradeOrderId.PortfolioId != closing.TradeOrderId.PortfolioId || opening.TradeOrderId.FundId != closing.TradeOrderId.FundId
            || opening.Fills is not [var openFill] || closing.Fills is not [var closeFill]
            || Math.Abs(openFill.SignedQuantity) != 1 || closeFill.SignedQuantity != -openFill.SignedQuantity
            || openFill.ContractId != closeFill.ContractId || string.IsNullOrWhiteSpace(openFill.ContractId)
            || component.Legs[0].ContractId != openFill.ContractId
            || opening.ExecutionAttemptId == Guid.Empty || closing.ExecutionAttemptId == Guid.Empty)
            throw new InvalidOperationException("PORTFOLIO_ACCOUNTING.CAPACITY_CLOSE_SOURCE_MISMATCH");
        return new() { OrderId = opening.TradeOrderId.OrderId, FundId = opening.TradeOrderId.FundId,
            ExecutionId = opening.ExecutionAttemptId, SourceCommandId = sourceCommand, ExecutionHash = FinancialCanonicalHash.Compute(closing),
            ApprovedUnits = 1, FilledUnits = 1, ClosedUnits = 1, ClosingExecutionId = closing.ExecutionAttemptId };
    }

    internal static AcceptedExecutionCapacityFacts Complete(AcceptedExecutionCapacityFacts prior, ExecutionCapacityAdjustment outcome,
        long sourceVersion, IReadOnlyList<CapacityExposure> exposures)
    {
        if (prior.Outcome.ExecutionId != outcome.ExecutionId || prior.Outcome.OrderId != outcome.OrderId
            || prior.Outcome.FundId != outcome.FundId || prior.Outcome.ApprovedUnits != 1 || prior.Outcome.FilledUnits != 1
            || prior.Outcome.CancelledUnits != 0 || outcome.ClosedUnits != 1 || outcome.ClosingExecutionId == Guid.Empty)
            throw new InvalidOperationException("PORTFOLIO_ACCOUNTING.CAPACITY_CLOSE_OWNER_MISMATCH");
        if (prior.Outcome.ClosedUnits == 1)
        {
            if (prior.Outcome.ClosingExecutionId != outcome.ClosingExecutionId)
                throw new InvalidOperationException("PORTFOLIO_ACCOUNTING.CAPACITY_ALREADY_CLOSED");
            return new() { Outcome = prior.Outcome, SourceEventVersion = prior.SourceEventVersion };
        }
        if (prior.Outcome.ClosedUnits != 0 || sourceVersion <= prior.SourceEventVersion || exposures.Count == 0)
            throw new InvalidOperationException("PORTFOLIO_ACCOUNTING.CAPACITY_CLOSE_SOURCE_ORDER_INVALID");
        return new() { Outcome = outcome, SourceEventVersion = sourceVersion,
            UsageDeltas = exposures.Select(exposure => CapacityReservationStore.CalculateUsage(exposure, (0, 0, 1), (0, 0, 0))).ToArray() };
    }
}
