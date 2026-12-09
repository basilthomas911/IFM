using MessagePack;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Queries;

[MessagePackObject(AllowPrivate = true)]
public sealed record GetSystemAdminBacktestingOperationQuery : IQuery<BacktestingRun>
{
    public const string Actor = "SystemAdminBacktestingRunQuery";
    public const string Verb = "GetSystemAdminBacktestingOperation";
    [Key(0)] public ActorSubject Subject { get; init; }
    [Key(1)] public BacktestingRunId EntityId { get; init; }
    [Key(2)] public Guid OperationId { get; init; }
    [IgnoreMember] IActorEntityId IQuery.EntityId => EntityId;
    [IgnoreMember] public int ErrorCode => 9351;
    [IgnoreMember] public string? QueryParams => null;
}
