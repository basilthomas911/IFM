using System.Collections.Immutable;
using System.Text.Json;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Research;
public enum EsDailyHistoricalFieldOriginKind { ObservedSource,CausalDerivation,ExplicitModel,Absent }
public sealed record EsDailyHistoricalFieldOrigin(string SnapshotPath,EsDailyHistoricalFieldOriginKind Kind,
 ImmutableArray<string> SourceReferenceIds,string? AlgorithmId,string? ModelReferenceId,string? AbsenceReason);
/// <summary>Independent producer provenance only. Legacy expected outcomes are not producer inputs.</summary>
public sealed record EsDailyHistoricalProducerManifest(int Version,string Contract,string ProducerId,string ProducerImplementationSha256,
 string Mode,EsDailyManifestReference SourceInventory,ImmutableArray<EsDailyManifestReference> Inputs,
 ImmutableArray<EsDailyHistoricalFieldOrigin> Fields,ImmutableDictionary<string,string> SnapshotGroups,
 bool ClaimsObservedNativePublication=false,bool ClaimsObservedMarketAndFinancialParity=false);
public sealed record EsDailyHistoricalSnapshotGroup(string GroupId,string ProducerId,string ProducerDescriptorSha256,string SnapshotGroupSha256);
public static class EsDailyHistoricalScenarioCodec
{
 public const string ScenarioKind="EvaluateHistoricalSnapshotGroup";
 public const string Version="EsDailyHistoricalSnapshotGroup.v1";
 public const string ProducerContract="EsDailyHistoricalProducerManifest.v1";
 public const string ProducerReferenceKind="ResearchProducer.v1";
 public static EsDailyCanonicalValue.Map Write(EsDailyHistoricalSnapshotGroup group)=>new(new Dictionary<string,EsDailyCanonicalValue>{
  ["schema"]=new EsDailyCanonicalValue.String(Version),["groupId"]=new EsDailyCanonicalValue.String(group.GroupId),["producerId"]=new EsDailyCanonicalValue.String(group.ProducerId),["producerDescriptorSha256"]=new EsDailyCanonicalValue.String(group.ProducerDescriptorSha256),["snapshotGroupSha256"]=new EsDailyCanonicalValue.String(group.SnapshotGroupSha256)}.ToImmutableArray());
 public static EsDailyHistoricalSnapshotGroup Read(EsDailyCanonicalValue value)
 {
  if(value is not EsDailyCanonicalValue.Map map)throw new InvalidDataException("RESEARCH.SCENARIO.TYPED_MAP_REQUIRED");var fields=map.Entries.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);
  string S(string name)=>fields.TryGetValue(name,out var field)&&field is EsDailyCanonicalValue.String text?text.Value:throw new InvalidDataException("RESEARCH.SCENARIO.EXACT_FIELD_REQUIRED:"+name);
  if(fields.Count!=5||S("schema")!=Version)throw new InvalidDataException("RESEARCH.SCENARIO.SCHEMA_OR_FIELD_COUNT");
  var group=new EsDailyHistoricalSnapshotGroup(S("groupId"),S("producerId"),S("producerDescriptorSha256"),S("snapshotGroupSha256"));
  if(!group.GroupId.StartsWith("esdaily.group.v1:",StringComparison.Ordinal)||string.IsNullOrWhiteSpace(group.ProducerId)||!Hash(group.ProducerDescriptorSha256)||!Hash(group.SnapshotGroupSha256))throw new InvalidDataException("RESEARCH.SCENARIO.IDENTITY_REQUIRED");return group;
 }
 public static string GroupHash(IEnumerable<EsDailyStrategySnapshot> snapshots,EsDailyCanonicalLimits limits)=>EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(snapshots.OrderBy(s=>s.Identity.StrategyCode),EsDailySnapshotJson.CreateOptions())),new(limits.MaxDepth,checked(limits.MaxBytes*4),checked(limits.MaxCollectionCount*4)));
 public static void ValidateManifest(EsDailyHistoricalProducerManifest value)
 {
  if(value.SourceInventory is null||value.Inputs.IsDefault||value.Fields.IsDefaultOrEmpty||value.SnapshotGroups is null||value.Inputs.Any(i=>i is null)||value.Fields.Any(f=>f is null||f.SourceReferenceIds.IsDefault))throw new InvalidDataException("RESEARCH.PRODUCER.EXPLICIT_SOURCE_MAPPING_REQUIRED");
  if(value.Version!=1||value.Contract!=ProducerContract||string.IsNullOrWhiteSpace(value.ProducerId)||!Hash(value.ProducerImplementationSha256)||value.Mode is not("Ticks" or "Bars")||value.ClaimsObservedNativePublication||value.ClaimsObservedMarketAndFinancialParity||!Hash(value.SourceInventory.ContentSha256)||value.SnapshotGroups.Count==0||value.SnapshotGroups.Values.Any(h=>!Hash(h)))throw new InvalidDataException("RESEARCH.PRODUCER.MANIFEST_IDENTITY_OR_SCOPE");
  if(value.Inputs.Select(i=>i.Id).Distinct(StringComparer.Ordinal).Count()!=value.Inputs.Length||value.Inputs.Any(i=>string.IsNullOrWhiteSpace(i.Id)||!Hash(i.ContentSha256))||value.Fields.Select(f=>f.SnapshotPath).Distinct(StringComparer.Ordinal).Count()!=value.Fields.Length)throw new InvalidDataException("RESEARCH.PRODUCER.AMBIGUOUS_SOURCE_OR_FIELD");
  foreach(var field in value.Fields){if(string.IsNullOrWhiteSpace(field.SnapshotPath)||!Enum.IsDefined(field.Kind)||field.SourceReferenceIds.Any(id=>!value.Inputs.Any(i=>i.Id==id)))throw new InvalidDataException("RESEARCH.PRODUCER.FIELD_SOURCE_MAPPING");
   if(field.Kind==EsDailyHistoricalFieldOriginKind.Absent){if(string.IsNullOrWhiteSpace(field.AbsenceReason)||field.SourceReferenceIds.Length!=0||field.ModelReferenceId is not null)throw new InvalidDataException("RESEARCH.PRODUCER.EXPLICIT_ABSENCE_REQUIRED");}
   else if(field.SourceReferenceIds.IsDefaultOrEmpty)throw new InvalidDataException("RESEARCH.PRODUCER.OBSERVED_OR_DERIVED_SOURCE_REQUIRED");
   if(field.Kind==EsDailyHistoricalFieldOriginKind.CausalDerivation&&string.IsNullOrWhiteSpace(field.AlgorithmId)||field.Kind==EsDailyHistoricalFieldOriginKind.ExplicitModel&&(field.ModelReferenceId is null||!value.Inputs.Any(i=>i.Id==field.ModelReferenceId)))throw new InvalidDataException("RESEARCH.PRODUCER.MODEL_OR_ALGORITHM_REQUIRED");
  }
 }
 static bool Hash(string value)=>value is{Length:64}&&value.All(Uri.IsHexDigit);
}
