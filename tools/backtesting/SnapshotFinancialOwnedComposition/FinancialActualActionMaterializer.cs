using System.Collections.Immutable;
using System.Text.Json;
using Ifm.SnapshotFinancialComposition;
using Ifm.SnapshotFinancialNativeJournal;
using Ifm.SnapshotFinancialOwnedInvocation;
using Ifm.SnapshotFinancialRuntimeAdapter;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotFinancialOwnedComposition;
public sealed class FinancialActualActionMaterializer:IFinancialActualActionMaterializer
{
 readonly FinancialOwnedInvocationEnvelope envelope;readonly SnapshotRuntimeProfileBinding binding;readonly WorkerPinnedFile prepared;
 readonly FinancialNativeSourceOwners sources;readonly SnapshotFinancialClock clock;readonly AttemptSupervisor owner;readonly FinancialOwnedWorkerControl control;
 public FinancialActualActionMaterializer(FinancialOwnedInvocationEnvelope envelope,SnapshotRuntimeProfileBinding binding,WorkerPinnedFile prepared,
  FinancialNativeSourceOwners sources,SnapshotFinancialClock clock,AttemptSupervisor owner,FinancialOwnedWorkerControl control)
 {
  sources.RequireActualClock(clock);var s=envelope.Subject;var b=sources.SourceBinding;
  if(clock.RunId!=s.RunId||clock.Generation!=s.ClockGeneration||owner.Identity.RunId!=s.RunId||owner.Identity.Generation!=s.ControlGeneration||
   control.RunId!=s.RunId||control.Generation!=s.ControlGeneration||b.RunId!=s.RunId||b.ControlGeneration!=s.ControlGeneration||b.WorkerGeneration!=s.ClockGeneration||b.JournalEpoch!=s.SourceJournalEpoch||b.Session.CommandStream!=s.SourceSessionId)
   throw new InvalidDataException("FINANCIAL.ACTION.ORIGINAL_OWNER_CLOCK_CONTROL_AND_SOURCE_REQUIRED");
  this.envelope=envelope;this.binding=binding;this.prepared=prepared;this.sources=sources;this.clock=clock;this.owner=owner;this.control=control;
 }
 public static FinancialActualActionOriginReceipt CaptureOrigin(FinancialOwnedSubject subject,NativeJournalBinding binding,FinancialSnapshotCaseAction action,NativeAcknowledgedJournalFrame ack,Guid actualSourceFrame)
 {
  if(binding.RunId!=subject.RunId||binding.ControlGeneration!=subject.ControlGeneration||binding.WorkerGeneration!=subject.ClockGeneration||binding.JournalEpoch!=subject.SourceJournalEpoch||binding.Session.CommandStream!=subject.SourceSessionId||
   ack.OriginalRawOrdinal!=(ulong)action.OriginalRawOrdinal||ack.AvailableNs!=action.SourceAvailableNs||ack.ActualApplySequence==0||actualSourceFrame==Guid.Empty||
   ack.ActualSourceReplayFrameId is{} observedFrame&&observedFrame!=actualSourceFrame)
   throw new InvalidDataException("FINANCIAL.ACTION.EXACT_ACTUAL_ACK_AND_SUBJECT_REQUIRED");
  FinancialActualActionOriginReceipt Missing(EsDailyFieldStatus status,string reason)=>new(1,"FinancialActualActionOriginReceipt.v1",subject,action.ActionId,(long)ack.OriginalRawOrdinal,ack.ActualApplySequence,ack.AvailableNs,actualSourceFrame,status,binding.NativeTradeEpoch,null,null,null,null,null,null,null,reason);
  if(ack.OriginalAssociations.IsDefaultOrEmpty)return Missing(EsDailyFieldStatus.NotCaptured,"This actual raw frame has no committed native trade association.");
  if(ack.OriginalAssociations.Length!=1)return Missing(EsDailyFieldStatus.SourceFault,"Multiple native associations require an explicit case selector.");
  var association=ack.OriginalAssociations[0];var committed=association.Committed;var frame=committed.Frame;
  if(association.NativeEpoch!=binding.NativeTradeEpoch||committed.Session!=binding.Session||committed.JournalEpoch!=binding.JournalEpoch||committed.FramesObservedId==Guid.Empty||committed.FramesObservedRevision<=0||
   frame.OriginalNativeEpoch!=association.NativeEpoch||frame.OriginalNativeOrdinal!=association.NativeOrdinal||frame.EventNs!=association.OriginalEventNs||frame.EventNs!=ack.EventNs||frame.OriginalNativeObservationId!=association.CommandId||association.CommandId==Guid.Empty||frame.SourceUnqualified||
   association.CommandSha256 is not{Length:64} hash||!hash.All(char.IsAsciiHexDigitLower))
   return Missing(EsDailyFieldStatus.SourceFault,"The actual committed native association does not match its owning source.");
  return new(1,"FinancialActualActionOriginReceipt.v1",subject,action.ActionId,(long)ack.OriginalRawOrdinal,ack.ActualApplySequence,ack.AvailableNs,actualSourceFrame,EsDailyFieldStatus.Present,binding.NativeTradeEpoch,association.NativeOrdinal,frame.EventNs,association.CommandId,association.CommandSha256,committed.FramesObservedId,committed.FramesObservedRevision,binding.Session.CommandStream,null);
 }
 public async Task<FinancialCapturedAction> CaptureInMemoryAsync(FinancialSnapshotAction action,NativeAcknowledgedJournalFrame? ack,Guid actualSourceFrame,FinancialActualFinancialExport financial,CancellationToken token)
 {
  await control.RequireAsync(WorkerEpochEffect.AdmitFrame,token).ConfigureAwait(false);sources.RequireActualClock(clock);
  if(action.Source.SourceAvailableNs!=clock.GetTimestamp())throw new InvalidDataException("FINANCIAL.ACTION.CURRENT_CAPTURE_TIME_REQUIRED");
  var origin=ack is null?new FinancialActualActionOriginReceipt(1,"FinancialActualActionOriginReceipt.v1",envelope.Subject,action.Source.ActionId,action.Source.OriginalRawOrdinal,0,action.Source.SourceAvailableNs,Guid.Empty,EsDailyFieldStatus.NotCaptured,Guid.Empty,null,null,null,null,null,null,null,"No source acknowledgement available at capture."):CaptureOrigin(envelope.Subject,sources.SourceBinding,action.Source,ack,actualSourceFrame);
  if(ack is not null&&(sources.ObservedEpoch.HasUnconfirmedFrame||!ReferenceEquals(ack,sources.ObservedEpoch.Acknowledged.LastOrDefault())||ack.AvailableNs!=clock.GetTimestamp()))throw new InvalidDataException("FINANCIAL.ACTION.ORIGINAL_CURRENT_ACK_REQUIRED");
  return control.CaptureActualAction(action.Source.ActionId,origin,financial);
 }
 public async Task<FinancialActualActionMaterialization> CaptureAfterActualAcknowledgementAsync(FinancialSnapshotAction action,NativeAcknowledgedJournalFrame ack,Guid actualSourceFrame,CancellationToken token)
 {
  await control.RequireAsync(WorkerEpochEffect.AdmitFrame,token).ConfigureAwait(false);sources.RequireActualClock(clock);
  if(sources.ObservedEpoch.HasUnconfirmedFrame||!ReferenceEquals(ack,sources.ObservedEpoch.Acknowledged.LastOrDefault())||ack.AvailableNs!=clock.GetTimestamp())throw new InvalidDataException("FINANCIAL.ACTION.ORIGINAL_CURRENT_ACK_REQUIRED");
  var descriptor=FinancialMaterializedCaseRules.Read<FinancialPreparedTemplateDescriptor>(prepared,envelope.Worker.MutableDirectory,1048576);
  var origin=CaptureOrigin(envelope.Subject,sources.SourceBinding,action.Source,ack,actualSourceFrame);
  var authored=new FinancialMaterializedAction(action.Source.ActionId,action.Source.OriginalRawOrdinal,action.Source.SourceAvailableNs,action.Source.ActionSequence,action.Source.GroupId,action.Source.TriggerKind);
  FinancialActualOriginRules.RequireReceipt(envelope.Subject,sources.SourceBinding.NativeTradeEpoch,authored,origin);
  var transport=binding.Manifest.TransportLimits??throw new InvalidDataException("FINANCIAL.ACTION.EXPLICIT_LIMITS_REQUIRED");var limits=new EsDailyCanonicalLimits(transport.MaximumDepth,transport.MaximumSnapshotBytes,transport.MaximumCollectionCount);
  var snapshots=action.Snapshots.Select(s=>FinancialActualOriginRules.BindOriginFields(s,origin)).Select(s=>s with{SnapshotHash=EsDailyCanonical.Hash(EsDailyCanonical.SnapshotValue(s),limits)}).ToImmutableArray();
  var map=descriptor.EvaluationMap.Where(m=>action.Snapshots.Any(s=>s.Identity.EvaluationId==m.MaterializedEvaluationId)).ToImmutableArray();
  var directory=Path.Combine(envelope.Worker.MutableDirectory,"actual-action-inputs",action.Source.ActionId.ToString("N"));WorkerV2Files.Within(envelope.Worker.MutableDirectory,directory);if(Directory.Exists(directory))throw new InvalidOperationException("FINANCIAL.ACTION.ALREADY_CAPTURED_NO_REPLAY");Directory.CreateDirectory(directory);
  async Task<WorkerPinnedFile> Write(string name,object value)
  {
   await control.RequireAsync(WorkerEpochEffect.AdmitFrame,token).ConfigureAwait(false);
   if(clock.GetTimestamp()!=ack.AvailableNs||!ReferenceEquals(ack,sources.ObservedEpoch.Acknowledged.LastOrDefault())||sources.ObservedEpoch.HasUnconfirmedFrame)throw new InvalidDataException("FINANCIAL.ACTION.ACK_CHANGED_DURING_CAPTURE");
   var bytes=JsonSerializer.SerializeToUtf8Bytes(value,EsDailySnapshotJson.CreateOptions());if(bytes.Length>33554432)throw new InvalidDataException("FINANCIAL.ACTION.OUTPUT_BYTE_BOUND");var path=Path.Combine(directory,name);
   await owner.RunIoAsync(async ct=>{await using var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read,65536,true);await file.WriteAsync(bytes,ct);await file.FlushAsync(ct);file.Flush(true);return true;},token).ConfigureAwait(false);
   await control.RequireAsync(WorkerEpochEffect.AdmitFrame,token).ConfigureAwait(false);return new(path,bytes.Length,WorkerV2Files.Hash(bytes));
  }
  var originPin=await Write("actual-origin.json",origin);var inputPin=await Write("final-snapshot-inputs.json",new FinancialMaterializedSnapshotInputs(1,"FinancialMaterializedSnapshotInputs.v1",envelope.Subject,envelope.Worker.Case,envelope.ClockAndCausalTape,snapshots));
  var diff=await Write("actual-origin-diff.json",new FinancialActualOriginDiff(1,"FinancialActualOriginDiff.v1",envelope.Subject,prepared,action.Source.ActionId,inputPin,originPin,map.Select(m=>new FinancialMaterializedEvaluationDiff(m.TemplateEvaluationId,m.MaterializedEvaluationId,FinancialActualOriginRules.ChangedPaths(action.Snapshots.Single(s=>s.Identity.EvaluationId==m.MaterializedEvaluationId),snapshots.Single(s=>s.Identity.EvaluationId==m.MaterializedEvaluationId)).ToImmutableArray())).ToImmutableArray()));
  var actualPin=await Write("actual-action-inputs.json",new FinancialActualActionInputs(1,"FinancialActualActionInputs.v1",envelope.Subject,prepared,action.Source.ActionId,inputPin,originPin,diff,map));
  var verified=FinancialActualActionInputRules.Require(envelope,prepared,sources.SourceBinding.NativeTradeEpoch,actualPin,binding);return new(actualPin,verified.Origin,verified.Snapshots);
 }
}
