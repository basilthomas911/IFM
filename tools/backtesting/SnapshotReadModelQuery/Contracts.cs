using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

namespace Ifm.SnapshotReadModelQuery;

// Additive presentation contract. Opaque identities remain strings; no legacy workflow IDs are synthesized.
public sealed record SnapshotSessionRequest(string Namespace,string Scope,string Contract,DateOnly ValueDate,
    string AfterEvaluationId="",long? FromEventNs=null,long? ThroughEventNs=null,int Limit=20);
public sealed record SnapshotQueryBounds(int MaximumPage=20,int MaximumRowBytes=1_048_576,
    int MaximumResponseBytes=32*1_048_576,int TimeoutMilliseconds=2000);
public sealed record SnapshotOperatorSlot(EsDailyOperator Operator,string ProjectionState,EsDailyOperatorResult? ActualResult,string? ContentSha256);
public sealed record SnapshotOriginalTime(EsDailyField<EsDailyNumber> SignalCreatedNs,
    EsDailyField<EsDailyNumber> ExchangeEventNs,EsDailyField<EsDailyNumber> OriginalCreatedOnNs,
    EsDailyField<string> ClockDomain);
public sealed record SnapshotRecordingView(string StoredRecordingState,string ProjectionState,
    bool FiveOperatorRowsObserved,bool FinalizationObserved,string SourceCoverage);
public sealed record SnapshotFinancialView(string ObservationState,string? RecordedFinancialEffect,
    string? HandoffDisposition,ImmutableArray<EsDailySourceReceipt> ActualFinancialReceipts);
public sealed record SnapshotEvaluationView(EsDailyIdentity Identity,string SnapshotHash,
    SnapshotOriginalTime OriginalTime,ImmutableArray<SnapshotOperatorSlot> Operators,
    SnapshotRecordingView Recording,SnapshotFinancialView Financial,
    EsDailyAggregateDimensions? ActualAggregate,bool RiskApproved,
    EsDailyStrategySnapshot ReadonlySnapshot);
public sealed record SnapshotSessionPage(ImmutableArray<SnapshotEvaluationView> Evaluations,bool HasMore,string? NextEvaluationId,
    string CursorOrder="evaluation_id ordinal ascending (existing SP08 cursor); not processing or signal time");
public sealed record SnapshotPersistedOperatorRow(int Ordinal,string DecisionId,string ContentSha256,
    string ResultJson,byte[] CanonicalBytes);
