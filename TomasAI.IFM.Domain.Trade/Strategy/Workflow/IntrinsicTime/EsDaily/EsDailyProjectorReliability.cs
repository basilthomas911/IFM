using TomasAI.IFM.Application.EventProjector;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

/// <summary>New ES actors require durable post-commit effects even when legacy development projectors use transient lanes.</summary>
public static class EsDailyProjectorReliability
{
    public static EventProjectorReliabilityOptions For(string projectorName, EventProjectorReliabilityOptions? inherited)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectorName);
        return ((inherited ?? new()) with
        {
            FencedExecutionEnabled = true, TransactionalOutboxEnabled = true, BoundedRecoveryEnabled = true,
            DurableProjectorAllowlist = [projectorName]
        }).Validate();
    }
}
