using MessagePack;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Reference.Shared.ParameterSets;

[MessagePackObject]
public readonly record struct EsDailyDeploymentId([property: Key(0)] Guid Value) : IActorEntityId
{
    public string Format() => Value.ToString("N");
}
public enum EsDailyDeploymentPhase { Requested, GuardCalculated, ChildrenPublished, PortfolioPublished, Assigned, Activated }

/// <summary>An explicit deployment request. No default provisioning or actor constructor creates one.</summary>
[MessagePackObject]
public sealed record EsDailyDeploymentRequest
{
    [Key(0)] public EsDailySessionEntityId SessionId { get; init; }
    [Key(1)] public EsDailyPortfolioParameterSet Portfolio { get; init; } = default!;
    [Key(2)] public EsDailyStrategyParameterSet[] Strategies { get; init; } = [];
    [Key(3)] public EsDailyFailureFilterParameterSet Filter { get; init; } = default!;
    [Key(4)] public Guid GuardSetId { get; init; }
    [Key(5)] public int GuardVersion { get; init; }
    [Key(6)] public CalculateEsDailyGuardCommand GuardCalculation { get; init; } = default!;
    [Key(7)] public EsDailySessionActivation Activation { get; init; } = default!;
    [Key(8)] public long ExpectedAssignmentRevision { get; init; }
    /// <summary>Explicit initial authoring request; ordinary monthly renewal never provisions execution policy graphs.</summary>
    [Key(9)] public bool PublishExecutionCatalog { get; init; }
    [Key(10)] public EsDailyPreparedDeploymentConfiguration? PreparedConfiguration { get; init; }
}

[MessagePackObject]
public sealed record EsDailyDeploymentReceipt
{
    [Key(0)] public EsDailyDeploymentPhase Phase { get; init; }
    [Key(1)] public EsDailyGuardSnapshot? Guard { get; init; }
    [Key(2)] public ParameterVersionRef[] Children { get; init; } = [];
    [Key(3)] public ParameterVersionRef? Portfolio { get; init; }
    [Key(4)] public Guid AssignmentId { get; init; }
    [Key(5)] public long AssignmentRevision { get; init; }
    [Key(6)] public long SessionRevision { get; init; }
    [Key(7)] public EsDailySessionActivation? Activation { get; init; }
    /// <summary>Explicit committed compatibility intent; never inferred while verifying or constructing a deployment.</summary>
    [Key(8)] public bool MarketPermissionPreparationRequested { get; init; }
    [Key(9)] public int MarketPermissionVersion { get; init; }
}

[MessagePackObject]
public sealed record EsDailyDeploymentOperation([property: Key(0)] Guid CommandId, [property: Key(1)] string Hash);
[MessagePackObject]
public sealed record EsDailyDeploymentDefinition([property: Key(0)] EsDailyDeploymentId Id, [property: Key(1)] long Revision,
    [property: Key(2)] EsDailyDeploymentRequest Request, [property: Key(3)] EsDailyDeploymentReceipt Receipt,
    [property: Key(4)] EsDailyDeploymentOperation[] Operations);

[MessagePackObject]
public sealed record BeginEsDailyDeploymentCommand : ICommand<EsDailyDeploymentId>
{
    public const string Actor = "EsDailyDeploymentCommand";
    public const string Verb = "BeginEsDailyDeployment";
    [Key(0)] public Guid CommandId { get; init; }
    [Key(1)] public ActorSubject Subject { get; init; }
    [Key(2)] public bool PostEvents { get; init; } = true;
    [Key(3)] public EsDailyDeploymentId EntityId { get; init; }
    [Key(4)] public int ErrorCode { get; init; } = 33910;
    [Key(5)] public BoundedContextName RouteTo { get; init; } = BoundedContextName.StrategyConfigurationBoundedContext;
    [Key(6)] public EsDailyDeploymentRequest Request { get; init; } = default!;
    [IgnoreMember] public string CommandName => nameof(BeginEsDailyDeploymentCommand);
    [IgnoreMember] public string StreamId => Subject.StreamId;
    [IgnoreMember] public string EventSource => Actor;
    [IgnoreMember] public DateTime OriginatedOn => MessageOrigins.Get(this)?.OriginatedAtUtc.UtcDateTime ?? default;
    [IgnoreMember] public string OriginatedBy => Actor;
}

[MessagePackObject]
public sealed record AdvanceEsDailyDeploymentCommand : ICommand<EsDailyDeploymentId>
{
    public const string Actor = BeginEsDailyDeploymentCommand.Actor;
    public const string Verb = "AdvanceEsDailyDeployment";
    [Key(0)] public Guid CommandId { get; init; }
    [Key(1)] public ActorSubject Subject { get; init; }
    [Key(2)] public bool PostEvents { get; init; } = true;
    [Key(3)] public EsDailyDeploymentId EntityId { get; init; }
    [Key(4)] public int ErrorCode { get; init; } = 33911;
    [Key(5)] public BoundedContextName RouteTo { get; init; } = BoundedContextName.StrategyConfigurationBoundedContext;
    [Key(6)] public long ExpectedRevision { get; init; }
    [Key(7)] public EsDailyDeploymentReceipt Receipt { get; init; } = default!;
    [IgnoreMember] public string CommandName => nameof(AdvanceEsDailyDeploymentCommand);
    [IgnoreMember] public string StreamId => Subject.StreamId;
    [IgnoreMember] public string EventSource => Actor;
    [IgnoreMember] public DateTime OriginatedOn => MessageOrigins.Get(this)?.OriginatedAtUtc.UtcDateTime ?? default;
    [IgnoreMember] public string OriginatedBy => Actor;
}

[MessagePackObject]
public sealed record ResumeEsDailyDeploymentCommand : ICommand<EsDailyDeploymentId>
{
    public const string Actor = BeginEsDailyDeploymentCommand.Actor;
    public const string Verb = "ResumeEsDailyDeployment";
    [Key(0)] public Guid CommandId { get; init; }
    [Key(1)] public ActorSubject Subject { get; init; }
    [Key(2)] public bool PostEvents { get; init; } = true;
    [Key(3)] public EsDailyDeploymentId EntityId { get; init; }
    [Key(4)] public int ErrorCode { get; init; } = 33912;
    [Key(5)] public BoundedContextName RouteTo { get; init; } = BoundedContextName.StrategyConfigurationBoundedContext;
    [Key(6)] public long ExpectedRevision { get; init; }
    /// <summary>Explicitly reconcile the exact published market-permission profiles without reassigning/reactivating.</summary>
    [Key(7)] public bool PrepareMarketPermissions { get; init; }
    [IgnoreMember] public string CommandName => nameof(ResumeEsDailyDeploymentCommand);
    [IgnoreMember] public string StreamId => Subject.StreamId;
    [IgnoreMember] public string EventSource => Actor;
    [IgnoreMember] public DateTime OriginatedOn => MessageOrigins.Get(this)?.OriginatedAtUtc.UtcDateTime ?? default;
    [IgnoreMember] public string OriginatedBy => Actor;
}

[MessagePackObject]
public sealed record EsDailyDeploymentStateSnapshottedEvent : IEvent<EsDailyDeploymentId>
{
    public const string Actor = "EsDailyDeployment";
    public const string Verb = "StateSnapshotted";
    [Key(0)] public ActorSubject Subject { get; init; }
    [Key(1)] public Guid Id { get; init; }
    [Key(2)] public EsDailyDeploymentId EntityId { get; init; }
    [Key(3)] public long EventId { get; init; }
    [Key(4)] public Guid CommandId { get; init; }
    [Key(5)] public string AggregateId { get; init; } = "";
    [Key(6)] public string EventSource { get; init; } = "";
    [Key(7)] public DateTime ReceivedOn { get; init; }
    [Key(8)] public EsDailyDeploymentDefinition Definition { get; init; } = default!;
    /// <summary>Profile-only completion must not resume historical assignment or session activation.</summary>
    [Key(9)] public bool MarketPermissionPreparationOnly { get; init; }
    [IgnoreMember] public string UserName => "";
    [IgnoreMember] public string EventName => nameof(EsDailyDeploymentStateSnapshottedEvent);
    [IgnoreMember] public EventType EventType => EventType.DomainEvent;
}

public interface IEsDailyDeploymentEffects
{
    void DemandPreparedConfiguration(EsDailyDeploymentRequest request)
    { if(request.PreparedConfiguration is not null)throw new InvalidOperationException("ES_DAILY.PREPARED_DEPLOYMENT.NOT_ADMITTED"); }
    bool DeferActivation(EsDailyDeploymentDefinition current) => false;
    Task<EsDailyDeploymentReceipt> StepAsync(EsDailyDeploymentDefinition current, CancellationToken token);
    Task<bool> VerifyAsync(EsDailyDeploymentDefinition current, EsDailyDeploymentReceipt receipt, CancellationToken token);
    Task<bool> VerifyMarketPermissionPreparationAsync(EsDailyDeploymentDefinition current, CancellationToken token)
        => Task.FromResult(false);
}

/// <summary>Run-owned preparation can hold an assigned deployment before any session is activated.</summary>
public interface IEsDailyDeploymentActivationGate
{
    bool DeferActivation(EsDailyDeploymentDefinition current);
}

[MessagePackObject]
public sealed record EsDailyPreparedDeploymentConfiguration(
 [property: Key(0)] Guid RunId, [property: Key(1)] long ControlGeneration,
 [property: Key(2)] Guid ClockGeneration, [property: Key(3)] string ResourceScopeSha256,
 [property: Key(4)] string CaseSha256, [property: Key(5)] string PreparedDataSha256,
 [property: Key(6)] EsDailyMorningGuardParameterSet Guard);
/// <summary>Actual run-owned candidate capability, never a request-provided approval.</summary>
public interface IEsDailyPreparedDeploymentScope
{
 void RequireCurrent(EsDailyDeploymentRequest request);
}
