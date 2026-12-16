using NSubstitute;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.MarketData.Subscriptions.Persistence;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Subscriptions;

public sealed class SingleActorWorkflowSubscriptionTests
{
    [Theory][InlineData(false,3)][InlineData(true,3)][InlineData(true,99)]
    public async Task Workflow_completion_releases_selected_contracts_only_after_the_actual_execution_owner_verifies_acceptance(bool verified,long projectionVersion)
    {
        var owner=Substitute.For<IEsDailyExecutionSubscriptionOwner>();
        var id=new TomasAI.IFM.Domain.Trade.Shared.StrategyWorkflowId(Guid.NewGuid());
        var entity=new TomasAI.IFM.Domain.Trade.Shared.IntrinsicTimeStrategyWorkflowEntityId();
        var workflow=new WorkflowStrategyStateUpdatedEvent { Id=Guid.NewGuid(),WorkflowId=id,WorkflowRevision=3,EntityId=entity,
            State=new() { WorkflowId=id,WorkflowRevision=3,EntityId=entity,ExecutionGrantId=Guid.NewGuid(),
                Status=WorkflowStrategyMachineStatus.Completed,Outcome=StrategyWorkflowOutcome.Completed } };
        owner.VerifyAsync(workflow,Arg.Any<CancellationToken>()).Returns(verified);
        var intent=Substitute.For<IDurableSubscriptionIntentStore>();
        intent.ReadAsync("IFM","GLBX.MDP3",Arg.Any<CancellationToken>()).Returns(new DurableSubscriptionSnapshot(1,"IFM","GLBX.MDP3",1,[]));
        var source=new CommittedCompositionSubscriptionSource(Substitute.For<IEventSourceActorDbContext>(),
            Substitute.For<ICommittedBusinessEventJournal>(),intent,Substitute.For<ICompositionRoutePlanStore>(),singleActor:owner);
        var fact=await source.ReadCommittedAsync(workflow,BusinessSubscriptionSourceKind.IntrinsicTimeWorkflow,projectionVersion,1,99,default);
        Assert.NotNull(fact);Assert.Equal(verified ? DurableAuthorityStatus.Terminal : DurableAuthorityStatus.Unknown,fact.Status);
        Assert.Equal(99,fact.SourceVersion);
        await owner.Received(1).VerifyAsync(workflow,Arg.Any<CancellationToken>());
        Assert.Empty(fact.Adds);
    }
}
