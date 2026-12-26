using System.Collections.Immutable;
using System.Security.Cryptography;
using Ifm.SnapshotFinancialCausality;
using Ifm.SnapshotFinancialComposition;
using Ifm.SnapshotFinancialNativeDriver;
using Ifm.SnapshotFinancialNormalRoot;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

namespace Ifm.SnapshotFinancialRuntimeAdapter;

/// <summary>Explicit snapshot case actions after the actual source ACK, in their own causal frames.
/// Never synthesizes native ITIs, begins extra frames, reads oracles or replays entries.</summary>
public sealed partial class FinancialNativeCaseEntryProducer : IFinancialNativeEntryProducer
{
 readonly FinancialOwnedInvocationEnvelope envelope;readonly FinancialSnapshotActionPlan plan;
 readonly FinancialRootFacade root;readonly SnapshotFinancialClock clock;readonly FinancialCausalWorkRegistry causal;
 readonly FinancialNativeSourceOwners sources;readonly AttemptSupervisor owner;readonly EsDailyClockMapping mapping;
 readonly string sourceId;readonly SemaphoreSlim serial=new(1,1);
 readonly IFinancialActualActionMaterializer materializer;Guid lastActualSourceFrameId;
 readonly List<FinancialSnapshotGroupDispatch> completed=[];
 bool sealedEntries,failed;long lastObservedRaw;FinancialSealedSourceCut? seal;
 string lastBoundaryKind="ActualFinancialSourceBoundary";

 public FinancialNativeCaseEntryProducer(FinancialOwnedInvocationEnvelope envelope,FinancialSnapshotActionPlan plan,
  FinancialRootFacade root,SnapshotFinancialClock clock,FinancialCausalWorkRegistry causal,
  FinancialNativeSourceOwners sources,AttemptSupervisor originalOwner,EsDailyClockMapping mapping,string sourceId,IFinancialActualActionMaterializer materializer)
 {
  var s=envelope.Subject;var b=sources.SourceBinding;
  if(plan.Subject!=s||clock.RunId!=s.RunId||clock.Generation!=s.ClockGeneration||b.RunId!=s.RunId||
   b.ControlGeneration!=s.ControlGeneration||b.JournalEpoch!=s.SourceJournalEpoch||
   b.Session.CommandStream!=s.SourceSessionId||b.Session.Contract!=s.Contract||string.IsNullOrWhiteSpace(sourceId)||sourceId.Length>128)
   throw new InvalidDataException("FINANCIAL.ENTRY.EXACT_ACTUAL_SOURCE_AND_PLAN_REQUIRED");
  causal.RequireOriginalOwner(clock,originalOwner);sources.RequireActualClock(clock);
  this.envelope=envelope;this.plan=plan;this.root=root;this.clock=clock;this.causal=causal;
  this.sources=sources;owner=originalOwner;this.mapping=mapping;this.sourceId=sourceId;this.materializer=materializer??throw new ArgumentNullException(nameof(materializer));
 }
 public ImmutableArray<FinancialSnapshotGroupDispatch> ReadCompletedDispatches()
 {lock(completed)return completed.ToImmutableArray();}

 public async ValueTask OnActualSourceFrameAsync(FinancialOriginalSourceFrame actual,CancellationToken token)
 {
  if(!await serial.WaitAsync(0,token).ConfigureAwait(false))throw new InvalidOperationException("FINANCIAL.ENTRY.BUSY_NO_ENTRY_QUEUE");
  try
  {
   if(sealedEntries||failed)throw new InvalidOperationException("FINANCIAL.ENTRY.PERMANENTLY_CLOSED");
   var input=actual.Original;var raw=input.Payload;
   if(input.SourceId!=sourceId||input.SourceOrdinal<=lastObservedRaw||input.SourceOrdinal<=0||
    (ulong)input.SourceOrdinal!=raw.Ordinal||input.AvailabilityNs!=raw.AvailableNs||raw.AvailableNs!=clock.GetTimestamp()||
    actual.ActualApplySequence==0||causal.RequireCurrentRootFrame(clock,owner)!=actual.ActualCausalFrameId)
    throw new InvalidDataException("FINANCIAL.ENTRY.ACTUAL_CURRENT_SOURCE_FRAME_REQUIRED");
   // This source frame has not ACKed yet. Explicit case actions run separately AFTER
   // the real prefix ACK and protection startup; they are not native ITI descendants.
   lastObservedRaw=input.SourceOrdinal;lastActualSourceFrameId=actual.ActualCausalFrameId;lastBoundaryKind="ActualFinancialSourceBoundary";
  }
  catch{failed=true;throw;}
  finally{serial.Release();}
 }

 /// <summary>Called only after actual descendants and INPUT ACK; never turns pending work into a cut.</summary>
 public WorkerV2FinalCut? ReadActualAcknowledgedCut()
 {
  sources.RequireActualClock(clock);causal.RequireOriginalOwner(clock,owner);
  if(sources.ObservedEpoch.HasUnconfirmedFrame||causal.CaptureUsage().CurrentPendingCausalWork!=0)
   throw new InvalidOperationException("FINANCIAL.ENTRY.ACTUAL_ACK_AND_QUIESCENCE_REQUIRED");
  var ack=sources.ObservedEpoch.Acknowledged.LastOrDefault();if(ack is null)return null;
  if(ack.ActualApplySequence!=sources.ObservedEpoch.LastObservedAcknowledgedSequence)
   throw new InvalidDataException("FINANCIAL.ENTRY.ACTUAL_ACK_RECEIPT_MISMATCH");
  return new(clock.GetUtcNow(),causal.ReadQuiescentFrameSequence(),sourceId,checked((long)ack.OriginalRawOrdinal),
   ack.ActualApplySequence,lastBoundaryKind,[new(sourceId,checked((long)ack.OriginalRawOrdinal))]);
 }
 public async Task<FinancialSealedSourceCut> SealAndReadActualCutAsync(CancellationToken token)
 {
  await serial.WaitAsync(token).ConfigureAwait(false);
  try
  {
   if(seal is not null)return seal with{Cut=seal.Cut is {} prior?FinancialNativeDrainRules.CopyCut(prior):null};
   sealedEntries=true;var cut=ReadActualAcknowledgedCut();
   var path=WorkerV2Files.Within(envelope.Worker.MutableDirectory,Path.Combine(envelope.Worker.MutableDirectory,"financial-entry-seal.json"));
   await owner.RunCleanupAsync(ct=>
   {
    ct.ThrowIfCancellationRequested();WorkerV2Files.WriteImmutable(path,new{Contract="FinancialActualEntrySeal.v1",Subject=envelope.Subject,Cut=cut,
     SnapshotCase=envelope.Worker.Case,ActionTape=envelope.ClockAndCausalTape,ActualDispatchCount=completed.Count,Failed=failed,StrategyReplayAllowed=false});
    return Task.FromResult(true);
   }).ConfigureAwait(false);
   var bytes=WorkerV2Files.Read(path,1048576);var pin=new WorkerPinnedFile(path,bytes.Length,Convert.ToHexStringLower(SHA256.HashData(bytes)));
   seal=new(envelope.Subject,cut,pin);return seal with{Cut=cut is null?null:FinancialNativeDrainRules.CopyCut(cut)};
  }
  finally{serial.Release();}
 }
}
