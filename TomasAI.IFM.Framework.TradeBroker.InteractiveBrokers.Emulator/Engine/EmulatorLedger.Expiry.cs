using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Framework.TradeBroker.Contracts;

namespace TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

public sealed partial class EmulatorLedger
{
    readonly Dictionary<string, string> scheduledOrderExpiries = new(StringComparer.Ordinal);

    void ScheduleOrderExpiry(string brokerOrderId)
    {
        if (_clock is not IBacktestingOrderExpiryScheduler scheduler || _transactionDepth != 0
            || !_orders.TryGetValue(brokerOrderId, out var order) || order.Filled || order.Cancelled
            || order.Request.ValidUntilUtc <= _clock.UtcNow) return;
        var hash = Fingerprint(order.Request);
        if (scheduledOrderExpiries.TryGetValue(brokerOrderId, out var prior))
        {
            if (prior != hash) throw new InvalidOperationException("EM.EXPIRY.ORDER_IDENTITY_CHANGED");
            return;
        }
        var id = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"EmulatorOrderExpiry.v1/{AccountAlias}/{brokerOrderId}/{hash}"))[..16]);
        scheduler.ScheduleOrderExpiry(id, order.Request.ValidUntilUtc, () =>
        {
            lock (_sync)
            {
                Transact(() =>
                {
                    if (!_orders.TryGetValue(brokerOrderId, out var current) || Fingerprint(current.Request) != hash)
                        throw new InvalidOperationException("EM.EXPIRY.ORDER_IDENTITY_CHANGED");
                    return ExpireOrder(current);
                });
            }
        });
        scheduledOrderExpiries.Add(brokerOrderId, hash);
    }

    bool ExpireOrder(OrderState order)
    {
        if (order.Filled || order.Cancelled || _clock.UtcNow < order.Request.ValidUntilUtc) return false;
        order.Cancelled = true;
        Append("Expired", order.Request.BrokerOrderId, order.Request.OperationId);
        CommitAndPublish(new FrameworkBrokerObservation
        {
            Kind = FrameworkObservationKind.Cancelled,
            ObservationId = ObservationId("expired", order.Request.BrokerOrderId, _sequence),
            AccountAlias = AccountAlias, BrokerOrderId = order.Request.BrokerOrderId,
            OperationId = order.Request.OperationId, ComponentId = order.Request.ComponentId,
            OrderRevision = order.Revision, SourceEpoch = _generation, SourceSequence = _sequence,
            OccurredAtUtc = _clock.UtcNow, Category = "EM.ORDER.EXPIRED",
            Detail = "Approved execution deadline reached; remaining order cancelled without a fill.",
            ExecutionFinal = true
        });
        return true;
    }

    void ExpireWorkingOrders()
    {
        foreach (var order in _orders.Values) ExpireOrder(order);
    }
}
