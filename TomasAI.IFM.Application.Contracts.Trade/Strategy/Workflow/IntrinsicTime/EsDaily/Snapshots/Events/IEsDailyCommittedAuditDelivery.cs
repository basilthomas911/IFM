using TomasAI.IFM.Shared.EventSourcing;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;
public interface IEsDailyCommittedAuditDelivery
{
    ValueTask PublishAsync(DomainEventCollection committed,CancellationToken cancellationToken=default);
}
