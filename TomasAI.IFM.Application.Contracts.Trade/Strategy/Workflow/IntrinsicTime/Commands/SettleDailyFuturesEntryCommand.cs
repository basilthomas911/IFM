using MessagePack;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Identity;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Commands;

/// <summary>Settles a durable opening observation, or verifies a historical pre-order failure. Not a decision operator.</summary>
[MessagePackObject]
public sealed record SettleDailyFuturesEntryCommand : ICommand<IntrinsicTimeStrategyWorkflowEntityId>
{
    [IgnoreMember] public const string Actor = ExecuteIntrinsicTimeStrategyWorkflowCommand.Actor;
    [IgnoreMember] public const string Verb = "SettleDailyFuturesEntry";
    [Key(0)] public Guid CommandId { get; init; }
    [Key(1)] public ActorSubject Subject { get; init; } = default!;
    [Key(2)] public bool PostEvents { get; init; } = true;
    [Key(3)] public IntrinsicTimeStrategyWorkflowEntityId EntityId { get; init; } = new();
    [Key(4)] public int ErrorCode { get; init; } = 21018;
    [Key(5)] public BoundedContextName RouteTo { get; init; } = BoundedContextName.IntrinsicTimeStrategyWorkflowBoundedContext;
    [Key(6)] public StrategyWorkflowId OpeningWorkflowId { get; init; }
    [Key(7)] public Guid DcTriggerId { get; init; }
    [Key(8)] public Guid SourceEventId { get; init; }
    [Key(9)] public bool HasFills { get; init; }
    [Key(10)] public bool Terminal { get; init; }
    [Key(11)] public bool ConfirmedZeroFillCancellation { get; init; }
    [Key(12)] public bool VerifyHistoricalPreOrderFailure { get; init; }
    [IgnoreMember] public string CommandName => nameof(SettleDailyFuturesEntryCommand);
    [IgnoreMember] public string StreamId => Subject.StreamId;
    [IgnoreMember] public string EventSource => $"{Actor}Actor";
    [IgnoreMember] public DateTime OriginatedOn => MessageOrigins.Get(this)?.OriginatedAtUtc.UtcDateTime ?? default;
    [IgnoreMember] public string OriginatedBy => "DailyFuturesEntrySettlement";
}
