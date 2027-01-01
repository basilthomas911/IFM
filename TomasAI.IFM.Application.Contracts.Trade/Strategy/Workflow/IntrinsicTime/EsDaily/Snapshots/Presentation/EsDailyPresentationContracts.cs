using System.Collections.Immutable;
using System.Text.Json;
using MessagePack;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Presentation;

public static class EsDailyPresentationContract
{
 // v1 remains the sealed isolated full-detail prototype; v2 explicitly separates cheap grid and lazy detail/source payloads.
 public const string Version="EsDailySnapshotPresentation.v2";
 public const int MaximumGridBytes=256*1024;
 public const int MaximumDetailBytes=768*1024;
 public const int MaximumEnvelopeBytes=MaximumDetailBytes+4096;
 public const int MaximumPage=20;
 public static JsonSerializerOptions Json()=>EsDailySnapshotJson.CreateOptions();
}
public enum EsDailyPresentationKind { Session=0, Evaluation=1, Snapshot=2, Capabilities=3 }
public sealed record EsDailyPresentationCapabilities(string Schema,string PayloadKind,string Namespace,string EvaluationScopeId,string Root,string Horizon,int MaximumPage,int MaximumGridBytes,int MaximumDetailBytes);
public sealed record EsDailyPresentationTime(string Status,string? ExactNanoseconds,string Encoding,string? ClockDomain,string? Reason);
public sealed record EsDailyPresentationStage(int Ordinal,string Operator,string ProjectionState,string? DecisionId,string? ContentSha256,
 string? ExecutionStatus,string? BusinessDecision,string? ReasonCode,string? Explanation,string ChecksProjection,
 ImmutableArray<EsDailyResultReference> PreviousResults,ImmutableArray<EsDailyPresentationCheck> Checks);
public sealed record EsDailyPresentationCheck(string RuleCode,string State,string Explanation,string ActualCanonicalJson,string RequiredCanonicalJson,ImmutableArray<string> MissingFields,string? UpstreamDecisionId);
public sealed record EsDailyPresentationRecording(string StoredRecordingState,string ProjectionState,bool FiveOperatorRowsObserved,bool FinalizationObserved,string SourceCoverage,string IntegrityScope)
{
 public bool ProcessedDecisionPrefixComplete{get;init;}
 public int ProcessedOperatorCount{get;init;}
 public string? WorkflowTerminalOutcome{get;init;}
 public EsDailyWorkflowFailure? WorkflowFailure{get;init;}
}
public sealed record EsDailyPresentationFinancial(string ObservationState,string? RecordedFinancialEffect,string? HandoffDisposition,int ActualReceiptCount,string ReceiptProjection,ImmutableArray<string> ActualReceiptJson);
public sealed record EsDailyPresentationEvaluation(string EvaluationId,string SnapshotId,string SnapshotHash,string GroupId,string Strategy,string OriginalTriggerId,
 string Horizon,string? Contract,string? ValueDate,string? SignalMode,string? SignalTrend,string? OriginalPriceNumberJson,EsDailyPresentationTime OriginalSignalTime,ImmutableArray<EsDailyPresentationStage> Operators,
 EsDailyPresentationRecording Recording,EsDailyPresentationFinancial Financial,bool RiskApproved);
public sealed record EsDailyPresentationPage(string Schema,string PayloadKind,string CursorOrder,bool HasMore,string? NextEvaluationId,ImmutableArray<EsDailyPresentationEvaluation> Evaluations,string QueryState);
public sealed record EsDailyPresentationSnapshot(string Schema,string PayloadKind,string EvaluationId,string SnapshotId,string SnapshotHash,EsDailyStrategySnapshot ReadonlySnapshot);

/// <summary>Bounded exact JSON bytes inside the normal MessagePack actor response; body time values are strings.</summary>
[MessagePackObject]
public sealed record EsDailyPresentationEnvelope
{
 [Key(0)] public string Schema{get;init;}=EsDailyPresentationContract.Version;
 [Key(1)] public string PayloadKind{get;init;}="";
 [Key(2)] public byte[] BodyUtf8{get;init;}=[];
 [Key(3)] public string BodySha256{get;init;}="";
}
public interface IEsDailyPresentationReader
{
 Task<EsDailyPresentationEnvelope> ReadAsync(GetEsDailyPresentationQuery query,CancellationToken token=default);
}
