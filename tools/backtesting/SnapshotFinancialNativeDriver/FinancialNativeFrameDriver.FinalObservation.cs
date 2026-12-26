using Ifm.SnapshotFinancialCausality;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
namespace Ifm.SnapshotFinancialNativeDriver;
/// <summary>Implemented by the closed qualified root adapter: bind genuine current DB frame,
/// read actual state, stop only reconciled financial owners, read again and drain/release the lease.
/// No native stop, input, clock advance, entry, expected outcomes or readiness provider is supplied.</summary>
public interface IFinancialNativeFinalObservation
{
 void RequireOriginalOwner(SnapshotFinancialClock clock,FinancialCausalWorkRegistry actualWork,AttemptSupervisor originalOwner);
 ValueTask<FinancialCutReconciliation> ReadStopFinancialOwnersAndReadActualAsync(FinancialNativeDrainBoundary actualBoundary,FinancialCausalBarrier.Work actualRoot,CancellationToken cancellation);
}
public sealed record FinancialNativeFinalObservationResult(FinancialNativeDrainBoundary ActualBoundary,FinancialCutReconciliation ActualReconciliation,Guid ActualObservationFrameId,long ActualCompletedObservationFrameSequence);
public sealed partial class FinancialNativeFrameDriver
{
 public async ValueTask<FinancialNativeFinalObservationResult> ObserveFinalFinancialStateAsync(IFinancialNativeFinalObservation observation,CancellationToken cancellation)
 {
  ArgumentNullException.ThrowIfNull(observation);
  if(!await serial.WaitAsync(0,cancellation).ConfigureAwait(false))throw new InvalidOperationException("FINANCIAL.NATIVE.FRAME_OR_OBSERVATION_BUSY");
  try
  {
   if(stopped||failed)throw new InvalidOperationException("FINANCIAL.NATIVE.FINAL_OBSERVATION_SOURCE_UNAVAILABLE");
   observation.RequireOriginalOwner(clock,work,owner);work.RequireOriginalOwner(clock,owner);
   var before=CaptureDrainUnderGate();var beforeObserver=NativeClockObserver.LastConfirmedOriginalNs;
   var root=work.BeginFrame(checked(work.ReadQuiescentFrameSequence()+1));
   var expected=FinancialNativeDrainRules.Copy(before with{ActualDrainCut=before.ActualDrainCut with{FrameSequence=root.FrameSequence,LastFrameKind="ActualFinancialDrainObservation"}});
   using(work.EnterRoot(root))
   {
    try
    {
     var actual=await observation.ReadStopFinancialOwnersAndReadActualAsync(expected,root,cancellation).ConfigureAwait(false);
     RequireUnchangedObservationSource(before,beforeObserver,root);
     if(actual.Subject!=before.EntrySeal.Subject||before.EntrySeal.Cut is null||!SameCut(actual.Cut,before.EntrySeal.Cut)||actual.ActualDrainBoundary is not{} actualBoundary)throw new InvalidDataException("FINANCIAL.NATIVE.OBSERVATION_ORIGINAL_ENTRY_AND_ACTUAL_DRAIN_REQUIRED");
     RequireSameDrain(actualBoundary,expected);
     await work.JoinCurrentFrameChildrenAsync(cancellation).ConfigureAwait(false);
     RequireUnchangedObservationSource(before,beforeObserver,root);
     await work.CompleteCurrentFrameAsync(cancellation).ConfigureAwait(false);
     var completed=CaptureDrainUnderGate();RequireSameDrain(expected,completed);
     if(work.ReadQuiescentFrameSequence()!=root.FrameSequence)throw new InvalidDataException("FINANCIAL.NATIVE.ACTUAL_OBSERVATION_FRAME_NOT_COMPLETED");
     FinancialReconciliationReadbackRules.Require(before.EntrySeal.Subject,sources.SourceBinding.NativeTradeEpoch,before.EntrySeal,actual);
     return new(FinancialNativeDrainRules.Copy(completed),actual,root.FrameId,root.FrameSequence);
    }
    catch{failed=true;throw;}
   }
  }
  finally{serial.Release();}
 }
 void RequireUnchangedObservationSource(FinancialNativeDrainBoundary before,long? originalClockConfirmation,FinancialCausalBarrier.Work actualRoot)
 {
  sources.RequireActualClock(clock);
  if(work.RequireCurrentRootFrame(clock,owner)!=actualRoot.FrameId||clock.GetTimestamp()!=before.OriginalClockNanoseconds||clock.GetUtcNow()!=before.ActualDrainCut.BusinessUtc||lastRaw!=before.LastAcknowledgedOriginalRawOrdinal||lastAck!=before.LastAcknowledgedApplySequence||lastActualSourceFrame!=before.LastActualSourceCausalFrameId||sources.ObservedEpoch.HasUnconfirmedFrame||sources.ObservedEpoch.LastObservedAcknowledgedSequence!=lastAck||NativeClockObserver.LastConfirmedOriginalNs!=originalClockConfirmation||sources.SourceBinding.WorkerGeneration!=before.WorkerGeneration||sources.SourceBinding.NativeTradeEpoch!=before.NativeTradeEpoch||sources.SourceBinding.JournalEpoch!=before.JournalEpoch)
   throw new InvalidDataException("FINANCIAL.NATIVE.OBSERVATION_CHANGED_CLOCK_OR_ORIGINAL_SOURCE");
 }
}
