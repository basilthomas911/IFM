using MessagePack;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Commands;

[MessagePackObject]
public sealed record RecordSystemAdminBacktestingRunPreparationCommand : IBacktestingRunCommand
{
    public const string Actor = "SystemAdminBacktestingRunCommand";
    public const string Verb = "RecordSystemAdminBacktestingRunPreparation";
    [Key(0)] public Guid CommandId { get; init; }
    [Key(1)] public ActorSubject Subject { get; init; } = default!;
    [Key(2)] public BacktestingRunId EntityId { get; init; }
    [Key(3)] public long ExpectedRevision { get; init; }
    [Key(4)] public long Generation { get; init; }
    [Key(5)] public string EvidenceSha256 { get; init; } = "";
    [Key(6)] public string Detail { get; init; } = "";
    [Key(7)] public DateTimeOffset RequestedAtUtc { get; init; }
    [IgnoreMember] public string CommandName => nameof(RecordSystemAdminBacktestingRunPreparationCommand);
    [IgnoreMember] public string StreamId => Subject.StreamId;
    [IgnoreMember] public string EventSource => Actor;
    [IgnoreMember] public int ErrorCode => 9350;
    [IgnoreMember] public BoundedContextName RouteTo => BoundedContextName.SystemAdminBoundedContext;
}
