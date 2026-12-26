using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.EventProjector;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.EventProjector;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Realtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RiskManager.Realtime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

public sealed class DescriptorTests
{
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 7)]
    public void ActualNormalProjectorAdvertisesExactlyItsConstructedDescriptorsAndPassesStartupMapValidation(bool auditEnabled, int count)
    {
        var actor = Substitute.For<IIntrinsicTimeStrategyWorkflowCommandContext>();
        var source = Substitute.For<IEventSourceActorDbContext>();
        actor.DbEventSource.Returns(source);
        actor.DurableReplayQueue.Returns(Substitute.For<IDurableReplayQueue>());
        actor.Logger.Returns(NullLogger<IntrinsicTimeStrategyWorkflowCommandActor>.Instance);
        var container = Substitute.For<IContainerInstance>();
        container.Resolve<EsDailyCanonicalLimits>().Returns(new EsDailyCanonicalLimits(128, 1048576, 100000));
        actor.Container.Returns(container);
        var transaction = Substitute.For<IPostgresEventTransaction>();
        var risk = Substitute.For<IWorkflowRiskProjection>();
        var subscriptions = Substitute.For<ICommittedCompositionSubscriptionProjector>();
        var projector = new IntrinsicTimeStrategyWorkflowEventProjector(actor, risk, subscriptions, transactions: auditEnabled ? transaction : null);
        Assert.Equal(count, projector.ProjectionDescriptors.Count);
        Assert.Equal(count, projector.ProjectedEventTypes.Count);
        Assert.True(projector.ProjectionDescriptors.Select(d => d.SourceEventType).ToHashSet().SetEquals(projector.ProjectedEventTypes));
        // The exact BaseEventProjector startup validation only; no StartAsync/workers/transport.
        var map = typeof(BaseEventProjector<IntrinsicTimeStrategyWorkflowCommandActor>).GetMethod("GetDescriptorMap", BindingFlags.NonPublic | BindingFlags.Instance)!;
        Assert.NotNull(map.Invoke(projector, null));
        if (auditEnabled)
        {
            var audit = projector.ProjectionDescriptors.Where(d => typeof(EsDailyAuditEvent).IsAssignableFrom(d.SourceEventType)).ToArray();
            Assert.Equal(5, audit.Length);
            Assert.All(audit, d => Assert.False(d.UseDurableReplay));
        }
        Assert.Empty(transaction.ReceivedCalls());
        Assert.Empty(risk.ReceivedCalls());
        Assert.Empty(subscriptions.ReceivedCalls());
    }
}
