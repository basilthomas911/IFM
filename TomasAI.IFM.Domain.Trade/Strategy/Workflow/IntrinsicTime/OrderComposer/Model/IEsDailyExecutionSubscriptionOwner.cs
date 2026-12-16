using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Events;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model;

public interface IEsDailyExecutionSubscriptionOwner
{
    Task<bool> VerifyAsync(WorkflowStrategyStateUpdatedEvent workflow,CancellationToken token);
}
