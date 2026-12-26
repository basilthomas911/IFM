using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;
using TomasAI.IFM.Shared.EventSourcing;
namespace TomasAI.IFM.Application.EventProjector;
/// <summary>Uses the existing started projector's normal non-durable delivery path for committed audit sources.</summary>
public sealed class EsDailyAuditProjectorDelivery(IEventProjector projector):IEsDailyCommittedAuditDelivery
{
    public ValueTask PublishAsync(DomainEventCollection committed,CancellationToken cancellationToken=default)
    {
        cancellationToken.ThrowIfCancellationRequested();return projector.DomainEventsProjectionAsync(committed);
    }
}
