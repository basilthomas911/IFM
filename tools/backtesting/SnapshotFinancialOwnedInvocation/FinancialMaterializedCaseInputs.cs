using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotFinancialOwnedInvocation;
public sealed record FinancialMaterializedEvaluation(string TemplateEvaluationId,string MaterializedEvaluationId,EsDailyStrategyCode StrategyCode);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record FinancialMaterializedCaseDescriptor(int Version,string Contract,FinancialOwnedSubject Subject,WorkerPinnedFile OriginalTemplateCase,WorkerPinnedFile AuthoredActionTape,WorkerPinnedFile SnapshotInputs,WorkerPinnedFile MaterializedActions,WorkerPinnedFile ActualAssignedExport,WorkerPinnedFile ActualSourcePrefix,WorkerPinnedFile WhitelistDiff,ImmutableArray<FinancialMaterializedEvaluation> EvaluationMap);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record FinancialMaterializedSnapshotInputs(int Version,string Contract,FinancialOwnedSubject Subject,WorkerPinnedFile OriginalTemplateCase,WorkerPinnedFile AuthoredActionTape,ImmutableArray<EsDailyStrategySnapshot> Snapshots);
public static class FinancialMaterializedCaseRules
{
 public const int MaximumDescriptorBytes=1048576,MaximumInputBytes=33554432;
 public static FinancialMaterializedCaseDescriptor Require(FinancialOwnedInvocationEnvelope envelope,FinancialPreparedOwners prepared,SnapshotRuntimeProfileBinding binding)
 {
  var pin=prepared.MaterializedCaseInputs??throw new InvalidDataException("FINANCIAL.MATERIALIZED.ACTUAL_INPUT_DESCRIPTOR_REQUIRED");
  var descriptor=Read<FinancialMaterializedCaseDescriptor>(pin,envelope.Worker.MutableDirectory,MaximumDescriptorBytes);
  if(prepared.Subject!=envelope.Subject||descriptor.Version!=1||descriptor.Contract!="FinancialMaterializedCaseDescriptor.v1"||descriptor.Subject!=envelope.Subject||descriptor.OriginalTemplateCase!=envelope.Worker.Case||descriptor.AuthoredActionTape!=envelope.ClockAndCausalTape||descriptor.EvaluationMap.IsDefaultOrEmpty||descriptor.EvaluationMap.Length>16384)throw new InvalidDataException("FINANCIAL.MATERIALIZED.ORIGINAL_SUBJECT_TEMPLATE_AND_TAPE_REQUIRED");
  foreach(var p in new[]{descriptor.SnapshotInputs,descriptor.MaterializedActions,descriptor.ActualAssignedExport,descriptor.ActualSourcePrefix,descriptor.WhitelistDiff})ReadBytes(p,envelope.Worker.MutableDirectory,MaximumInputBytes);
  var input=Read<FinancialMaterializedSnapshotInputs>(descriptor.SnapshotInputs,envelope.Worker.MutableDirectory,MaximumInputBytes);
  if(input.Version!=1||input.Contract!="FinancialMaterializedSnapshotInputs.v1"||input.Subject!=envelope.Subject||input.OriginalTemplateCase!=envelope.Worker.Case||input.AuthoredActionTape!=envelope.ClockAndCausalTape||input.Snapshots.IsDefaultOrEmpty||input.Snapshots.Length!=descriptor.EvaluationMap.Length)throw new InvalidDataException("FINANCIAL.MATERIALIZED.SNAPSHOT_ONLY_INPUTS_REQUIRED");
  var limits=binding.Manifest.TransportLimits??throw new InvalidDataException("FINANCIAL.MATERIALIZED.EXPLICIT_CANONICAL_LIMITS_REQUIRED");var canonical=new EsDailyCanonicalLimits(limits.MaximumDepth,limits.MaximumSnapshotBytes,limits.MaximumCollectionCount);
  var template=ReadTemplateSnapshots(envelope.Worker.Case);RequireSnapshots(template,input.Snapshots,descriptor.EvaluationMap,canonical);var authored=Read<FinancialMaterializedActionTape>(envelope.ClockAndCausalTape,envelope.Worker.MutableDirectory,MaximumInputBytes);var materialized=Read<FinancialMaterializedActionTape>(descriptor.MaterializedActions,envelope.Worker.MutableDirectory,MaximumInputBytes);FinancialMaterializedActionRules.Require(authored,materialized,descriptor,template,input.Snapshots);var diff=Read<FinancialMaterializedWhitelistDiff>(descriptor.WhitelistDiff,envelope.Worker.MutableDirectory,MaximumInputBytes);FinancialMaterializedDiffRules.Require(diff,descriptor,template,input.Snapshots);return descriptor;
 }
 public static ImmutableArray<EsDailyStrategySnapshot> ReadTemplateSnapshots(WorkerPinnedFile pin)
 {
  var bytes=ReadBytes(pin,null,MaximumInputBytes);using var doc=JsonDocument.Parse(bytes);var json=doc.RootElement.GetProperty("snapshots");return JsonSerializer.Deserialize<ImmutableArray<EsDailyStrategySnapshot>>(json,EsDailySnapshotJson.CreateOptions());
 }
 public static void RequireSnapshots(ImmutableArray<EsDailyStrategySnapshot> original,ImmutableArray<EsDailyStrategySnapshot> actual,ImmutableArray<FinancialMaterializedEvaluation> map,EsDailyCanonicalLimits limits)
 {
  if(original.IsDefaultOrEmpty||actual.IsDefaultOrEmpty||original.Length!=actual.Length||map.Length!=actual.Length||map.Select(x=>x.TemplateEvaluationId).Distinct(StringComparer.Ordinal).Count()!=map.Length||map.Select(x=>x.MaterializedEvaluationId).Distinct(StringComparer.Ordinal).Count()!=map.Length)throw new InvalidDataException("FINANCIAL.MATERIALIZED.EXACT_EVALUATION_BIJECTION_REQUIRED");
  foreach(var m in map){var before=original.SingleOrDefault(s=>s.Identity.EvaluationId==m.TemplateEvaluationId);var after=actual.SingleOrDefault(s=>s.Identity.EvaluationId==m.MaterializedEvaluationId);if(before is null||after is null||before.Identity.StrategyCode!=m.StrategyCode||after.Identity.StrategyCode!=m.StrategyCode||after.SnapshotHash!=EsDailyCanonical.Hash(EsDailyCanonical.SnapshotValue(after),limits))throw new InvalidDataException("FINANCIAL.MATERIALIZED.IDENTITY_OR_CANONICAL_HASH_MISMATCH");FinancialMaterializedWhitelistRules.Require(before,after);FinancialMaterializedNumericRules.RequireDecisionNumbersUnchanged(before,after);}
  foreach(var group in actual.GroupBy(s=>s.Identity.GroupId))if(group.Count()!=4||!group.Select(s=>s.Identity.StrategyCode).ToHashSet().SetEquals(Enum.GetValues<EsDailyStrategyCode>()))throw new InvalidDataException("FINANCIAL.MATERIALIZED.EXACT_FOUR_TARGET_GROUPS_REQUIRED");
 }
 public static T Read<T>(WorkerPinnedFile pin,string root,int maximum)=>JsonSerializer.Deserialize<T>(ReadBytes(pin,root,maximum),EsDailySnapshotJson.CreateOptions())??throw new InvalidDataException("FINANCIAL.MATERIALIZED.EMPTY_INPUT");
 public static byte[] ReadBytes(WorkerPinnedFile pin,string? root,int maximum)
 {if(root is not null)WorkerV2Files.Within(root,pin.Path);if(pin.Bytes is <1||pin.Bytes>maximum)throw new InvalidDataException("FINANCIAL.MATERIALIZED.PIN_BYTE_BOUND");var bytes=WorkerV2Files.Read(pin.Path,maximum);if(bytes.LongLength!=pin.Bytes||WorkerV2Files.Hash(bytes)!=pin.Sha256)throw new InvalidDataException("FINANCIAL.MATERIALIZED.INPUT_PIN_CHANGED");WorkerV2Files.RejectDuplicateProperties(bytes);return bytes;}
}



