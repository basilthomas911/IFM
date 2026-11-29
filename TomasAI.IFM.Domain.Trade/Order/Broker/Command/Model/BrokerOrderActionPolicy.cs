using TomasAI.IFM.Domain.Trade.Shared.Order.Broker;
using TomasAI.IFM.Domain.Trade.Shared;

namespace TomasAI.IFM.Domain.Trade.Order.Broker.Command.Model;

/// <summary>Shared eligibility for broker reads and authoritative mutation commands.</summary>
public static class BrokerOrderActionPolicy
{
    public static string? CancelReason(BrokerOrderDefinition? order)
    {
        if (order is null) return "BrokerOrder.NOT_FOUND";
        if (order.PendingMutation != BrokerMutationKind.Unknown || order.Status is not
            (BrokerOrderStatus.Dispatched or BrokerOrderStatus.Working or BrokerOrderStatus.PartiallyFilled))
            return $"BrokerOrder.CANCEL.INVALID_STATE;{order.Status}";
        return order.BrokerRevision <= 0 ? "BrokerOrder.CANCEL.BROKER_REVISION_UNKNOWN" : null;
    }

    public static string? UpdateReason(BrokerOrderDefinition? order)
    {
        var reason = CancelReason(order)?.Replace(".CANCEL.", ".UPDATE.", StringComparison.Ordinal);
        if (reason is not null) return reason;
        var components = order!.Order.Components.Where(c => c.ComponentId == order.Id.ComponentId).ToArray();
        if (components.Length != 1) return "BrokerOrder.UPDATE.COMPONENT_NOT_FOUND";
        var c = components[0];
        return c.TickIncrement is not > 0 || c.MinimumSignedNetDebitLimit is null || c.MaximumSignedNetDebitLimit is null
            || c.MinimumSignedNetDebitLimit > c.MaximumSignedNetDebitLimit ? "BrokerOrder.UPDATE.OUTSIDE_APPROVED_ENVELOPE" : null;
    }

    public static BrokerOrderDefinition ForRead(BrokerOrderDefinition order, OrderExecutionDefinition? execution = null)
    {
        var update = UpdateReason(order);
        var cancel = CancelReason(order);
        if (execution?.Status is OrderExecutionStatus.Filled or OrderExecutionStatus.Cancelled or OrderExecutionStatus.Rejected)
            update = cancel = "The execution attempt is terminal.";
        return order with { CanUpdate = update is null, CanCancel = cancel is null,
            UpdateDisabledReason = update, CancelDisabledReason = cancel };
    }

    public static string? LimitPriceReason(BrokerOrderDefinition order, decimal price)
    {
        if (UpdateReason(order) is { } reason) return reason;
        var component = order.Order.Components.Single(c => c.ComponentId == order.Id.ComponentId);
        return price < component.MinimumSignedNetDebitLimit || price > component.MaximumSignedNetDebitLimit
            || decimal.Remainder(price, component.TickIncrement!.Value) != 0m ? "BrokerOrder.UPDATE.OUTSIDE_APPROVED_ENVELOPE" : null;
    }
}
