using System.Collections.Immutable;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Research;
/// <summary>One actual persisted decision read back from the run-owned audit source. Not an inferred expected row.</summary>
public sealed record EsDailyHistoricalRecordedDecision(EsDailyOperatorResult Result,EsDailySourceReceipt PersistedEventReceipt,
 EsDailyStrategySnapshot? RecordedSnapshot=null,string? ResultContentSha256=null,string? EventPayloadSha256=null);
/// <summary>Produced only by the actual source-owned PostgreSQL readback seam; pure evaluation cannot supply this evidence.</summary>
public sealed record EsDailyHistoricalAuditReadback(int Version,string Contract,Guid RunId,long Generation,string GroupId,
 string ProducerDescriptorSha256,string ProfileSha256,string PackageSha256,string QueryOwner,string QueryReceiptId,
 EsDailySourceReceipt ActualReadReceipt,ImmutableArray<EsDailyHistoricalRecordedDecision> RecordedDecisions,
 ImmutableArray<string> MissingOrConflictingEvidence);
