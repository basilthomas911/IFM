using MessagePack;
using TomasAI.IFM.Domain.Trade.Shared.Order.Execution;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Identity;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Execution;

/// <summary>References original committed authorization and canonical order/position evidence.
/// Position route generation/sequence remain in their own version domain.</summary>
[MessagePackObject]
public sealed record CanonicalSubscriptionHandoffProof
{
    [Key(0)] public int Version { get; init; } = 1;
    [Key(1)] public long AuthorizationEventLogId { get; init; }
    [Key(2)] public Guid AuthorizationEventId { get; init; }
    [Key(3)] public long CanonicalEventLogId { get; init; }
    [Key(4)] public Guid CanonicalEventId { get; init; }
    [Key(5)] public OrderExecutionId ExecutionId { get; init; }
    [Key(6)] public Guid PositionId { get; init; }
    [Key(7)] public long PositionRouteGeneration { get; init; }
    [Key(8)] public long PositionSequence { get; init; }
}

[MessagePackObject]
public sealed record TransferWorkflowSubscriptionOwnershipCommand : ICommand<IntrinsicTimeStrategyWorkflowEntityId>
{
    [IgnoreMember] public const string Actor = ExecuteIntrinsicTimeStrategyWorkflowCommand.Actor;
    [IgnoreMember] public const string Verb = "TransferWorkflowSubscriptionOwnership";
    [Key(0)] public Guid CommandId { get; init; }
    [Key(1)] public ActorSubject Subject { get; init; } = default!;
    [Key(2)] public bool PostEvents { get; init; } = true;
    [Key(3)] public IntrinsicTimeStrategyWorkflowEntityId EntityId { get; init; } = new();
    [Key(4)] public int ErrorCode { get; init; } = 21019;
    [Key(5)] public BoundedContextName RouteTo { get; init; } = BoundedContextName.IntrinsicTimeStrategyWorkflowBoundedContext;
    [Key(6)] public StrategyWorkflowId OriginalWorkflowId { get; init; }
    [Key(7)] public CanonicalSubscriptionHandoffProof Proof { get; init; } = new();
    [IgnoreMember] public string CommandName => nameof(TransferWorkflowSubscriptionOwnershipCommand);
    [IgnoreMember] public string StreamId => Subject.StreamId;
    [IgnoreMember] public string EventSource => $"{Actor}Actor";
    [IgnoreMember] public DateTime OriginatedOn => MessageOrigins.Get(this)?.OriginatedAtUtc.UtcDateTime ?? default;
    [IgnoreMember] public string OriginatedBy => "CanonicalSubscriptionOwnership";
}

[MessagePackObject]
public sealed record TransferOrderSubscriptionOwnershipCommand : ICommand<OrderExecutionId>
{
    [IgnoreMember] public const string Actor = OrderExecutionActorNames.Command;
    [IgnoreMember] public const string Verb = "TransferOrderSubscriptionOwnership";
    [Key(0)] public Guid CommandId { get; init; }
    [Key(1)] public ActorSubject Subject { get; init; } = default!;
    [Key(2)] public bool PostEvents { get; init; } = true;
    [Key(3)] public OrderExecutionId EntityId { get; init; }
    [Key(4)] public int ErrorCode { get; init; } = 24019;
    [Key(5)] public BoundedContextName RouteTo { get; init; } = BoundedContextName.OrderExecutionBoundedContext;
    [Key(6)] public CanonicalSubscriptionHandoffProof Proof { get; init; } = new();
    [IgnoreMember] public string CommandName => nameof(TransferOrderSubscriptionOwnershipCommand);
    [IgnoreMember] public string StreamId => Subject.StreamId;
    [IgnoreMember] public string EventSource => $"{Actor}Actor";
    [IgnoreMember] public DateTime OriginatedOn => MessageOrigins.Get(this)?.OriginatedAtUtc.UtcDateTime ?? default;
    [IgnoreMember] public string OriginatedBy => "CanonicalSubscriptionOwnership";
}

[MessagePackObject]
public sealed record WorkflowSubscriptionOwnershipTransferredEvent : IEvent<IntrinsicTimeStrategyWorkflowEntityId>, IRequireDurableProjection
{
    public const string Actor = "IntrinsicTimeStrategyWorkflow";
    public const string Verb = "SubscriptionOwnershipTransferred";
    [Key(0)] public ActorSubject Subject { get; init; }
    [Key(1)] public Guid Id { get; init; }
    [Key(2)] public IntrinsicTimeStrategyWorkflowEntityId EntityId { get; init; } = new();
    [Key(3)] public long EventId { get; init; }
    [Key(4)] public Guid CommandId { get; init; }
    [Key(5)] public string AggregateId { get; init; } = string.Empty;
    [Key(6)] public string EventSource { get; init; } = string.Empty;
    [Key(7)] public DateTime ReceivedOn { get; init; }
    [Key(8)] public StrategyWorkflowId WorkflowId { get; init; }
    [Key(9)] public CanonicalSubscriptionHandoffProof Proof { get; init; } = new();
    [IgnoreMember] public bool RequiresDurableProjection => true;
    [IgnoreMember] public DurableProjectionRequirement RequiredProjection => new("IntrinsicTimeStrategyWorkflowCommandActor", "IntrinsicTimeStrategyWorkflowEventProjector", EventProjectorStageType.ApplyProjection);
    [IgnoreMember] public string UserName => string.Empty;
    [IgnoreMember] public string EventName => nameof(WorkflowSubscriptionOwnershipTransferredEvent);
    [IgnoreMember] public EventType EventType => EventType.DomainEvent;
}

[MessagePackObject]
public sealed record OrderSubscriptionOwnershipTransferredEvent : IEvent<OrderExecutionId>, IRequireDurableProjection
{
    public const string Actor = "OrderExecutionEvent";
    public const string Verb = "SubscriptionOwnershipTransferred";
    [Key(0)] public ActorSubject Subject { get; init; }
    [Key(1)] public Guid Id { get; init; }
    [Key(2)] public OrderExecutionId EntityId { get; init; }
    [Key(3)] public long EventId { get; init; }
    [Key(4)] public Guid CommandId { get; init; }
    [Key(5)] public string AggregateId { get; init; } = string.Empty;
    [Key(6)] public string EventSource { get; init; } = string.Empty;
    [Key(7)] public DateTime ReceivedOn { get; init; }
    [Key(8)] public CanonicalSubscriptionHandoffProof Proof { get; init; } = new();
    [IgnoreMember] public bool RequiresDurableProjection => true;
    [IgnoreMember] public DurableProjectionRequirement RequiredProjection => new("OrderExecutionCommandActor", "OrderExecutionEventProjector", EventProjectorStageType.ApplyProjection);
    [IgnoreMember] public string UserName => string.Empty;
    [IgnoreMember] public string EventName => nameof(OrderSubscriptionOwnershipTransferredEvent);
    [IgnoreMember] public EventType EventType => EventType.DomainEvent;
}
