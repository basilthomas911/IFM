using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ifm.SnapshotFinancialComposition;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotFinancialOwnedComposition;
public sealed record FinancialPreparedTemplateFiles(WorkerPinnedFile Descriptor,WorkerPinnedFile SnapshotTemplateInputs,WorkerPinnedFile TemplateActions,WorkerPinnedFile ActualAssignedExport,WorkerPinnedFile ActualPreparedPrefix,WorkerPinnedFile WhitelistDiff);
/// <summary>Rebinds declared controlled inputs to actual runtime references. No oracle is read,
/// no decision value is fitted, and an actual owning export remains separate from authored facts.</summary>
public static partial class FinancialCaseMaterializer
{
 public static long LogicalPublicationCutNs(long originalCutNs)
 {
  if(originalCutNs<=0)throw new InvalidDataException("FINANCIAL.MATERIALIZER.ORIGINAL_KNOWLEDGE_CUT_REQUIRED");
  var logical=checked((ReplayInputMerge.ClockInstant(originalCutNs).UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100);
  if(logical<originalCutNs||logical-originalCutNs>99)throw new InvalidDataException("FINANCIAL.MATERIALIZER.EXACT_TIM03_MAPPING_REQUIRED");return logical;
 }
 public static ImmutableArray<EsDailyStrategySnapshot> RebindInputs(FinancialOwnedSubject subject,
  ImmutableArray<EsDailyStrategySnapshot> template,EsDailyAuthorizedSnapshotProjection actual,EsDailyCanonicalLimits limits)
 {
  if(subject.RunId==Guid.Empty||actual.Contract!=subject.Contract||actual.AvailableNs<=0||actual.WorkflowTargets is null||
   !actual.WorkflowTargets.Keys.ToHashSet().SetEquals(Enum.GetValues<EsDailyStrategyCode>())||template.IsDefaultOrEmpty||template.Length>16384)
   throw new InvalidDataException("FINANCIAL.MATERIALIZER.ACTUAL_ASSIGNED_EXPORT_REQUIRED");
  var scope=subject.RunId.ToString("D");var result=ImmutableArray.CreateBuilder<EsDailyStrategySnapshot>();
  foreach(var before in template)
  {
   var target=actual.WorkflowTargets[before.Identity.StrategyCode];
   var configuration=target.Configuration??throw new InvalidDataException("FINANCIAL.MATERIALIZER.ACTUAL_CONFIGURATION_ABSENT");
   RequireSameBusinessInputs(before.Configuration,configuration,"Configuration",["bundleId","contentSha256","effectiveStartNs","effectiveEndNs","publicationReceipt"]);
   var catalog=target.Catalog??throw new InvalidDataException("FINANCIAL.MATERIALIZER.ACTUAL_CATALOG_ABSENT");
   RequireSameBusinessInputs(before.Catalog,catalog,"Catalog",["deploymentId","capabilitySha256","receipt"]);
   if(before.Configuration.Value is null||configuration.Value is null||before.Catalog.Value is null||catalog.Value is null)
    throw new InvalidDataException("FINANCIAL.MATERIALIZER.PRESENT_CONFIGURATION_AND_CATALOG_REQUIRED");
   var id=before.Identity;var strategy=id.StrategyCode.ToString();
   var after=before with{
    Identity=id with{EvaluationScopeId=scope,EvaluationId=EsDailyCanonicalIdentity.EvaluationId(id.Namespace,scope,id.OriginalTriggerId,strategy,limits),
     SnapshotId=EsDailyCanonicalIdentity.SnapshotId(id.Namespace,scope,id.OriginalTriggerId,strategy,limits),GroupId=EsDailyCanonicalIdentity.GroupId(id.Namespace,scope,id.OriginalTriggerId,limits)},
    Configuration=before.Configuration with{Value=before.Configuration.Value with{BundleId=Reference(before.Configuration.Value.BundleId,configuration.Value.BundleId),ContentSha256=Reference(before.Configuration.Value.ContentSha256,configuration.Value.ContentSha256),
     EffectiveStartNs=PublicationInstant(before.Configuration.Value.EffectiveStartNs,configuration.Value.EffectiveStartNs),EffectiveEndNs=PublicationInstant(before.Configuration.Value.EffectiveEndNs,configuration.Value.EffectiveEndNs)}},
    Catalog=before.Catalog with{Value=before.Catalog.Value with{DeploymentId=Reference(before.Catalog.Value.DeploymentId,catalog.Value.DeploymentId),CapabilitySha256=Reference(before.Catalog.Value.CapabilitySha256,catalog.Value.CapabilitySha256)}}
   };
   var calculationKey=TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition.EsDailyCapturedRiskAuthorityCodec.ExtensionKey;
   if(before.Extensions.ContainsKey(calculationKey))after=after with{Extensions=after.Extensions.SetItem(calculationKey,FinancialMaterializedCalculationScope.Bind(before,after.Identity))};
   var recipeKey=TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition.EsDailyProtectionConstructionRecipeCodec.ExtensionKey;
   if(target.Extensions is{} metadata&&metadata.TryGetValue(recipeKey,out var actualRecipe))after=after with{Extensions=after.Extensions.SetItem(recipeKey,FinancialMaterializedProtectionReferences.Bind(before,actualRecipe,configuration))};
   after=after with{SnapshotHash=EsDailyCanonical.Hash(EsDailyCanonical.SnapshotValue(after),limits)};
   FinancialMaterializedWhitelistRules.Require(before,after);FinancialMaterializedNumericRules.RequireDecisionNumbersUnchanged(before,after);result.Add(after);
  }
  return result.ToImmutable();
 }
 static EsDailyField<string> Reference(EsDailyField<string> authored,EsDailyField<string> actual)
 {
  // A runtime reference cannot turn authored missing evidence into Present.
  // The complete actual publication remains independently pinned in the descriptor.
  if(authored.Status!=EsDailyFieldStatus.Present)return authored;
  if(actual.Status!=EsDailyFieldStatus.Present||string.IsNullOrWhiteSpace(actual.Value))throw new InvalidDataException("FINANCIAL.MATERIALIZER.ACTUAL_REFERENCE_ABSENT");
  return authored with{Value=actual.Value};
 }
 static EsDailyField<EsDailyNumber> PublicationInstant(EsDailyField<EsDailyNumber> authored,EsDailyField<EsDailyNumber> actual)
 {
  if(authored.Status!=EsDailyFieldStatus.Present)return authored;
  if(actual.Status!=EsDailyFieldStatus.Present||actual.Value is null||authored.Value is null||
   actual.Value.NumericType!=EsDailyNumericType.Int64||authored.Value.NumericType!=EsDailyNumericType.Int64||actual.Value.Unit!=authored.Value.Unit||
   !long.TryParse(actual.Value.ExactText,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out var instant)||instant<=0)
   throw new InvalidDataException("FINANCIAL.MATERIALIZER.ACTUAL_PUBLICATION_INSTANT_REQUIRED");
  // Preserve structural/producer tags, bind the actual interval, and leave the
  // strategy's current-time eligibility decision to its normal operators.
  return authored with{Value=authored.Value with{ExactText=actual.Value.ExactText}};
 }
 static void RequireSameBusinessInputs<T>(EsDailyField<T> authored,EsDailyField<T> actual,string section,string[] referenceFields) where T:class
 {
  if(authored.Status!=actual.Status||authored.Status!=EsDailyFieldStatus.Present||authored.Value is null||actual.Value is null)
   throw new InvalidDataException("FINANCIAL.MATERIALIZER.ACTUAL_BUSINESS_AVAILABILITY_MISMATCH:"+section);
  var options=EsDailySnapshotJson.CreateOptions();var left=JsonSerializer.SerializeToNode(authored.Value,options)!.AsObject();var right=JsonSerializer.SerializeToNode(actual.Value,options)!.AsObject();
  foreach(var name in referenceFields){left.Remove(name);right.Remove(name);}
  // Receipts, diagnostic labels and numeric producer/display names are provenance.
  // Types, units, exact numbers, statuses, booleans, enums, arrays and all policy values remain exact.
  void Strip(JsonNode? node){if(node is JsonObject obj){foreach(var key in new[]{"sourceReceipt","knownThroughWatermark","rawDiagnostic","reason","producerVersion","displayText"})obj.Remove(key);foreach(var item in obj.ToArray())Strip(item.Value);}else if(node is JsonArray arr)foreach(var item in arr)Strip(item);}
  Strip(left);Strip(right);if(!JsonNode.DeepEquals(left,right))throw new InvalidDataException("FINANCIAL.MATERIALIZER.ACTUAL_BUSINESS_INPUT_MISMATCH:"+section);
 }
 public static async Task<FinancialPreparedTemplateFiles> WritePreparedAsync(FinancialOwnedInvocationEnvelope envelope,FinancialProtectionNativeRecipe native,
  SnapshotRuntimeProfileBinding binding,EsDailyAuthorizedSnapshotProjection actual,FinancialNativeSourceOwners sources,
  SnapshotFinancialClock clock,AttemptSupervisor owner,FinancialOwnedWorkerControl control,long preparationLastRawOrdinal,CancellationToken token)
 {
  var subject=envelope.Subject;sources.RequireActualClock(clock);var source=sources.SourceBinding;
  var ack=sources.ObservedEpoch.Acknowledged.LastOrDefault()??throw new InvalidDataException("FINANCIAL.MATERIALIZER.ACTUAL_ACK_REQUIRED");var cut=clock.GetTimestamp();
  if(subject!=native.Subject||native.ClockAndCausalTape!=envelope.ClockAndCausalTape||clock.RunId!=subject.RunId||clock.Generation!=subject.ClockGeneration||
   owner.Identity.RunId!=subject.RunId||owner.Identity.Generation!=subject.ControlGeneration||control.RunId!=subject.RunId||control.Generation!=subject.ControlGeneration||control.BusinessAdmissionEstablished||
   source.RunId!=subject.RunId||source.ControlGeneration!=subject.ControlGeneration||source.WorkerGeneration!=subject.ClockGeneration||source.NativeTradeEpoch!=native.NativeTradeEpoch||
   source.JournalEpoch!=subject.SourceJournalEpoch||source.Session.CommandStream!=subject.SourceSessionId||source.Session.Contract!=subject.Contract||actual.Session!=source.Session.Date||
   actual.AvailableNs>LogicalPublicationCutNs(cut)||ack.AvailableNs!=cut||preparationLastRawOrdinal<=0||ack.OriginalRawOrdinal!=(ulong)preparationLastRawOrdinal||
   ack.ActualApplySequence!=sources.ObservedEpoch.LastObservedAcknowledgedSequence||sources.ObservedEpoch.HasUnconfirmedFrame)
   throw new InvalidDataException("FINANCIAL.MATERIALIZER.ORIGINAL_CLOCK_OWNER_AND_PREFIX_REQUIRED");
  await control.RequireAsync(WorkerEpochEffect.Startup,token).ConfigureAwait(false);
  var transport=binding.Manifest.TransportLimits??throw new InvalidDataException("FINANCIAL.MATERIALIZER.CANONICAL_LIMITS_REQUIRED");var limits=new EsDailyCanonicalLimits(transport.MaximumDepth,transport.MaximumSnapshotBytes,transport.MaximumCollectionCount);
  var original=FinancialMaterializedCaseRules.ReadTemplateSnapshots(envelope.Worker.Case);var snapshots=RebindInputs(subject,original,actual,limits);
  var mapping=original.Zip(snapshots).Select(p=>new FinancialMaterializedEvaluation(p.First.Identity.EvaluationId,p.Second.Identity.EvaluationId,p.First.Identity.StrategyCode)).ToImmutableArray();
  var authored=FinancialMaterializedCaseRules.Read<FinancialMaterializedActionTape>(envelope.ClockAndCausalTape,envelope.Worker.MutableDirectory,4194304);
  if(authored.OriginalRawSource!=native.OriginalRawSource)throw new InvalidDataException("FINANCIAL.MATERIALIZER.ORIGINAL_RAW_SOURCE_SUBSTITUTED");
  var groups=original.Zip(snapshots).GroupBy(p=>p.First.Identity.GroupId).ToDictionary(g=>g.Key,g=>g.First().Second.Identity.GroupId,StringComparer.Ordinal);
  var actions=authored with{Actions=authored.Actions.Select(a=>a with{GroupId=groups[a.GroupId]}).ToImmutableArray()};
  var directory=Path.Combine(envelope.Worker.MutableDirectory,"materialized-case");WorkerV2Files.Within(envelope.Worker.MutableDirectory,directory);
  if(Directory.Exists(directory))throw new IOException("FINANCIAL.MATERIALIZER.ONE_SHOT_FRESH_DIRECTORY_REQUIRED");Directory.CreateDirectory(directory);
  async Task<WorkerPinnedFile> Write(string name,object value)
  {
   await control.RequireAsync(WorkerEpochEffect.Startup,token).ConfigureAwait(false);
   if(clock.GetTimestamp()!=cut||sources.ObservedEpoch.HasUnconfirmedFrame||!ReferenceEquals(ack,sources.ObservedEpoch.Acknowledged.LastOrDefault()))throw new InvalidDataException("FINANCIAL.MATERIALIZER.PREFIX_CHANGED_DURING_CAPTURE");
   var bytes=JsonSerializer.SerializeToUtf8Bytes(value,EsDailySnapshotJson.CreateOptions());if(bytes.Length>33554432)throw new InvalidDataException("FINANCIAL.MATERIALIZER.OUTPUT_BYTE_BOUND");var path=Path.Combine(directory,name);
   await owner.RunIoAsync(async ct=>{await using var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read,65536,true);await file.WriteAsync(bytes,ct);await file.FlushAsync(ct);file.Flush(true);return true;},token).ConfigureAwait(false);
   await control.RequireAsync(WorkerEpochEffect.Startup,token).ConfigureAwait(false);return new(path,bytes.Length,WorkerV2Files.Hash(bytes));
  }
  var exportPin=await Write("actual-assigned-export.json",actual);var prefixPin=await Write("actual-source-prefix.json",new{Subject=subject,Binding=source,ActualAcknowledgedPrefix=ack,OriginalClockNanoseconds=cut,LogicalPublicationKnowledgeCutNanoseconds=LogicalPublicationCutNs(cut)});
  var inputsPin=await Write("snapshot-template-inputs.json",new FinancialPreparedSnapshotTemplateInputs(1,"FinancialPreparedSnapshotTemplateInputs.v1",subject,envelope.Worker.Case,envelope.ClockAndCausalTape,snapshots));var actionPin=await Write("template-actions.json",actions);
  var diff=await Write("whitelist-diff.json",new FinancialMaterializedWhitelistDiff(1,"FinancialMaterializedWhitelistDiff.v1",subject,envelope.Worker.Case,inputsPin,original.Zip(snapshots).Select(p=>new FinancialMaterializedEvaluationDiff(p.First.Identity.EvaluationId,p.Second.Identity.EvaluationId,FinancialMaterializedWhitelistRules.Require(p.First,p.Second).ToImmutableArray())).ToImmutableArray()));
  var descriptor=new FinancialPreparedTemplateDescriptor(1,"FinancialPreparedTemplateDescriptor.v1",subject,envelope.Worker.Case,envelope.ClockAndCausalTape,inputsPin,actionPin,exportPin,prefixPin,diff,mapping,preparationLastRawOrdinal,cut,"DeferredUntilActualAcknowledgement");
  var technical=new FinancialMaterializedCaseDescriptor(1,"FinancialMaterializedCaseDescriptor.v1",subject,envelope.Worker.Case,envelope.ClockAndCausalTape,inputsPin,actionPin,exportPin,prefixPin,diff,mapping);
  FinancialMaterializedCaseRules.RequireSnapshots(original,snapshots,mapping,limits);FinancialMaterializedActionRules.Require(authored,actions,technical,original,snapshots);
  foreach(var pair in original.Zip(snapshots))FinancialPreparedTemplateRules.RequireUnchangedOrigin(pair.First,pair.Second);
  var descriptorPin=await Write("prepared-template-descriptor.json",descriptor);return new(descriptorPin,inputsPin,actionPin,exportPin,prefixPin,diff);
 }
}

