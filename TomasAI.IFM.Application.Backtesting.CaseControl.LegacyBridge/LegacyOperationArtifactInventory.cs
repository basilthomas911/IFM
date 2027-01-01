using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace TomasAI.IFM.Application.Backtesting.CaseControl.LegacyBridge;
/// <summary>Read-only discovery of retained v1 frozen inputs. These artifacts are not an authoritative accepted-operation catalog.</summary>
public static class LegacyOperationArtifactInventory
{
    public static JsonObject Inspect(string stateRoot)
    {
        var root=Path.GetFullPath(stateRoot);var operations=Path.Combine(root,"control","operations");RejectLinks(operations);
        var files=Directory.GetFiles(operations,"*.json").Order(StringComparer.Ordinal).ToArray();if(files.Length>10000)throw new InvalidDataException("LEGACY.ARTIFACT.OPERATION_BOUND");
        var rows=new JsonArray();var ids=new HashSet<Guid>();var total=0L;
        foreach(var path in files)
        {
            var bytes=Read(path,65536);total+=bytes.Length;var envelope=Parse(bytes);if(envelope["Version"]?.GetValue<int>()!=1||envelope.Count!=3||envelope["Input"] is not JsonObject input||envelope["Prepared"] is not JsonObject prepared)throw new InvalidDataException("LEGACY.ARTIFACT.FROZEN_OPERATION_VERSION");
            var identity=FrozenLegacyControlDecoder.ReadLegacyStartFingerprint(Encoding.UTF8.GetBytes(input.ToJsonString()));
            if(!ids.Add(identity.OperationId)||prepared["OperationId"]!.GetValue<Guid>()!=identity.OperationId||prepared["RequestSha256"]!.GetValue<string>()!=identity.RequestSha256||Path.GetFileNameWithoutExtension(path)!=identity.OperationId.ToString("N"))throw new InvalidDataException("LEGACY.ARTIFACT.FINGERPRINT_OR_IDENTITY");
            var run=prepared["RunId"]!["Value"]!.GetValue<Guid>();var generation=prepared["Generation"]!.GetValue<long>();if(run==Guid.Empty||generation<1)throw new InvalidDataException("LEGACY.ARTIFACT.RUN_IDENTITY");
            var witnesses=new JsonArray();foreach(var directory in new[]{Path.Combine(root,"control","effects",run.ToString("N")),Path.Combine(root,"control","workers",run.ToString("N"))})
            {
                if(!Directory.Exists(directory))continue;RejectLinks(directory);var evidenceFiles=Directory.GetFiles(directory,"*.json").Order(StringComparer.Ordinal).ToArray();if(evidenceFiles.Length>128)throw new InvalidDataException("LEGACY.ARTIFACT.WITNESS_BOUND");
                foreach(var evidencePath in evidenceFiles)
                {
                    var evidenceBytes=Read(evidencePath,16777216);var pin=Pin(evidencePath,evidenceBytes);pin["interpretation"]="OriginalRetainedArtifact_NotJoinedOrCatalogCompletenessProof";
                    if(Path.GetFileName(evidencePath) is "completed.json" or "ready.json" or "ready.json.ownership.json")
                    {
                        var value=Parse(evidenceBytes);var facts=new JsonObject();foreach(var field in new[]{"Version","RunId","Generation","Outcome","AdmissionStopped","CausalWorkDrained","FinancialReconciled","ReplayAdmissionClosed","Worker","Controller"})if(value[field] is {} fact)facts[field]=fact.DeepClone();pin["observedFacts"]=facts;
                    }
                    witnesses.Add(pin);
                }
            }
            rows.Add(new JsonObject{["operationId"]=identity.OperationId.ToString(),["runId"]=run.ToString(),["generation"]=generation,["fingerprintAlgorithm"]="IFM.Backtesting.Input.v1",["requestSha256"]=identity.RequestSha256,["frozenOperation"]=Pin(path,bytes),["sourceManifestSha256"]=input["SourceManifestSha256"]!.DeepClone(),["strategyPresetSha256"]=input["StrategyPresetSha256"]!.DeepClone(),["targetRegistrySha256"]=prepared["TargetRegistrySha256"]!.DeepClone(),["infrastructureInstance"]=prepared["InfrastructureInstance"]!.DeepClone(),["retainedWitnesses"]=witnesses});
        }
        return new JsonObject{["schema"]="IFM.Backtesting.LegacyFrozenOperationArtifactInventory.v1",["stateRoot"]=root,["mode"]="ReadOnly",["frozenOperationCount"]=rows.Count,["frozenOperationBytes"]=total,["actualNormalFingerprintsVerified"]=rows.Count,["acceptedOperationCatalogComplete"]=false,["originalReceiptExportComplete"]=false,["legacyWriterFencedByTool"]=false,["servicesStarted"]=false,["financialStateMutated"]=false,["sourceArtifactMutated"]=false,["closureQualifiedByTool"]=false,["requiredAuthoritativeSource"]="Dedicated PostgreSQL backtesting_control.run/current_run plus complete event/operation acceptance boundary; filesystem frozen inputs can include unaccepted attempts and omit admin-only accepted operations.",["operations"]=rows};
    }
    static JsonObject Pin(string path,byte[] bytes)=>new(){["path"]=Path.GetFullPath(path),["bytes"]=bytes.Length,["sha256"]=Convert.ToHexStringLower(SHA256.HashData(bytes))};
    static byte[] Read(string path,int maximum){RejectLinks(path);var info=new FileInfo(path);if(info.Length>maximum)throw new InvalidDataException("LEGACY.ARTIFACT.BYTE_BOUND");return File.ReadAllBytes(path);}
    static void RejectLinks(string path){for(var p=new DirectoryInfo(Path.GetFullPath(path));p is not null;p=p.Parent)if((File.GetAttributes(p.FullName)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("LEGACY.ARTIFACT.REPARSE_POINT");}
    static JsonObject Parse(byte[] bytes)
    {
        using var document=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=64});Check(document.RootElement);return JsonNode.Parse(bytes)!.AsObject();
    }
    static void Check(JsonElement value)
    {
        if(value.ValueKind==JsonValueKind.Object){var seen=new HashSet<string>(StringComparer.Ordinal);foreach(var item in value.EnumerateObject()){if(!seen.Add(item.Name))throw new InvalidDataException("LEGACY.ARTIFACT.DUPLICATE_FIELD");Check(item.Value);}}
        else if(value.ValueKind==JsonValueKind.Array)foreach(var item in value.EnumerateArray())Check(item);
    }
}
