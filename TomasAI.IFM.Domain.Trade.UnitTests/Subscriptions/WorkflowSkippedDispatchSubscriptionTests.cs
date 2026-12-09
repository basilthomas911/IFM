using Microsoft.Extensions.Logging;
using NSubstitute;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.TradeDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Identity;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.EventProjector;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Realtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RiskManager.Realtime;
using TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventProjector;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Subscriptions;

/// <summary>Actual workflow descriptor, mocked owning subscription boundary; no receipt/authentication is fabricated.</summary>
public sealed class WorkflowSkippedDispatchSubscriptionTests
{
    [Fact]
    public async Task Skipped_pipeline_still_joins_subscription_lifecycle_and_retries_owner_failures()
    {
        var db=Substitute.For<ITradeDbContext>();db.ProviderName.Returns("System.Data.Postgres");
        var factory=Substitute.For<IDbContextFactory>();factory.TradeDb.Returns(db);
        var actor=Substitute.For<IIntrinsicTimeStrategyWorkflowCommandContext>();
        actor.DbFactory.Returns(factory);actor.DbEventSource.Returns(Substitute.For<IEventSourceActorDbContext>());
        actor.DurableReplayQueue.Returns(Substitute.For<IDurableReplayQueue>());
        actor.Logger.Returns(Substitute.For<ILogger<IntrinsicTimeStrategyWorkflowCommandActor>>());
        var risk=Substitute.For<IWorkflowRiskProjection>();var subscriptions=Substitute.For<ICommittedCompositionSubscriptionProjector>();
        var projector=new IntrinsicTimeStrategyWorkflowEventProjector(actor,risk,subscriptions);
        var descriptor=projector.ProjectionDescriptors.Single(x=>x.SourceEventType==typeof(WorkflowStrategyStateUpdatedEvent));
        var source=IntrinsicTimeStrategyWorkflowCommandStateTests.CreateStartedSnapshotForQualification() with { SkipPipelineDispatch=true,EventId=922 };
        var context=new ProjectionExecutionContext(projector.ProjectorName,source.EventId,42,
            new EventProjectorEffectIdentity(projector.ProjectorName,source.EventId,EventProjectorEffectKind.TargetProjection),
            Guid.NewGuid(),EventProjectionIdempotencyStrategy.NaturalKeyMutation,CancellationToken.None,streamVersion:23);
        var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        subscriptions.ProjectCommittedAsync(source,context).Returns(async _=>{entered.TrySetResult();await release.Task;});
        var first=descriptor.ApplyAsync(source,context).AsTask();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));Assert.False(first.IsCompleted);
        release.SetException(new IOException("Owning subscription projection failed"));
        await Assert.ThrowsAsync<IOException>(()=>first);
        subscriptions.ProjectCommittedAsync(source,context).Returns(Task.CompletedTask);
        await descriptor.ApplyAsync(source,context);
        await subscriptions.Received(2).ProjectCommittedAsync(source,context);
        Assert.Empty(risk.ReceivedCalls());
        Assert.DoesNotContain(actor.ReceivedCalls(),call=>call.GetArguments().Any(arg=>arg is WorkflowStrategyStateUpdatedEvent));
        Assert.True(source.SkipPipelineDispatch);Assert.Equal(922,source.EventId);
    }
}
