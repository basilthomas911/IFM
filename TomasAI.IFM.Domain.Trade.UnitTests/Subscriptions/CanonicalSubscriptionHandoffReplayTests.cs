using MessagePack;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Execution;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Identity;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.State;
using TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Subscriptions;

public sealed class CanonicalSubscriptionHandoffReplayTests
{
    [Fact]
    public void Old_snapshot_then_original_workflow_marker_retains_newer_current_view_and_snapshot_bytes()
    {
        var latest=IntrinsicTimeStrategyWorkflowCommandStateTests.CreateStartedSnapshotForQualification() with { EventId=701 };
        var old=new IntrinsicTimeStrategyWorkflowStateSnapshottedEvent { Id=Guid.NewGuid(),Latest=latest,AppliedEventCount=1,
            Subject=new(ActorType.Event,"IntrinsicTimeStrategyWorkflow","StateSnapshotted",latest.EntityId.Format()) };
        var bytes=MessagePackSerializer.Serialize(old);
        var restored=new IntrinsicTimeStrategyWorkflowCommandState();
        Assert.True(restored.RestoreSnapshot(MessagePackSerializer.Deserialize<IntrinsicTimeStrategyWorkflowStateSnapshottedEvent>(bytes)));
        var before=MessagePackSerializer.Serialize(restored.CurrentView);
        var sourceBefore=MessagePackSerializer.Serialize(restored.LatestSource);
        var original=new StrategyWorkflowId(Guid.NewGuid()); Assert.NotEqual(latest.WorkflowId,original);
        var marker=new WorkflowSubscriptionOwnershipTransferredEvent { Id=Guid.NewGuid(),CommandId=Guid.NewGuid(),EventId=911,
            EntityId=latest.EntityId,WorkflowId=original,
            Proof=new() { AuthorizationEventLogId=121,AuthorizationEventId=Guid.NewGuid(),CanonicalEventLogId=811,
                CanonicalEventId=Guid.NewGuid(),PositionRouteGeneration=37,PositionSequence=901 },
            Subject=new(ActorType.Event,WorkflowSubscriptionOwnershipTransferredEvent.Actor,WorkflowSubscriptionOwnershipTransferredEvent.Verb,latest.EntityId.Format()) };
        Assert.True(restored.Apply(MessagePackSerializer.Deserialize<WorkflowSubscriptionOwnershipTransferredEvent>(MessagePackSerializer.Serialize(marker)),addEvent:false));
        Assert.Equal(before,MessagePackSerializer.Serialize(restored.CurrentView));
        Assert.Equal(sourceBefore,MessagePackSerializer.Serialize(restored.LatestSource));
        Assert.Equal(latest.WorkflowId,restored.CurrentView!.WorkflowId);
        Assert.Equal(latest.WorkflowRevision,restored.CurrentView.WorkflowRevision);
        Assert.Equal(bytes,MessagePackSerializer.Serialize(old));
        // Stream event metadata and the position generation/sequence are never
        // substituted for the current decision's revision or snapshot event.
        Assert.Equal(701,restored.LatestSource!.EventId);Assert.Equal(911,marker.EventId);
    }

    [Fact]
    public void Marker_for_foreign_entity_or_empty_workflow_is_rejected_without_mutating_the_view()
    {
        var latest=IntrinsicTimeStrategyWorkflowCommandStateTests.CreateStartedSnapshotForQualification();
        var state=new IntrinsicTimeStrategyWorkflowCommandState();Assert.True(state.Apply(latest,addEvent:false));
        var bytes=MessagePackSerializer.Serialize(state.CurrentView);
        var marker=new WorkflowSubscriptionOwnershipTransferredEvent { EntityId=latest.EntityId,WorkflowId=new(Guid.NewGuid()) };
        Assert.False(state.Apply(marker with { WorkflowId=default },addEvent:false));
        Assert.False(state.Apply(marker with { EntityId=new() },addEvent:false));
        Assert.Equal(bytes,MessagePackSerializer.Serialize(state.CurrentView));
    }
}
