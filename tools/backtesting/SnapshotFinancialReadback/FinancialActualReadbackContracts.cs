using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
namespace Ifm.SnapshotFinancialReadback;
public sealed record FinancialActualReadbackLimits(int MaximumSourceEvents,int MaximumOrders,int MaximumObservations,int MaximumExitFrames,int MaximumCapacityScopes,int MaximumReadbacks,long MaximumReadbackBytes)
{
 public const string PolicyId="FinancialActualReadback.Bounds.v1";
 public static FinancialActualReadbackLimits ComponentPolicy=>new(100000,32,512,8192,4096,4,33554432);
 public void Require(){if(MaximumSourceEvents is <1 or >100000||MaximumOrders is <1 or >32||MaximumObservations is <1 or >512||MaximumExitFrames is <1 or >8192||MaximumCapacityScopes is <1 or >4096||MaximumReadbacks is <1 or >4||MaximumReadbackBytes is <1 or >33554432)throw new InvalidDataException("FINANCIAL.READBACK.EXPLICIT_FINITE_BOUNDS_REQUIRED");}
}
public sealed record FinancialActualPostingReceipt(Guid OperationId,FinancialRead<FinancialOperationOutcome> Read);
public sealed record FinancialActualWriterObservation(int UnsettledOrders,int UnsettledAccounts,bool AccountObservationHealthy,bool ActualOwnersJoined);
public sealed record FinancialActualReadbackInputs(FinancialOwnedSubject Subject,WorkerV2FinalCut Cut,EsDailySingleActorEvidence? Paper,
 BrokerSubmissionOwnership Ownership,BrokerSubmissionRecovery Coverage,FinancialRead<FinancialObserverSnapshot> Ledger,
 FinancialRead<FinancialTrialBalance> TrialBalance,FinancialActualPostingReceipt[] PostingReceipts,FinancialActualWriterObservation Writers,
 ulong ActualNativeAcknowledgedSequence,bool NativeFrameUnconfirmed)
{ public FinancialNativeDrainBoundary? ActualDrainBoundary { get; init; } }
public sealed record FinancialActualReadbackAssessment(decimal? RemainingPosition,bool FlatObserved,string[] PendingObligations,long UnconfirmedBrokerWrites,bool FinancialWritersJoined,
 int FilledOpeningOrders,int FilledClosingOrders,int ExecutionFacts,int CommissionFacts,long? FinancialRevision);
public sealed record FinancialActualReconciliationReadback(FinancialOwnedSubject Subject,WorkerV2FinalCut Cut,FinancialActualReadbackAssessment Assessment,WorkerPinnedFile ActualReadback)
{ public FinancialNativeDrainBoundary? ActualDrainBoundary { get; init; } }

