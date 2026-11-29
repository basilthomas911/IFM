using TomasAI.IFM.Domain.Portfolio.Shared.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared;

namespace TomasAI.IFM.Domain.Portfolio.Fund;

/// <summary>Business rules shared by action reads and authoritative manual-order commands.</summary>
public static class FundOrderActionPolicy
{
    public static string? ManualOrderReason(FundOrderProjectionReadModel order) =>
        order.Origin != CompositionOrigin.ManualUi ? "Automated orders are read-only." :
        order.Status is not ("Draft" or "Opened" or "Rejected" or "Cancelled") ? "Only a settled manual order can be changed." : null;

    public static string? RemoveTradeReason(FundOrderProjectionReadModel order, IReadOnlyList<FundOrderTradeProjectionReadModel> trades, FundOrderTradeProjectionReadModel trade)
    {
        if (ManualOrderReason(order) is { } reason) return reason;
        // Released cancellation/rejection is authoritative no-fill evidence.
        // Zero identifiers alone never make a filled, partial or active trade removable.
        if (trade.TradeState is not ("NewTrade" or "Rejected" or "OrderCancelled")
            || trade.ExecutionOrderId != 0 || trade.ExecutionTradeId != 0 || trade.TradeDate is not null)
            return "The trade has fills, active execution, or unsettled execution evidence.";
        return trades.Count == 1 || (!trade.PrimaryTrade && trades.Count == 2
            && trades.Any(x => x.PrimaryTrade && x.TradeState == "Open"))
            ? null : "The trade participates in a dependent closing pair.";
    }

    public static string? ChangeTradeReason(FundOrderProjectionReadModel order, FundOrderTradeProjectionReadModel trade) =>
        ManualOrderReason(order) ?? (trade.TradeState != "NewTrade" || trade.ExecutionAttemptId != Guid.Empty
            || trade.ExecutionOrderId != 0 || trade.ExecutionTradeId != 0 || trade.TradeDate is not null
            ? "Only a new trade without execution evidence can be changed." : null);

    public static string? DeleteOrderReason(FundOrderProjectionReadModel order, IReadOnlyList<FundOrderTradeProjectionReadModel> trades) =>
        ManualOrderReason(order) ?? (trades.Count > 1 || trades.Any(x => x.TradeState != "NewTrade"
            || x.ExecutionOrderId != 0 || x.ExecutionTradeId != 0 || x.TradeDate is not null)
            ? "Only an empty order or one inactive new trade can be deleted." : null);

    public static string? AddTradeReason(FundOrderProjectionReadModel order, IReadOnlyList<FundOrderTradeProjectionReadModel> trades) =>
        ManualOrderReason(order) ?? (trades.Count == 0 || trades.Count == 1 && trades[0].PrimaryTrade
            && trades[0].TradeState is "TradeToOpen" or "Open" ? null : "An opening trade must be established before adding its closing trade.");

    public static FundOrderTradeActionsReadModel Evaluate(int portfolio, int fund, FundOrderProjectionReadModel? order,
        IReadOnlyList<FundOrderTradeProjectionReadModel> trades, int tradeId, string? mutationDenied = null)
    {
        var trade = trades.SingleOrDefault(x => x.TradeId == tradeId);
        string? Mutation(string? reason) => mutationDenied ?? reason;
        FundTradeActionEligibility Decision(string? reason) => new() { Enabled = reason is null, Reason = reason };
        return new()
        {
            PortfolioId = portfolio, FundId = fund, OrderId = order?.OrderId ?? 0, TradeId = tradeId,
            OrderVersion = order?.AggregateVersion ?? 0, TradeVersion = trade?.AggregateVersion ?? 0,
            Actions = new(StringComparer.Ordinal)
            {
                ["canCreateOrder"] = Decision(Mutation(null)),
                ["canRemoveOrder"] = Decision(Mutation(order is null ? "Select an order." : DeleteOrderReason(order, trades))),
                ["canAddTrade"] = Decision(Mutation(order is null ? "Select an order." : AddTradeReason(order, trades))),
                ["canChangeTrade"] = Decision(Mutation(order is null || trade is null ? "Select a trade." : ChangeTradeReason(order, trade))),
                ["canRemoveTrade"] = Decision(Mutation(order is null || trade is null ? "Select a trade." : RemoveTradeReason(order, trades, trade))),
                ["canLoadTrade"] = Decision(trade?.TradeState is "Open" or "Closed" ? null : "Only an established Open or Closed trade can be loaded."),
            }
        };
    }
}
