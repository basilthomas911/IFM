using System.Reflection;
using System.Text.Json;
using MessagePack;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Order.Execution;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Execution;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Identity;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Subscriptions;

public sealed class CanonicalSubscriptionHandoffWireTests
{
    static CanonicalSubscriptionHandoffProof Proof => new() { AuthorizationEventLogId = 701,
        AuthorizationEventId = Guid.NewGuid(), CanonicalEventLogId = 911, CanonicalEventId = Guid.NewGuid(),
        ExecutionId = new(new(101,701,1),Guid.NewGuid()), PositionId = Guid.NewGuid(), PositionRouteGeneration = 37, PositionSequence = 901 };

    [Fact]
    public void Proof_preserves_distinct_committed_and_position_version_domains_in_both_codecs()
    {
        var proof = Proof;
        Assert.Equal(proof, MessagePackSerializer.Deserialize<CanonicalSubscriptionHandoffProof>(MessagePackSerializer.Serialize(proof)));
        Assert.Equal(proof, JsonSerializer.Deserialize<CanonicalSubscriptionHandoffProof>(JsonSerializer.Serialize(proof)));
        var order = proof with { PositionId = Guid.Empty, PositionRouteGeneration = 0, PositionSequence = 0 };
        Assert.Equal(order, MessagePackSerializer.Deserialize<CanonicalSubscriptionHandoffProof>(MessagePackSerializer.Serialize(order)));
        Assert.Equal(37,proof.PositionRouteGeneration); Assert.Equal(901,proof.PositionSequence);
        Assert.Equal(701,proof.AuthorizationEventLogId); Assert.Equal(911,proof.CanonicalEventLogId);
    }

    [Fact]
    public void Every_new_contract_uses_a_permanent_consecutive_numeric_layout()
    {
        foreach (var type in new[] { typeof(CanonicalSubscriptionHandoffProof),typeof(TransferWorkflowSubscriptionOwnershipCommand),
            typeof(TransferOrderSubscriptionOwnershipCommand),typeof(WorkflowSubscriptionOwnershipTransferredEvent),typeof(OrderSubscriptionOwnershipTransferredEvent) })
        {
            var keys=type.GetProperties().Select(p=>p.GetCustomAttribute<KeyAttribute>()?.IntKey).Where(k=>k.HasValue).Select(k=>k!.Value).Order().ToArray();
            Assert.Equal(Enumerable.Range(0,keys.Length),keys);
            Assert.Equal(type==typeof(CanonicalSubscriptionHandoffProof)?9:type==typeof(TransferWorkflowSubscriptionOwnershipCommand)?8:
                type==typeof(TransferOrderSubscriptionOwnershipCommand)?7:type==typeof(WorkflowSubscriptionOwnershipTransferredEvent)?10:9,keys.Length);
        }
    }

    [Fact]
    public void Commands_and_durable_marker_events_roundtrip_original_owner_and_exact_proof()
    {
        var proof=Proof;var workflow=new StrategyWorkflowId(Guid.NewGuid());var entity=new IntrinsicTimeStrategyWorkflowEntityId();
        var workflowCommand=new TransferWorkflowSubscriptionOwnershipCommand { CommandId=Guid.NewGuid(),EntityId=entity,OriginalWorkflowId=workflow,Proof=proof,
            Subject=new(ActorType.Command,TransferWorkflowSubscriptionOwnershipCommand.Actor,TransferWorkflowSubscriptionOwnershipCommand.Verb,entity.Format()) };
        var orderCommand=new TransferOrderSubscriptionOwnershipCommand { CommandId=Guid.NewGuid(),EntityId=proof.ExecutionId,Proof=proof,
            Subject=new(ActorType.Command,TransferOrderSubscriptionOwnershipCommand.Actor,TransferOrderSubscriptionOwnershipCommand.Verb,proof.ExecutionId.Format()) };
        Assert.Equal(workflow,Roundtrip(workflowCommand).OriginalWorkflowId);Assert.Equal(proof,Roundtrip(workflowCommand).Proof);
        Assert.Equal(proof.ExecutionId,Roundtrip(orderCommand).EntityId);Assert.Equal(proof,Roundtrip(orderCommand).Proof);
        Assert.Equal(BoundedContextName.OrderExecutionBoundedContext,orderCommand.RouteTo);
        var owner=new WorkflowSubscriptionOwnershipTransferredEvent { Id=Guid.NewGuid(),EntityId=entity,WorkflowId=workflow,Proof=proof,
            Subject=new(ActorType.Event,WorkflowSubscriptionOwnershipTransferredEvent.Actor,WorkflowSubscriptionOwnershipTransferredEvent.Verb,entity.Format()) };
        var order=new OrderSubscriptionOwnershipTransferredEvent { Id=Guid.NewGuid(),EntityId=proof.ExecutionId,Proof=proof,
            Subject=new(ActorType.Event,OrderSubscriptionOwnershipTransferredEvent.Actor,OrderSubscriptionOwnershipTransferredEvent.Verb,proof.ExecutionId.Format()) };
        Assert.Equal(workflow,Roundtrip(owner).WorkflowId);Assert.Equal(proof,Roundtrip(owner).Proof);Assert.Equal(proof,Roundtrip(order).Proof);
        Assert.True(owner.RequiresDurableProjection);Assert.True(order.RequiresDurableProjection);
        Assert.Equal("IntrinsicTimeStrategyWorkflowCommandActor",owner.RequiredProjection.ActorName);
        Assert.Equal("OrderExecutionCommandActor",order.RequiredProjection.ActorName);
    }

    static T Roundtrip<T>(T value) => MessagePackSerializer.Deserialize<T>(MessagePackSerializer.Serialize(value));
}
