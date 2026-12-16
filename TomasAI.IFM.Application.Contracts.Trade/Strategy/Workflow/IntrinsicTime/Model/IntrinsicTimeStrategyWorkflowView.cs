using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.MarketCondition.Assessment;
using MessagePack;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Identity;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.RegimeDiscovery;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.MarketCondition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;

namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;

/// <summary>Contains the complete immutable workflow input supplied to the current strategy pipeline.</summary>
[MessagePackObject(AllowPrivate = true)]
public sealed record IntrinsicTimeStrategyWorkflowView
{
    /// <summary>Gets the stable Strategy Workflow entity identity.</summary>
    [Key(0)] public IntrinsicTimeStrategyWorkflowEntityId EntityId { get; init; } = new();
    /// <summary>Gets the accepted Strategy Workflow execution identity.</summary>
    [Key(1)] public StrategyWorkflowId WorkflowId { get; init; }
    /// <summary>Gets the original trigger event identity.</summary>
    [Key(2)] public Guid TriggerEventId { get; init; }
    /// <summary>Gets the workflow correlation identity.</summary>
    [Key(3)] public Guid CorrelationId { get; init; }
    /// <summary>Gets the command/event that caused the latest state transition.</summary>
    [Key(4)] public Guid CausationId { get; init; }
    /// <summary>Gets the immutable workflow-definition version.</summary>
    [Key(5)] public int WorkflowDefinitionVersion { get; init; }
    /// <summary>Gets the authoritative atomic machine status.</summary>
    [Key(6)] public WorkflowStrategyMachineStatus Status { get; init; }
    /// <summary>Gets the pipeline stage currently owned by orchestration.</summary>
    [Key(7)] public StrategyWorkflowStage CurrentStage { get; init; }
    /// <summary>Gets the revision of this complete view.</summary>
    [Key(8)] public long WorkflowRevision { get; init; }
    /// <summary>Gets when this workflow execution started.</summary>
    [Key(9)] public DateTime StartedAtUtc { get; init; }
    /// <summary>Gets when this complete view was committed.</summary>
    [Key(10)] public DateTime UpdatedAtUtc { get; init; }
    /// <summary>Gets the fixed maximum UTC completion deadline.</summary>
    [Key(11)] public DateTime ExpiresAtUtc { get; init; }
    /// <summary>Gets when this workflow became terminal, when applicable.</summary>
    [Key(12)] public DateTime? TerminalAtUtc { get; init; }
    /// <summary>Gets the immutable Regime Discovery pipeline view.</summary>
    [Key(13)] public StrategyWorkflowStageState RegimeDiscovery { get; init; } = new();
    /// <summary>Gets the immutable Market Condition pipeline view.</summary>
    [Key(14)] public StrategyWorkflowStageState MarketCondition { get; init; } = new();
    /// <summary>Gets the immutable Trade Selection pipeline view.</summary>
    [Key(15)] public StrategyWorkflowStageState TradeSelection { get; init; } = new();
    /// <summary>Gets the immutable Order Composition pipeline view.</summary>
    [Key(16)] public StrategyWorkflowStageState OrderComposition { get; init; } = new();
    /// <summary>Gets the immutable Risk Management pipeline view.</summary>
    [Key(17)] public StrategyWorkflowStageState RiskManagement { get; init; } = new();
    /// <summary>Gets the stable reason explaining a terminal failure, timeout, or cancellation.</summary>
    [Key(18)] public string StopReasonCode { get; init; } = string.Empty;
    /// <summary>Gets the frozen Regime Discovery parameter set selected for this workflow.</summary>
    [Key(19)] public RegimeDiscoveryParameterSet RegimeDiscoveryParameterSet { get; init; } = new();
    /// <summary>Gets the canonical hash of the frozen Regime Discovery parameter payload.</summary>
    [Key(20)] public string RegimeDiscoveryParameterPayloadSha256 { get; init; } = string.Empty;
    /// <summary>Gets the complete immutable trigger supplied to pipeline actors.</summary>
    [Key(21)] public FuturesItiSignalGeneratedEvent TriggerEvent { get; init; } = new();
    /// <summary>Gets the explicit terminal business outcome.</summary>
    [Key(22)] public StrategyWorkflowOutcome Outcome { get; init; }
    /// <summary>Gets the fund identity frozen for Market Condition.</summary>
    [Key(23)] public int FundId { get; init; }
    /// <summary>Gets the frozen Market Condition parameters.</summary>
    [Key(24)] public MarketConditionParameterSet MarketConditionParameterSet { get; init; } = new();
    /// <summary>Gets the canonical frozen Market Condition parameter hash.</summary>
    [Key(25)] public string MarketConditionParameterPayloadSha256 { get; init; } = string.Empty;
    [Key(26)] public MarketConditionAssessmentBinding? AssessmentBinding { get; init; }
    [Key(27)] public Pipeline.TradeSelection.TradeSelectionBinding? SelectionBinding { get; init; }
    [Key(28)] public Pipeline.TradeSelection.WorkflowCompositionHandoffState? CompositionHandoff { get; init; }
    [Key(29)] public Pipeline.Commands.ExecuteTradeSelectionPipelineCommand? SelectionDispatch { get; init; }
    /// <summary>Complete dispatch committed only after immutable market preparation has been verified.</summary>
    [Key(30)] public Pipeline.Commands.StartOrderCompositionPipelineCommand? CompositionDispatch { get; init; }
    /// <summary>Selected contracts committed by Order Composition for durable business ownership.</summary>
    [Key(31)] public CompositionContractSelection? CompositionContracts { get; init; }
    /// <summary>Frozen, accepted Function invocation; historical Start remains evidence only.</summary>
    [Key(32)] public Pipeline.Commands.ExecuteOrderCompositionPipelineCommand? CompositionExecution { get; init; }
    /// <summary>Exact fifth-stage invocation committed before dispatch. An absent value cannot authorize a trade.</summary>
    [Key(33)] public Pipeline.Commands.ExecuteRiskManagementPipelineCommand? RiskExecution { get; init; }
    [Key(34)] public Pipeline.RiskManagement.RiskFinancialHandoffState? FinancialHandoff { get; init; }
    [Key(35)] public Pipeline.RiskManagement.RiskResizeEvidence? RiskResize { get; init; }
    [Key(36)] public Pipeline.RiskManagement.RiskExplanation? RiskExplanation { get; init; }
    [Key(37)] public ParameterApplicationProvenance? RegimeDiscoveryParameterApplication { get; init; }
    /// <summary>Atomic Portfolio decision that owns all accepted Fund, Order and reserved Trade identities.</summary>
    [Key(38)] public PortfolioRiskDecision? PortfolioRiskDecision { get; init; }
    /// <summary>Explicit server-frozen Development emulator permission; absent on historical workflows.</summary>
    [Key(39)] public Execution.StrategyOpeningExecutionRoute? OpeningExecutionRoute { get; init; }
    [Key(40)] [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public StrategyPipelineFailure? SelectionInitializationFailure { get; init; }
    [Key(41)] [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DailyFuturesEntryState? DailyFuturesEntry { get; init; }

    /// <summary>Zero preserves historical dispatch; one uses the prepared local decision runtime.</summary>
    [Key(42)] [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public int DecisionRuntimeVersion { get; init; }
    [Key(43)] [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
    public WorkflowEntryCommitState? EntryCommit { get; init; }
    [Key(44)] [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public Guid DecisionRuntimeSessionId { get; init; }
    /// <summary>Analysis remains visible while execution belongs exclusively to another strategy owner.</summary>
    [Key(45), System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public bool AnalysisOnly { get; init; }
    [Key(46), System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public Guid ExecutionGrantId { get; init; }
    /// <summary>Financial requests and accepted effects retain recovery ownership independently of signal intent.</summary>
    [IgnoreMember, System.Text.Json.Serialization.JsonIgnore, Newtonsoft.Json.JsonIgnore]
    public bool RequiresFinancialRecovery => FinancialHandoff != null || CompositionHandoff != null ||
        PortfolioRiskDecision != null || EntryCommit != null ||
        ExecutionGrantId != Guid.Empty && Status == WorkflowStrategyMachineStatus.Completed && Outcome == StrategyWorkflowOutcome.Completed;

}
