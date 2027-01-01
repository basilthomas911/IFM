using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotFinancialOwnedInvocation;
public static class FinancialPreparedTemplateRules
{
 public static FinancialPreparedTemplateDescriptor Require(FinancialOwnedInvocationEnvelope e,FinancialPreparedOwners prepared,SnapshotRuntimeProfileBinding binding)
 {
  var pin=prepared.PreparedTemplateInputs??throw new InvalidDataException("FINANCIAL.PREPARED.IMMUTABLE_TEMPLATE_INPUTS_REQUIRED");var d=FinancialMaterializedCaseRules.Read<FinancialPreparedTemplateDescriptor>(pin,e.Worker.MutableDirectory,1048576);
  if(d.Version!=1||d.Contract!="FinancialPreparedTemplateDescriptor.v1"||d.Subject!=e.Subject||prepared.Subject!=e.Subject||d.OriginalTemplateCase!=e.Worker.Case||d.AuthoredActionTape!=e.ClockAndCausalTape||d.OriginBinding!="DeferredUntilActualAcknowledgement"||d.ActualPreparedRawOrdinal<=0||d.ActualPreparedOriginalNs<=0||prepared.MaterializedCaseInputs is not null)throw new InvalidDataException("FINANCIAL.PREPARED.NO_FUTURE_ACTUAL_ORIGIN_CLAIM");
  foreach(var p in new[]{d.SnapshotTemplateInputs,d.TemplateActions,d.ActualAssignedExport,d.ActualPreparedPrefix,d.WhitelistDiff})FinancialMaterializedCaseRules.ReadBytes(p,e.Worker.MutableDirectory,33554432);
  var input=FinancialMaterializedCaseRules.Read<FinancialPreparedSnapshotTemplateInputs>(d.SnapshotTemplateInputs,e.Worker.MutableDirectory,33554432);
  if(input.Version!=1||input.Contract!="FinancialPreparedSnapshotTemplateInputs.v1"||input.Subject!=e.Subject||input.OriginalTemplateCase!=e.Worker.Case||input.AuthoredActionTape!=e.ClockAndCausalTape)throw new InvalidDataException("FINANCIAL.PREPARED.TEMPLATE_HEADER_MISMATCH");
  var limits=binding.Manifest.TransportLimits??throw new InvalidDataException("FINANCIAL.PREPARED.CANONICAL_LIMITS_REQUIRED");var original=FinancialMaterializedCaseRules.ReadTemplateSnapshots(e.Worker.Case);FinancialMaterializedCaseRules.RequireSnapshots(original,input.Snapshots,d.EvaluationMap,new(limits.MaximumDepth,limits.MaximumSnapshotBytes,limits.MaximumCollectionCount));
  foreach(var map in d.EvaluationMap){var a=original.Single(x=>x.Identity.EvaluationId==map.TemplateEvaluationId);var b=input.Snapshots.Single(x=>x.Identity.EvaluationId==map.MaterializedEvaluationId);RequireUnchangedOrigin(a,b);}
  var technical=new FinancialMaterializedCaseDescriptor(1,"FinancialMaterializedCaseDescriptor.v1",d.Subject,d.OriginalTemplateCase,d.AuthoredActionTape,d.SnapshotTemplateInputs,d.TemplateActions,d.ActualAssignedExport,d.ActualPreparedPrefix,d.WhitelistDiff,d.EvaluationMap);
  var authored=FinancialMaterializedCaseRules.Read<FinancialMaterializedActionTape>(e.ClockAndCausalTape,e.Worker.MutableDirectory,4194304);var actions=FinancialMaterializedCaseRules.Read<FinancialMaterializedActionTape>(d.TemplateActions,e.Worker.MutableDirectory,4194304);FinancialMaterializedActionRules.Require(authored,actions,technical,original,input.Snapshots);
  if(actions.Actions.Any(x=>x.OriginalRawOrdinal<=d.ActualPreparedRawOrdinal||x.SourceAvailableNs<d.ActualPreparedOriginalNs))throw new InvalidDataException("FINANCIAL.PREPARED.ACTION_MUST_FOLLOW_ACTUAL_PREPARATION_PREFIX");
  FinancialMaterializedDiffRules.Require(FinancialMaterializedCaseRules.Read<FinancialMaterializedWhitelistDiff>(d.WhitelistDiff,e.Worker.MutableDirectory,33554432),technical,original,input.Snapshots);RequireActualPrefix(e,prepared,d);return d;
 }
 public static void RequireUnchangedOrigin(EsDailyStrategySnapshot before,EsDailyStrategySnapshot after)
 {var l=JsonSerializer.SerializeToElement(before.ObservationCut,EsDailySnapshotJson.CreateOptions());var r=JsonSerializer.SerializeToElement(after.ObservationCut,EsDailySnapshotJson.CreateOptions());if(!JsonElement.DeepEquals(l,r))throw new InvalidDataException("FINANCIAL.PREPARED.ORIGIN_FIELDS_REMAIN_AUTHORED_UNTIL_ACTUAL_ACK");}
 static void RequireActualPrefix(FinancialOwnedInvocationEnvelope e,FinancialPreparedOwners prepared,FinancialPreparedTemplateDescriptor d)
 {
  using var doc=JsonDocument.Parse(FinancialMaterializedCaseRules.ReadBytes(d.ActualPreparedPrefix,e.Worker.MutableDirectory,33554432));var p=doc.RootElement;var subject=JsonSerializer.Deserialize<FinancialOwnedSubject>(p.GetProperty("subject"),EsDailySnapshotJson.CreateOptions());var b=p.GetProperty("binding");var ack=p.GetProperty("actualAcknowledgedPrefix");
  if(subject!=e.Subject||p.GetProperty("originalClockNanoseconds").GetInt64()!=d.ActualPreparedOriginalNs||ack.GetProperty("originalRawOrdinal").GetUInt64()!=(ulong)d.ActualPreparedRawOrdinal||ack.GetProperty("availableNs").GetInt64()!=d.ActualPreparedOriginalNs||ack.GetProperty("actualApplySequence").GetUInt64()==0||b.GetProperty("runId").GetGuid()!=e.Subject.RunId||b.GetProperty("controlGeneration").GetInt64()!=e.Subject.ControlGeneration||b.GetProperty("workerGeneration").GetGuid()!=e.Subject.ClockGeneration||b.GetProperty("nativeTradeEpoch").GetGuid()!=prepared.ActualProducerEpoch||b.GetProperty("journalEpoch").GetGuid()!=e.Subject.SourceJournalEpoch)throw new InvalidDataException("FINANCIAL.PREPARED.AUTHENTIC_PREFIX_HEADER_REQUIRED");
 }
}
