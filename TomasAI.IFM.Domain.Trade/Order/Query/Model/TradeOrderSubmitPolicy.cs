using TomasAI.IFM.Domain.Portfolio.Shared.Contracts;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Portfolio.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Order;
using TomasAI.IFM.Domain.Trade.Shared.Order.Execution;

namespace TomasAI.IFM.Domain.Trade.Order.Query.Model;

/// <summary>Submission availability from committed setup, execution and server session evidence.</summary>
public static class TradeOrderSubmitPolicy
{
    public static TradeOrderPreview Apply(TradeOrderPreviewRequest request, TradeOrderPreview preview,
        FundOrderProjectionReadModel? order, FundOrderTradeProjectionReadModel? trade,
        OrderExecutionDefinition? execution, MarketSessionReadModel? session, bool developmentEmulator)
    {
        string? reason = null;
        if (order is null || trade is null || request.PortfolioId <= 0 || request.FundId <= 0 || request.OrderId <= 0 || request.TradeId <= 0
            || order.PortfolioId != request.PortfolioId || order.FundId != request.FundId || order.OrderId != request.OrderId
            || trade.PortfolioId != request.PortfolioId || trade.FundId != request.FundId || trade.OrderId != request.OrderId || trade.TradeId != request.TradeId)
            reason = "Select a trade in the current Portfolio, Fund and order.";
        else if (trade.AggregateVersion != request.SetupTradeVersion || trade.AggregateVersion > order.AggregateVersion)
            reason = "The setup changed; reload the selected trade.";
        else if (trade.TradeType != request.StrategyKind) reason = "The strategy differs from the selected setup.";
        else if (order.Origin != CompositionOrigin.ManualUi || order.Status is not ("Draft" or "Opened" or "Rejected" or "Cancelled"))
            reason = "Only a settled manual order can be submitted.";
        if (reason is null && trade!.TradeState != "NewTrade")
        {
            var partialClose = !trade.PrimaryTrade && trade.TradeState == "OrderPartiallyFilled" && execution is not null
                && execution.TradeOrderId == new TradeOrderId(request.PortfolioId, request.FundId, trade.ExecutionOrderId)
                && execution.ExecutionAttemptId == trade.ExecutionAttemptId
                && execution.Status == OrderExecutionStatus.Cancelled && execution.PositionType == TradeOrderPositionType.Closing
                && execution.CumulativeFilledQuantity > 0 && execution.CumulativeFilledQuantity < execution.OrderQuantity;
            if (!partialClose) reason = "Only a new setup or a cancelled partially filled close can be submitted.";
        }
        var editable = reason is null;
        if (reason is null && (session is not { IsValid: true } || !(session.IsLiveTrading || developmentEmulator)))
            reason = "Order entry is unavailable in the current market session.";
        reason ??= preview.SubmitDisabledReason;
        return preview with { CanEdit = editable, CanSubmit = reason is null, SubmitDisabledReason = reason };
    }
}
