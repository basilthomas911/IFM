using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialNativeDriver;
public sealed partial class FinancialNativeFrameDriver
{
 public async Task<FinancialSealedSourceCut> SealEntryProducerAndReadActualCutAsync(CancellationToken cancellation)
 {
  await serial.WaitAsync(cancellation).ConfigureAwait(false);
  try
  {
   if(cut is not null)return cut;sealedEntry=true;
   var observed=await entries.SealAndReadActualCutAsync(cancellation).ConfigureAwait(false);var scope=sources.SourceBinding;
   if(observed.Subject.RunId!=scope.RunId||observed.Subject.ControlGeneration!=scope.ControlGeneration||observed.Subject.ClockGeneration!=scope.WorkerGeneration||observed.Subject.SourceJournalEpoch!=scope.JournalEpoch||observed.Subject.Contract!=scope.Session.Contract||observed.Subject.SourceSessionId!=scope.Session.CommandStream)
    throw new InvalidDataException("FINANCIAL.NATIVE.FOREIGN_ENTRY_SEAL");
   if(observed.Cut is {} actualCut&&(actualCut.NativeAcknowledgedSequence!=lastAck||actualCut.LastSourceOrdinal!=checked((long)lastRaw)||actualCut.LastSourceId!=binding.SourceId||actualCut.BusinessUtc!=clock.GetUtcNow()||actualCut.FrameSequence!=work.ReadQuiescentFrameSequence()))
    throw new InvalidDataException("FINANCIAL.NATIVE.SEAL_NOT_ACTUAL_ACKED_QUIESCENT_CUT");
   WorkerV2Files.Verify(observed.ActualSealReceipt);return cut=observed;
  }
  finally{serial.Release();}
 }
 static bool SameCut(WorkerV2FinalCut a,WorkerV2FinalCut b)=>a.BusinessUtc==b.BusinessUtc&&a.FrameSequence==b.FrameSequence&&a.LastSourceId==b.LastSourceId&&a.LastSourceOrdinal==b.LastSourceOrdinal&&a.NativeAcknowledgedSequence==b.NativeAcknowledgedSequence&&a.LastFrameKind==b.LastFrameKind&&a.Sources.SequenceEqual(b.Sources);
 public async ValueTask RequireActuallyStoppedNativeOwnerAsync(TomasAI.IFM.Application.MarketData.Rust.Replay.IReplayMarketEpoch actualNative,FinancialNativeDrainBoundary boundary,CancellationToken cancellation)
 {
  await serial.WaitAsync(cancellation).ConfigureAwait(false);try
  {
   sources.RequireActualNativeOwner(actualNative);
   if(!stopped)throw new InvalidOperationException("FINANCIAL.NATIVE.ACTUAL_SUCCESSFUL_STOP_REQUIRED");
   RequireSameDrain(boundary,CaptureDrainUnderGate());
  }finally{serial.Release();}
 }
 public FinancialNativeFrameState CaptureState()=>new(lastAck,lastRaw,frames,sealedEntry,stopped,failed,sources.ObservedEpoch.HasUnconfirmedFrame);
 /// <summary>Compatibility only for an unchanged EOF entry cut. A later exit/drain
 /// boundary must be supplied explicitly and independently reconciled.</summary>
 public async ValueTask StopNativeAfterReconciliationAsync(FinancialCutReconciliation reconciliation,CancellationToken cancellation)
 {
  var observed=await CaptureActualFinancialDrainBoundaryAsync(cancellation).ConfigureAwait(false);
  if(observed.EntrySeal.Cut is null||!SameCut(observed.EntrySeal.Cut,observed.ActualDrainCut))throw new InvalidOperationException("FINANCIAL.NATIVE.EXPLICIT_LATER_DRAIN_BOUNDARY_REQUIRED");
  await StopNativeAfterReconciliationAsync(reconciliation,observed,cancellation).ConfigureAwait(false);
 }
 public async ValueTask StopNativeAfterReconciliationAsync(FinancialCutReconciliation reconciliation,FinancialNativeDrainBoundary actualDrain,CancellationToken cancellation)
 {
  await serial.WaitAsync(cancellation).ConfigureAwait(false);
  try
  {
   RequireSameDrain(actualDrain,CaptureDrainUnderGate());
   if(stopped)return;
   if(!sealedEntry||cut?.Cut is null||reconciliation.Subject!=cut.Subject||!SameCut(reconciliation.Cut,cut.Cut)||reconciliation.RemainingPosition!=0||reconciliation.PendingObligations.Length!=0||reconciliation.UnconfirmedBrokerWrites!=0||!reconciliation.FinancialWritersJoined)
    throw new InvalidOperationException("FINANCIAL.NATIVE.ACTUAL_SEALED_RECONCILED_DRAINED_SOURCE_REQUIRED");
   if(reconciliation.ActualDrainBoundary is not {} recorded)throw new InvalidDataException("FINANCIAL.NATIVE.ACTUAL_DRAIN_READBACK_REQUIRED");
   RequireSameDrain(recorded,actualDrain);
   FinancialReconciliationReadbackRules.Require(cut.Subject,sources.SourceBinding.NativeTradeEpoch,cut,reconciliation);
   await physical.RunNativeRpcAsync(ct=>Task.Run(()=>{ct.ThrowIfCancellationRequested();sources.NativeEpoch.StopAdmission();return true;},ct),cancellation).ConfigureAwait(false);
   RequireSameDrain(actualDrain,CaptureDrainUnderGate());stopped=true;
  }
  finally{serial.Release();}
 }
}
