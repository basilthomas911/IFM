using Ifm.SnapshotFinancialCausality;
using Ifm.SnapshotFinancialComposition;
using Ifm.SnapshotFinancialNativeDriver;
using Ifm.SnapshotFinancialNormalRoot;
using Ifm.SnapshotFinancialOwnedInvocation;
using Ifm.SnapshotFinancialReadback;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
namespace Ifm.SnapshotFinancialOwnedComposition;
/// <summary>Actual normal read-stop-read inside the driver-owned root. Never stops native or advances input/clock.</summary>
public sealed class ActualFinancialFinalObservation : IFinancialNativeFinalObservation
{
 readonly FinancialOwnedSubject subject;readonly FinancialRootFacade root;readonly SnapshotFinancialClock clock;readonly FinancialCausalWorkRegistry work;readonly AttemptSupervisor owner;readonly FinancialNativeSourceOwners sources;
 FinancialRootFrameLease? failedLease;readonly SemaphoreSlim serial=new(1,1);
 public ActualFinancialFinalObservation(FinancialOwnedSubject subject,FinancialRootFacade actualRoot,SnapshotFinancialClock actualClock,FinancialCausalWorkRegistry actualWork,AttemptSupervisor originalOwner,FinancialNativeSourceOwners actualSources)
 {if(subject.RunId!=actualClock.RunId||subject.ClockGeneration!=actualClock.Generation||subject.RunId!=originalOwner.Identity.RunId||subject.ControlGeneration!=originalOwner.Identity.Generation)throw new InvalidDataException("FINANCIAL.OBSERVATION.EXACT_ORIGINAL_OWNERS_REQUIRED");actualWork.RequireOriginalOwner(actualClock,originalOwner);actualSources.RequireActualClock(actualClock);this.subject=subject;root=actualRoot;clock=actualClock;work=actualWork;owner=originalOwner;sources=actualSources;}
 public bool FailedFrameLeaseRetained=>failedLease is not null;
 public void RequireOriginalOwner(SnapshotFinancialClock actualClock,FinancialCausalWorkRegistry actualWork,AttemptSupervisor originalOwner)
 {if(!ReferenceEquals(actualClock,clock)||!ReferenceEquals(actualWork,work)||!ReferenceEquals(originalOwner,owner))throw new InvalidDataException("FINANCIAL.OBSERVATION.ORIGINAL_CLOCK_WORK_OWNER_REQUIRED");work.RequireOriginalOwner(clock,owner);sources.RequireActualClock(clock);}
 public async ValueTask<FinancialCutReconciliation> ReadStopFinancialOwnersAndReadActualAsync(FinancialNativeDrainBoundary boundary,FinancialCausalBarrier.Work actualRoot,CancellationToken token)
 {
  RequireOriginalOwner(clock,work,owner);if(!await serial.WaitAsync(0,token).ConfigureAwait(false))throw new InvalidOperationException("FINANCIAL.OBSERVATION.ALREADY_RUNNING");FinancialRootFrameLease? lease=null;
  try{
   if(failedLease is not null||work.RequireCurrentRootFrame(clock,owner)!=actualRoot.FrameId||boundary.EntrySeal.Subject!=subject||boundary.OriginalClockNanoseconds!=clock.GetTimestamp())throw new InvalidDataException("FINANCIAL.OBSERVATION.ACTUAL_CURRENT_ROOT_AND_DRAIN_REQUIRED");
   FinancialNativeDrainRules.Require(subject,sources.SourceBinding.NativeTradeEpoch,boundary.EntrySeal.Cut??throw new InvalidDataException("FINANCIAL.OBSERVATION.ENTRY_SEAL_REQUIRED"),boundary);
   lease=await root.BindActualFinancialFrameAsync(token).ConfigureAwait(false);if(lease.ActualFrameId!=actualRoot.FrameId)throw new InvalidDataException("FINANCIAL.OBSERVATION.DATABASE_FRAME_CHANGED");
   await root.CompleteFlatPaperAsync(token).ConfigureAwait(false);await root.DrainSnapshotAuditAsync(token).ConfigureAwait(false);
   var before=await root.ReadActualFinancialReconciliationAsync(boundary,token).ConfigureAwait(false);RequireActualFlat(subject,before,boundary,false);
   await root.StopActualReconciledFinancialOwnersAsync(boundary,token).ConfigureAwait(false);
   var after=await root.ReadActualFinancialReconciliationAsync(boundary,token).ConfigureAwait(false);RequireActualFlat(subject,after,boundary,true);
   await lease.DrainAndReleaseAsync(token).ConfigureAwait(false);if(!lease.JoinedAndReleased||work.RequireCurrentRootFrame(clock,owner)!=actualRoot.FrameId||clock.GetTimestamp()!=boundary.OriginalClockNanoseconds)throw new InvalidOperationException("FINANCIAL.OBSERVATION.ACTUAL_FRAME_DRAIN_NOT_PROVEN");
   return new(subject,after.Cut,after.Assessment.RemainingPosition!.Value,after.Assessment.PendingObligations,after.Assessment.UnconfirmedBrokerWrites,after.Assessment.FinancialWritersJoined,after.ActualReadback){ActualDrainBoundary=after.ActualDrainBoundary};
  }catch{if(lease is not null&&!lease.JoinedAndReleased)failedLease=lease;throw;}finally{serial.Release();}
 }
 public static void RequireActualFlat(FinancialOwnedSubject subject,FinancialActualReconciliationReadback actual,FinancialNativeDrainBoundary boundary,bool joined)
 {
  if(actual.Subject!=subject||!FinancialNativeDrainRules.SameCut(actual.Cut,boundary.EntrySeal.Cut!)||actual.ActualDrainBoundary is not{} observed||!FinancialNativeDrainRules.SameCut(observed.ActualDrainCut,boundary.ActualDrainCut)||observed.OriginalClockNanoseconds!=boundary.OriginalClockNanoseconds||observed.LastAcknowledgedApplySequence!=boundary.LastAcknowledgedApplySequence||!actual.Assessment.FlatObserved||actual.Assessment.RemainingPosition is not 0||actual.Assessment.PendingObligations.Length!=0||actual.Assessment.UnconfirmedBrokerWrites!=0||joined&&!actual.Assessment.FinancialWritersJoined)throw new InvalidDataException("FINANCIAL.OBSERVATION.GENUINE_FLAT_RECONCILIATION_REQUIRED");
  FinancialNativeDrainRules.Require(subject,boundary.NativeTradeEpoch,boundary.EntrySeal.Cut!,observed,boundary);
 }
}
