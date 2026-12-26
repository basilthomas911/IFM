using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
if(args.Length!=2)throw new ArgumentException("<matrix input-index.json> <new contract receipt>");
var output=Path.GetFullPath(args[1]);if(File.Exists(output))throw new IOException("Immutable technical receipt already exists");
var json=EsDailySnapshotJson.CreateOptions();var limits=new EsDailyCanonicalLimits(128,4*1024*1024,100000);var results=new List<object>();var snapshots=0;
using var index=JsonDocument.Parse(File.ReadAllBytes(args[0]));
foreach(var item in index.RootElement.GetProperty("cases").EnumerateArray()){
 var directory=item.GetProperty("directory").GetString()!;var file=Path.Combine(directory,"case.json");var bytes=File.ReadAllBytes(file);
 if(Convert.ToHexStringLower(SHA256.HashData(bytes))!=item.GetProperty("caseSha256").GetString())throw new InvalidDataException("MATRIX.CASE.RAW_HASH");
 using var document=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=128});
 var value=JsonSerializer.Deserialize<EsDailySnapshotCase>(bytes,json)??throw new InvalidDataException("MATRIX.CASE.NULL");
 var expected=EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(value with{ContentHash=""},json),true),new(128,33554432,100000));
 if(expected!=value.ContentHash)throw new InvalidDataException("MATRIX.CASE.DTO_CANONICAL_HASH:"+value.CaseId);
 var measurements=new List<object>();
 foreach(var element in document.RootElement.GetProperty("snapshots").EnumerateArray()){
  var snapshot=EsDailySnapshotWire.Deserialize(System.Text.Encoding.UTF8.GetBytes(element.GetRawText()),limits);
  var recipe=EsDailyProtectionConstructionRecipeCodec.Read(snapshot.Extensions[EsDailyProtectionConstructionRecipeCodec.ExtensionKey],limits);if(recipe.ImplementationMvid!=typeof(EsDailySnapshotCompositionPolicy).Assembly.ManifestModule.ModuleVersionId||recipe.ImplementationSha256!=Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(typeof(EsDailySnapshotCompositionPolicy).Assembly.Location))))throw new InvalidDataException("REBIND.PROTECTION_ACTUAL_OWNER");var market=(EsDailyCanonicalValue.Map)snapshot.Extensions["ES.Daily.ResolvedMarketCalculationPolicy.v1"];if(((EsDailyCanonicalValue.String)market.Entries.Single(p=>p.Key=="implementationMvid").Value).Value!=recipe.ImplementationMvid.ToString("D"))throw new InvalidDataException("REBIND.MARKET_ACTUAL_OWNER");
  _=EsDailyCapturedRiskAuthorityCodec.Read(snapshot.Extensions[EsDailyCapturedRiskAuthorityCodec.ExtensionKey]);
  measurements.Add(new{snapshot.Identity.EvaluationId,snapshot.Identity.GroupId,Target=snapshot.Identity.StrategyCode.ToString(),SourceJsonBytes=System.Text.Encoding.UTF8.GetByteCount(element.GetRawText()),CanonicalBytes=EsDailyCanonical.Encode(EsDailyCanonical.SnapshotValue(snapshot),limits).Length,DtoWireJsonBytes=EsDailySnapshotWire.Serialize(snapshot,limits).Length});
  snapshots++;
 }
 results.Add(new{value.CaseId,CaseRawSha256=Convert.ToHexStringLower(SHA256.HashData(bytes)),value.ContentHash,SnapshotCount=value.Snapshots.Length,Measurements=measurements,CaseDtoHashVerified=true,SnapshotWireAndIdentityVerified=true,ProtectionAndCapturedAuthorityCodecsVerified=true});
}
var owner=typeof(EsDailySnapshotWire).Assembly;File.WriteAllBytes(output,JsonSerializer.SerializeToUtf8Bytes(new{Schema="IFM.SP10.MatrixDataContractQualification.v1",Scope="Technical DTO/canonical/schema/identity and captured input codecs only",Status="Passed",Cases=results.Count,Snapshots=snapshots,Results=results,FrozenContractsSha256=Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(owner.Location))),LoadedContracts=owner.Location,StrategyEvaluations=0,DatabaseOperations=0,SharedProjectReferencesBuilt=false},new JsonSerializerOptions{WriteIndented=true}));
Console.WriteLine($"Technical contract checks passed: {results.Count} cases, {snapshots} snapshots; strategy evaluations 0.");
