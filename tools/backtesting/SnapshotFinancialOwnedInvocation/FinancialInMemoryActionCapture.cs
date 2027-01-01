using System.Collections.Immutable;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotFinancialOwnedInvocation;
public sealed record FinancialCapturedAction(Guid ActionId,FinancialOwnedSubject Subject,WorkerPinnedFile PreparedTemplateInputs,FinancialActualActionOriginReceipt Origin,FinancialActualFinancialExport FinancialExport,ImmutableArray<EsDailyStrategySnapshot> Snapshots);
public sealed record FinancialCapturedActionBindingReceipt(Guid ActionId,EsDailyFieldStatus OriginStatus);
/// <summary>Prepared pins are read once at startup. Per-action validation performs no disk I/O.</summary>
public sealed class FinancialInMemoryActionCapture
{
 readonly FinancialOwnedInvocationEnvelope envelope;readonly WorkerPinnedFile prepared;readonly FinancialPreparedTemplateDescriptor descriptor;
 readonly FinancialMaterializedActionTape authored,scheduled;readonly FinancialPreparedSnapshotTemplateInputs templates;readonly EsDailyCanonicalLimits limits;
 public FinancialInMemoryActionCapture(FinancialOwnedInvocationEnvelope e,WorkerPinnedFile p,SnapshotRuntimeProfileBinding binding)
 {
  envelope=e;prepared=p;descriptor=FinancialMaterializedCaseRules.Read<FinancialPreparedTemplateDescriptor>(p,e.Worker.MutableDirectory,1048576);
  if(descriptor.Subject!=e.Subject||descriptor.OriginalTemplateCase!=e.Worker.Case||descriptor.AuthoredActionTape!=e.ClockAndCausalTape||descriptor.OriginBinding!="DeferredUntilActualAcknowledgement")throw new InvalidDataException("FINANCIAL.CAPTURE.ORIGINAL_PREPARED_BINDING_REQUIRED");
  authored=FinancialMaterializedCaseRules.Read<FinancialMaterializedActionTape>(e.ClockAndCausalTape,e.Worker.MutableDirectory,4194304);
  scheduled=FinancialMaterializedCaseRules.Read<FinancialMaterializedActionTape>(descriptor.TemplateActions,e.Worker.MutableDirectory,4194304);
  templates=FinancialMaterializedCaseRules.Read<FinancialPreparedSnapshotTemplateInputs>(descriptor.SnapshotTemplateInputs,e.Worker.MutableDirectory,33554432);
  if(descriptor.Version!=1||descriptor.Contract!="FinancialPreparedTemplateDescriptor.v1"||templates.Version!=1||templates.Contract!="FinancialPreparedSnapshotTemplateInputs.v1"||templates.Subject!=e.Subject||templates.OriginalTemplateCase!=e.Worker.Case||templates.AuthoredActionTape!=e.ClockAndCausalTape||authored.Version!=1||authored.Contract!="FinancialSnapshotActionTape.v1"||scheduled.Version!=1||scheduled.Contract!="FinancialSnapshotActionTape.v1"||authored.Subject!=e.Subject||scheduled.Subject!=e.Subject||authored.SnapshotCase!=e.Worker.Case||scheduled.SnapshotCase!=e.Worker.Case)throw new InvalidDataException("FINANCIAL.CAPTURE.EXACT_TEMPLATE_AND_TAPE_SUBJECT_REQUIRED");
  var b=binding.Manifest.TransportLimits??throw new InvalidDataException("FINANCIAL.CAPTURE.EXPLICIT_LIMITS_REQUIRED");limits=new(b.MaximumDepth,b.MaximumSnapshotBytes,b.MaximumCollectionCount);
 }
 ImmutableArray<EsDailyStrategySnapshot> Before(Guid id,Guid epoch,FinancialActualActionOriginReceipt origin)
 {
  var action=authored.Actions.SingleOrDefault(x=>x.ActionId==id)??throw new InvalidDataException("FINANCIAL.CAPTURE.AUTHORED_ACTION_REQUIRED");
  if(action.OriginalRawOrdinal<=descriptor.ActualPreparedRawOrdinal||action.SourceAvailableNs<descriptor.ActualPreparedOriginalNs)throw new InvalidDataException("FINANCIAL.CAPTURE.POST_PREPARATION_SOURCE_REQUIRED");
  if(origin.ActualApplySequence!=0)FinancialActualOriginRules.RequireReceipt(envelope.Subject,epoch,action,origin);
  else if(origin.Version!=1||origin.Contract!="FinancialActualActionOriginReceipt.v1"||origin.Subject!=envelope.Subject||origin.ActionId!=id||origin.ActualOriginalRawOrdinal!=action.OriginalRawOrdinal||origin.ActualAvailableNs!=action.SourceAvailableNs||origin.Status!=EsDailyFieldStatus.NotCaptured||origin.ActualSourceCausalFrameId!=Guid.Empty||origin.NativeTradeEpoch!=Guid.Empty||origin.NativeOrdinal is not null||origin.EventNs is not null||origin.OriginalCommandId is not null||origin.OriginalCommandSha256 is not null||origin.CommittedEventId is not null||origin.CommittedStreamRevision is not null||origin.CommittedOwnerStream is not null||string.IsNullOrWhiteSpace(origin.Reason))throw new InvalidDataException("FINANCIAL.CAPTURE.UNOBSERVED_ORIGIN_MUST_NOT_INVENT_PROOF");
  var item=scheduled.Actions.Single(x=>x.ActionId==id);var group=templates.Snapshots.Where(x=>x.Identity.GroupId==item.GroupId).ToImmutableArray();
  if(group.Length!=4||group.Select(x=>x.Identity.StrategyCode).Distinct().Count()!=4||group.Select(x=>x.Identity.EvaluationId).Distinct().Count()!=4)throw new InvalidDataException("FINANCIAL.CAPTURE.FOUR_DISTINCT_TARGETS_REQUIRED");return group;
 }
 public FinancialCapturedAction Capture(Guid id,Guid epoch,FinancialActualActionOriginReceipt origin,FinancialActualFinancialExport export)
 {
  var group=Before(id,epoch,origin);
  var frozen=System.Text.Json.JsonSerializer.Deserialize<FinancialActualFinancialExport>(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(export,EsDailySnapshotJson.CreateOptions()),EsDailySnapshotJson.CreateOptions())??throw new InvalidDataException("FINANCIAL.CAPTURE.EXPORT_REQUIRED");
  return new(id,envelope.Subject,prepared,origin,frozen,group.Select(s=>FinancialActualFinancialExportRules.Apply(s,origin,frozen,limits)).ToImmutableArray());
 }
 public void Require(FinancialCapturedAction action,Guid epoch)
 {
  if(action.Subject!=envelope.Subject||action.PreparedTemplateInputs!=prepared||action.ActionId==Guid.Empty||action.ActionId!=action.Origin.ActionId||action.Snapshots.IsDefault||action.Snapshots.Length!=4)throw new InvalidDataException("FINANCIAL.CAPTURE.EXACT_SUBJECT_PREPARATION_AND_ACTION_REQUIRED");
  foreach(var s in Before(action.ActionId,epoch,action.Origin)){var matches=action.Snapshots.Where(a=>a.Identity.EvaluationId==s.Identity.EvaluationId).ToArray();if(matches.Length!=1)throw new InvalidDataException("FINANCIAL.CAPTURE.EXACT_TARGET_IDENTITY_REQUIRED");FinancialActualFinancialExportRules.Require(s,matches[0],action.Origin,action.FinancialExport,limits);}
 }
}

