using TomasAI.IFM.Application.Backtesting.CaseSupervision;
namespace Ifm.SnapshotFinancialCausality;
public sealed record FinancialCausalTransportLimits(int DispatcherCount, int DispatcherCapacity, int SubscriptionCapacity,
    int MaxAckPending, int MaxMessages, int ThresholdMessages)
{
    public void Validate(SupervisionProfile resources)
    {
        if (DispatcherCount < 1 || DispatcherCount > resources.InFlight || DispatcherCapacity < 1
            || SubscriptionCapacity < 1 || MaxAckPending < 1 || MaxMessages < 1 || ThresholdMessages < 1
            || (long)DispatcherCount * DispatcherCapacity > resources.QueueItems
            || SubscriptionCapacity > resources.QueueItems || MaxAckPending > resources.QueueItems
            || MaxMessages > MaxAckPending || ThresholdMessages > MaxMessages)
            throw new InvalidDataException("NORMAL.AUDIT_PROBE.FINITE_TRANSPORT_LIMITS");
    }
}

