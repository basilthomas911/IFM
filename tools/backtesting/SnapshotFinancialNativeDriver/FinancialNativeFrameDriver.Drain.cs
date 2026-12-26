using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialNativeDriver;
public sealed partial class FinancialNativeFrameDriver
{
 public async ValueTask<FinancialNativeDrainBoundary> CaptureActualFinancialDrainBoundaryAsync(CancellationToken cancellation)
 {
  await serial.WaitAsync(cancellation).ConfigureAwait(false);try{return CaptureDrainUnderGate();}finally{serial.Release();}
 }
 public async ValueTask RequireCurrentFinancialDrainBoundaryAsync(FinancialNativeDrainBoundary actual,CancellationToken cancellation)
 {
  await serial.WaitAsync(cancellation).ConfigureAwait(false);try{RequireSameDrain(actual,CaptureDrainUnderGate());}finally{serial.Release();}
 }
 FinancialNativeDrainBoundary CaptureDrainUnderGate()
 {
  if(!sealedEntry||cut is null||failed||sources.ObservedEpoch.HasUnconfirmedFrame||sources.ObservedEpoch.LastObservedAcknowledgedSequence!=lastAck||work.CaptureUsage().CurrentPendingCausalWork!=0)
   throw new InvalidOperationException("FINANCIAL.NATIVE.ACTUAL_QUIESCENT_SEALED_DRAIN_REQUIRED");
  var frame=work.ReadQuiescentFrameSequence();var now=clock.GetUtcNow();var ns=clock.GetTimestamp();
  if(ns<lastAvailable)throw new InvalidDataException("FINANCIAL.NATIVE.DRAIN_CLOCK_REGRESSION");var entry=cut.Cut;
  if(entry is not null&&(now<entry.BusinessUtc||frame<entry.FrameSequence||lastAck<entry.NativeAcknowledgedSequence||lastRaw<(ulong)Math.Max(0,entry.LastSourceOrdinal)))
   throw new InvalidDataException("FINANCIAL.NATIVE.DRAIN_BEFORE_ENTRY");
  var waters=(entry?.Sources??[]).Where(s=>s.SourceId!=binding.SourceId).ToList();if(lastRaw>0)waters.Add(new(binding.SourceId,checked((long)lastRaw)));
  var actual=new WorkerV2FinalCut(now,frame,lastRaw==0?null:binding.SourceId,checked((long)lastRaw),lastAck,"ActualFinancialDrainObservation",waters.OrderBy(s=>s.SourceId,StringComparer.Ordinal).ToArray());
  if(entry is not null&&entry.BusinessUtc==actual.BusinessUtc&&entry.FrameSequence==actual.FrameSequence&&entry.LastSourceId==actual.LastSourceId&&entry.LastSourceOrdinal==actual.LastSourceOrdinal&&entry.NativeAcknowledgedSequence==actual.NativeAcknowledgedSequence)actual=entry;
  var source=sources.SourceBinding;
  var boundary=new FinancialNativeDrainBoundary("FinancialNativeDrainBoundary.v1",cut,actual,ns,source.WorkerGeneration,source.NativeTradeEpoch,source.JournalEpoch,source.Session.CommandStream,source.Session.Contract,lastRaw,lastAck,lastActualSourceFrame);if(entry is not null)FinancialNativeDrainRules.Require(cut.Subject,source.NativeTradeEpoch,entry,boundary);return boundary;
 }
 static void RequireSameDrain(FinancialNativeDrainBoundary actual,FinancialNativeDrainBoundary current)
 {
  if(actual.Contract!="FinancialNativeDrainBoundary.v1"||actual.EntrySeal.Subject!=current.EntrySeal.Subject||actual.EntrySeal.ActualSealReceipt!=current.EntrySeal.ActualSealReceipt||
   (actual.EntrySeal.Cut is null)!=(current.EntrySeal.Cut is null)||actual.EntrySeal.Cut is {} a&&current.EntrySeal.Cut is {} b&&!SameCut(a,b)||
   !SameCut(actual.ActualDrainCut,current.ActualDrainCut)||actual.OriginalClockNanoseconds!=current.OriginalClockNanoseconds||actual.WorkerGeneration!=current.WorkerGeneration||actual.NativeTradeEpoch!=current.NativeTradeEpoch||actual.JournalEpoch!=current.JournalEpoch||actual.SourceSessionId!=current.SourceSessionId||actual.ContractId!=current.ContractId||actual.LastAcknowledgedOriginalRawOrdinal!=current.LastAcknowledgedOriginalRawOrdinal||actual.LastAcknowledgedApplySequence!=current.LastAcknowledgedApplySequence||actual.LastActualSourceCausalFrameId!=current.LastActualSourceCausalFrameId)
   throw new InvalidDataException("FINANCIAL.NATIVE.ACTUAL_DRAIN_BOUNDARY_CHANGED");
 }
}
