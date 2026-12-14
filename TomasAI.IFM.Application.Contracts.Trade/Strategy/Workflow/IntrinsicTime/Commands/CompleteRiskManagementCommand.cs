using TomasAI.IFM.Domain.Trade.Shared;
using MessagePack;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Identity;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Commands;

/// <summary>Records the completed Risk Management pipeline result.</summary>
[MessagePackObject(AllowPrivate = true)]
public sealed record CompleteRiskManagementCommand : ICommand<IntrinsicTimeStrategyWorkflowEntityId>
{
    /// <summary>Workflow Command actor name.</summary>
    [IgnoreMember] public const string Actor = "IntrinsicTimeStrategyWorkflowCommand";
    /// <summary>Command verb.</summary>
    [IgnoreMember] public const string Verb = "CompleteRiskManagement";
    /// <summary>Stable command error identifier.</summary>
    [IgnoreMember] public const int ErrorId = 21006;

    /// <summary>Gets the unique command identity.</summary>
    [Key(0)] public Guid CommandId { get; init; }
    /// <summary>Gets the workflow actor subject.</summary>
    [Key(1)] public ActorSubject Subject { get; init; }
    /// <summary>Gets whether committed domain events should be projected.</summary>
    [Key(2)] public bool PostEvents { get; init; }
    /// <summary>Gets the workflow routing entity identity.</summary>
    [Key(3)] public IntrinsicTimeStrategyWorkflowEntityId EntityId { get; init; }
    /// <summary>Gets the command error identifier.</summary>
    [Key(4)] public int ErrorCode { get; init; }
    /// <summary>Gets the workflow bounded-context route.</summary>
    [Key(5)] public BoundedContextName RouteTo { get; init; }
    /// <summary>Gets the workflow execution identity.</summary>
    [Key(6)] public StrategyWorkflowId WorkflowId { get; init; }
    /// <summary>Gets the workflow revision supplied to the pipeline.</summary>
    [Key(7)] public long InputWorkflowRevision { get; init; }
    /// <summary>Gets the pipeline result event identity.</summary>
    [Key(8)] public Guid SourceEventId { get; init; }
    /// <summary>Gets the complete opaque pipeline result.</summary>
    [Key(9)] public StrategyStageResultEnvelope Result { get; init; } = new();
    /// <summary>Gets the workflow correlation identity.</summary>
    [Key(10)] public Guid CorrelationId { get; init; }
    /// <summary>Gets the causative pipeline event identity.</summary>
    [Key(11)] public Guid CausationId { get; init; }
    /// <summary>Gets the UTC pipeline completion timestamp.</summary>
    [Key(12)] public DateTime CompletedAtUtc { get; init; }
    /// <summary>Gets the atomic Portfolio decision for portfolio-neutral workflow schema 2.</summary>
    [Key(13)] public PortfolioRiskDecision? PortfolioDecision { get; init; }
    /// <summary>Pure fifth-stage approval, before any financial effects.</summary>
    [Key(14)] [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition.PortfolioEntryApproval? EntryApproval { get; init; }
    /// <summary>Entry-commit acknowledgement or uncertainty, outside the decision deadline.</summary>
    [Key(15)] [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WorkflowEntryCommitState? EntryCommit { get; init; }
    [Key(16), System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public Guid SubmissionReceipt { get; init; }

    /// <summary>Gets the concrete command contract name.</summary>
    [IgnoreMember] public string CommandName => nameof(CompleteRiskManagementCommand);
    /// <summary>Gets the event-source stream identity.</summary>
    [IgnoreMember] public string StreamId => Subject.StreamId;
    /// <summary>Gets the workflow command event source.</summary>
    [IgnoreMember] public string EventSource => $"{Actor}Actor";
    /// <summary>Gets the local observation timestamp for command diagnostics.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1822", Justification = "Preserve the existing public instance model API used by consumers and reflection.")]
    [IgnoreMember] public DateTime OriginatedOn => global::TomasAI.IFM.Shared.EventModelActor.MessageOrigins.Get(this)?.OriginatedAtUtc.UtcDateTime ?? default;
    /// <summary>Gets the local command-origin user for diagnostics.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1822", Justification = "Preserve the existing public instance model API used by consumers and reflection.")]
    [IgnoreMember] public string OriginatedBy => $"{Environment.UserDomainName}\\{Environment.UserName}";

    /// <summary>Initializes an empty command for serialization.</summary>
    public CompleteRiskManagementCommand()
    {
        PostEvents = true;
        ErrorCode = ErrorId;
        RouteTo = BoundedContextName.IntrinsicTimeStrategyWorkflowBoundedContext;
    }

    /// <summary>Initializes the complete keyed MessagePack command contract.</summary>
    /// <param name="commandId">Unique command identity.</param>
    /// <param name="subject">Workflow actor subject.</param>
    /// <param name="postEvents">Whether events are projected.</param>
    /// <param name="entityId">Workflow routing identity.</param>
    /// <param name="errorCode">Command error identifier.</param>
    /// <param name="routeTo">Bounded-context route.</param>
    /// <param name="workflowId">Workflow execution identity.</param>
    /// <param name="inputWorkflowRevision">Workflow revision supplied to the pipeline.</param>
    /// <param name="sourceEventId">Pipeline result event identity.</param>
    /// <param name="result">Complete opaque pipeline result.</param>
    /// <param name="correlationId">Workflow correlation identity.</param>
    /// <param name="causationId">Causative pipeline event identity.</param>
    /// <param name="completedAtUtc">UTC pipeline completion timestamp.</param>
    [SerializationConstructor]
    public CompleteRiskManagementCommand(
        Guid commandId,
        ActorSubject subject,
        bool postEvents,
        IntrinsicTimeStrategyWorkflowEntityId entityId,
        int errorCode,
        BoundedContextName routeTo,
        StrategyWorkflowId workflowId,
        long inputWorkflowRevision,
        Guid sourceEventId,
        StrategyStageResultEnvelope result,
        Guid correlationId,
        Guid causationId,
        DateTime completedAtUtc,
        PortfolioRiskDecision? portfolioDecision = null,
        TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition.PortfolioEntryApproval? entryApproval = null,
        WorkflowEntryCommitState? entryCommit = null, Guid submissionReceipt = default)
    {
        CommandId = commandId;
        Subject = subject;
        PostEvents = postEvents;
        EntityId = entityId;
        ErrorCode = errorCode;
        RouteTo = routeTo;
        WorkflowId = workflowId;
        InputWorkflowRevision = inputWorkflowRevision;
        SourceEventId = sourceEventId;
        Result = result;
        CorrelationId = correlationId;
        CausationId = causationId;
        CompletedAtUtc = completedAtUtc;
        PortfolioDecision = portfolioDecision;
        EntryApproval = entryApproval;
        EntryCommit = entryCommit;
        SubmissionReceipt = submissionReceipt;
    }
}
