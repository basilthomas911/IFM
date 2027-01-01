using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialRecoverySource;
/// <summary>Only original native ACK is proven. Full workflow/audit drain is NOT inferred.</summary>
public sealed record FinancialRecoverySourceProof(string Contract,Guid OriginalRunId,long ControlGeneration,long AcknowledgedRawOrdinal,long AcknowledgedFrameSequence,long QuoteRawOrdinal,long RecoveryObservationSequence,WorkerPinnedFile CompletedSource,WorkerPinnedFile OriginalFailure,string OriginalSourceSha256,string QuoteRecordSha256,DateTime ClosingValidUntilUtc);
