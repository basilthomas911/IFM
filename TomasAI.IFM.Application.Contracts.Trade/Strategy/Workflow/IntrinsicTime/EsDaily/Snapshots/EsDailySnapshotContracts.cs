using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
/// <summary>Facts-only capture: every business section may explicitly be missing.</summary>
public sealed record EsDailyStrategySnapshot
{
 public required EsDailyIdentity Identity {get;init;}
 public string? SnapshotHash {get;init;}
 [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
 public Runtime.EsDailyWaveFinancialInput? WaveFinancialInput {get;init;}
 public EsDailyField<EsDailyObservationCut> ObservationCut {get;init;}=new();
 public EsDailyField<EsDailyInstrumentSession> InstrumentSession {get;init;}=new();
 public EsDailyField<EsDailyTrigger> Trigger {get;init;}=new();
 public EsDailyField<EsDailyIndicatorFacts> DcIndicators {get;init;}=new();
 public EsDailyField<EsDailyMarketFacts> Market {get;init;}=new();
 public EsDailyField<EsDailyResolvedConfiguration> Configuration {get;init;}=new();
 public EsDailyField<EsDailyCatalogAssignment> Catalog {get;init;}=new();
 public EsDailyField<EsDailyPreparationManifest> Preparation {get;init;}=new();
 public EsDailyField<EsDailyFinancialObservation> FinancialObservation {get;init;}=new();
 public EsDailyField<EsDailyPriorContext> PriorContext {get;init;}=new();
 public EsDailyField<EsDailyProvenance> Provenance {get;init;}=new();
 public EsDailyField<EsDailyMorningBullPayload> MorningBull {get;init;}=new();
 public EsDailyField<EsDailyMorningBearPayload> MorningBear {get;init;}=new();
 public EsDailyField<EsDailyAfternoonBullFadePayload> AfternoonBullFade {get;init;}=new();
 public EsDailyField<EsDailyAfternoonBearExtensionPayload> AfternoonBearExtension {get;init;}=new();
 public ImmutableDictionary<string,EsDailyCanonicalValue> Extensions {get;init;}=ImmutableDictionary<string,EsDailyCanonicalValue>.Empty;
}
public sealed record EvaluateEsDailyStrategySnapshotCommand(EsDailySchema Schema,EsDailyStrategySnapshot Snapshot,EsDailyPriorContext Context,EsDailyClockMapping Clock,string InvocationId);
public sealed record EsDailyCheck(string RuleCode,string State,string Explanation,EsDailyCanonicalValue Actual,EsDailyCanonicalValue Required,ImmutableArray<string> MissingFields,string? UpstreamDecisionId=null);
public sealed record EsDailyOperatorResult
{
 public EsDailySchema Schema {get;init;}=new("EsDailyOperatorResult");
 public required string DecisionId {get;init;}
 public required EsDailyIdentity Identity {get;init;}
 public required string SnapshotHash {get;init;}
 public EsDailyOperator Operator {get;init;}
 public EsDailyExecutionStatus ExecutionStatus {get;init;}
 public EsDailyBusinessDecision? BusinessDecision {get;init;}
 public EsDailyRecordingIdentity RecordingIdentity {get;init;}
 public required string EvaluatorVersion {get;init;}
 public required string ReasonCode {get;init;}
 public required string Explanation {get;init;}
 public ImmutableArray<EsDailyCheck> Checks {get;init;}=[];
 public ImmutableArray<EsDailyResultReference> PreviousResults {get;init;}=[];
 public EsDailyField<EsDailyNumber> StartedNs {get;init;}=new();
 public EsDailyField<EsDailyNumber> FinishedNs {get;init;}=new();
 public EsDailyField<EsDailyNumber> EvaluatedNs {get;init;}=new();
 public string? ClockDomain {get;init;}
 public string? IncidentCategory {get;init;}
 public EsDailySourceReceipt? RecordingReceipt {get;init;}
 public EsDailySelectionCandidateAssessment? CandidateAssessment {get;init;}
 public EsDailySelectionGroupEvidence? GroupEvidence {get;init;}
}
public sealed record EsDailySelectionCandidateAssessment(EsDailySchema Schema,string AssessmentId,string ContentHash,EsDailyIdentity Identity,string SnapshotHash,EsDailyParticipation Participation,string ReasonCode,string Explanation,ImmutableArray<EsDailyCheck> Checks,ImmutableArray<EsDailyResultReference> UpstreamResults,EsDailyField<EsDailySourceReceipt> ExclusionProof,EsDailyPriorContext ConsumptionContext);
public sealed record EsDailyConsumptionOutcome(EsDailyStrategyCode StrategyCode,string OpportunityKey,string Disposition,EsDailyField<EsDailySourceReceipt> Receipt);
public sealed record EsDailySelectionGroupEvidence
{
 public EsDailySchema Schema {get;init;}=new("SelectionGroupEvidence");
 public required string GroupId {get;init;}
 public required string ContentHash {get;init;}
 public required string Namespace {get;init;}
 public required string EvaluationScopeId {get;init;}
 public Guid OriginalTriggerId {get;init;}
 public string PolicyId {get;init;}="RejectSimultaneous.v1";
 public ImmutableArray<EsDailyStrategyCode> Roster {get;init;}=[EsDailyStrategyCode.MorningBull,EsDailyStrategyCode.MorningBear,EsDailyStrategyCode.AfternoonBullFade,EsDailyStrategyCode.AfternoonBearExtension];
 public ImmutableArray<EsDailySelectionCandidateAssessment> Assessments {get;init;}=[];
 public ImmutableArray<EsDailyStrategyCode> Eligible {get;init;}=[];
 public ImmutableArray<EsDailyStrategyCode> Unknown {get;init;}=[];
 public EsDailyStrategyCode? ProposedWinner {get;init;}
 public ImmutableArray<EsDailyConsumptionOutcome> ConsumptionOutcomes {get;init;}=[];
 public ImmutableArray<EsDailyStrategyCode> FinalSelected {get;init;}=[];
 public EsDailyField<EsDailySourceReceipt> SourceContext {get;init;}=new();
 public EsDailyField<EsDailyNumber> DeadlineNs {get;init;}=new();
 public required string OutcomeCode {get;init;}
}
public sealed record EsDailyAggregateDimensions(string Applicability,string StrategyState,string InputReadiness,string RecordingState,string FinancialEffect,string HandoffDisposition,string Explanation,bool Finalized,ImmutableArray<EsDailyStageCount> StageCounts);
public sealed record EsDailyStageCount(EsDailyExecutionStatus Status,int Count);
public sealed record EsDailyStrategySignalDecisionRecorded(EsDailySchema Schema,string EventId,EsDailyStrategySnapshot Snapshot,string ControlDisposition,ImmutableArray<EsDailyOperator> StageRoster,EsDailySourceReceipt? RecordingReceipt);
public sealed record EsDailyStrategyPipelineDecisionRecorded(EsDailySchema Schema,string EventId,EsDailyStrategySnapshot Snapshot,EsDailyOperatorResult Result,EsDailySourceReceipt? RecordingReceipt)
{
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
 public Runtime.EsDailyWaveHandoffOutcome? FinancialHandoff {get;init;}
}
/// <summary>Version two references the original snapshot through Result.Identity and Result.SnapshotHash.
/// The full immutable snapshot remains in the preceding signal-decision event.</summary>
public sealed record EsDailyStrategyCompactPipelineDecisionRecorded(EsDailySchema Schema,string EventId,EsDailyOperatorResult Result,EsDailySourceReceipt? RecordingReceipt)
{
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
 public Runtime.EsDailyWaveHandoffOutcome? FinancialHandoff {get;init;}
}
public sealed record EsDailyWorkflowFailure(EsDailyOperator Operator,string Boundary,string Category,string Explanation);
public sealed record EsDailyStrategyEvaluationFinalized(EsDailySchema Schema,string EventId,EsDailyIdentity Identity,string SnapshotHash,ImmutableArray<EsDailyResultReference> TerminalResults,EsDailyAggregateDimensions Aggregate,ImmutableArray<EsDailySourceReceipt> FinancialReceipts,EsDailySourceReceipt? RecordingReceipt)
{
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
 public EsDailyWorkflowFailure? WorkflowFailure{get;init;}
}
public sealed record EsDailyStrategyEvaluationIncidentRecorded(EsDailySchema Schema,string EventId,EsDailyIdentity? Identity,string Category,string Explanation,string? PayloadHash,EsDailyCanonicalValue Diagnostic,EsDailySourceReceipt? RecordingReceipt);
public sealed record EsDailyStrategySelectionGroupResolved(EsDailySchema Schema,string EventId,EsDailySelectionGroupEvidence Evidence,EsDailySourceReceipt? RecordingReceipt);
public sealed record EsDailyClockMapping(string MappingId,string Version,string SourceDomain,string ScenarioDomain,string PhysicalDomain,EsDailyNumber SourceOriginNs,EsDailyNumber ScenarioOriginNs,EsDailyNumber SpeedNumerator,EsDailyNumber SpeedDenominator);
public sealed record EsDailyScenarioOrder(string ItemId,EsDailyNumber EventNs,EsDailyNumber SourceSequence,int Priority,string Kind,EsDailyCanonicalValue Input,string? ReleaseAfterBarrier=null);
public sealed record EsDailyCausalBarrier(string Name,string Owner,string EvidenceKind,string? ReleaseNextItemId,EsDailyNumber PhysicalTimeoutNs);
public sealed record EsDailyEffectPolicy(string PolicyId,string ContentHash,ImmutableArray<string> AllowedEffects,ImmutableArray<string> ForbiddenEffects,string HandoffDisposition);
public sealed record EsDailyFreshStateRecipe(string Namespace,string ResourceRecipeId,string BrokerRoute,string AccountScope,ImmutableArray<string> FreshMutableOwners,ImmutableArray<EsDailyManifestReference> ReusableImmutablePreparation);
public sealed record EsDailyExpectedAssertion(string AssertionId,string Kind,string Derivation,EsDailyCanonicalValue Expected,ImmutableArray<string> EvidencePaths);
public sealed record EsDailyCompletionCriteria(EsDailyNumber PhysicalDeadlineNs,EsDailyNumber DrainTimeoutNs,EsDailyNumber CleanupTimeoutNs,ImmutableArray<string> RequiredTerminalEvidence,ImmutableArray<string> RequiredCleanupEvidence);
public sealed record EsDailySnapshotCase
{
 public EsDailySchema Schema {get;init;}=new("EsDailySnapshotCase");
 public required string CaseId {get;init;}
 public required string ContentHash {get;init;}
 public EsDailyProfile Profile {get;init;}
 public required EsDailyProvenance Provenance {get;init;}
 public required EsDailyFreshStateRecipe FreshState {get;init;}
 public required EsDailyClockMapping Clock {get;init;}
 public required EsDailyEffectPolicy EffectPolicy {get;init;}
 public ImmutableArray<EsDailyStrategySnapshot> Snapshots {get;init;}=[];
 public ImmutableArray<EsDailyManifestReference> CausalSourceManifests {get;init;}=[];
 public ImmutableArray<EsDailyManifestReference> OperatorConfigurationPreparation {get;init;}=[];
 public ImmutableArray<EsDailyScenarioOrder> Scenario {get;init;}=[];
 public ImmutableArray<EsDailyCausalBarrier> Barriers {get;init;}=[];
 public ImmutableArray<EsDailyExpectedAssertion> Assertions {get;init;}=[];
 public ImmutableArray<string> RequiredEvents {get;init;}=[];
 public ImmutableArray<string> RequiredProjections {get;init;}=[];
 public ImmutableArray<string> RequiredUiCoverage {get;init;}=[];
 public required EsDailyCompletionCriteria Completion {get;init;}
}
public static class EsDailySnapshotJson
{
 // Keep each options object independently configurable while allowing the serializer
 // to reuse equivalent metadata through the immutable, stateless enum converter.
 static readonly JsonStringEnumConverter Enums=new(allowIntegerValues:false);
 public static JsonSerializerOptions CreateOptions(){Runtime.EsDailyRuntimeHotPathScope.RequireBoundary("SnapshotJson.CreateOptions");return new()
 {
  PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
  UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
  NumberHandling=JsonNumberHandling.Strict,
  Converters={Enums}
 };}
}
