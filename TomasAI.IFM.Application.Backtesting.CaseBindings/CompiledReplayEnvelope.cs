using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseContracts;

namespace TomasAI.IFM.Application.Backtesting.CaseBindings;

public sealed class CompiledReplayEnvelope
{
    readonly byte[] dataset,preset,receipt;readonly AcceptedCasePackage package;readonly JsonObject? historyBindings;
    public RuntimeBindingTargets Targets{get;}public RuntimeBindingRequest BindingRequest{get;}
    public string DatasetSha256{get;}public string PresetSha256{get;}public bool CoverageValidated{get;}
    public bool TradingAuthorized=>false;
    public bool RuntimeHostIntegrationRequired=>true;
    public string Status=>CoverageValidated?"BoundForWorkerAdmission":"BindingPlanOnly";
    internal CompiledReplayEnvelope(AcceptedCasePackage package,RuntimeBindingRequest bindingRequest,RuntimeBindingTargets targets,
        JsonObject source,JsonObject settings,JsonObject receipt,JsonObject? historyBindings,bool qualified)
    {
        this.package=package;BindingRequest=bindingRequest;Targets=targets;dataset=CanonicalJson.Serialize(source);preset=CanonicalJson.Serialize(settings);
        DatasetSha256=CanonicalJson.Hash(source);PresetSha256=CanonicalJson.Hash(settings);CoverageValidated=qualified;
        receipt["DatasetSha256"]=DatasetSha256;receipt["PresetSha256"]=PresetSha256;receipt["Status"]=Status;
        this.receipt=CanonicalJson.Serialize(receipt);this.historyBindings=(JsonObject?)historyBindings?.DeepClone();
    }
    public byte[] ReadDatasetBytes()=>dataset.ToArray();public byte[] ReadPresetBytes()=>preset.ToArray();public byte[] ReadReceiptBytes()=>receipt.ToArray();
    public JsonObject ReadDataset()=>(JsonObject)JsonNode.Parse(dataset)!;public JsonObject ReadPreset()=>(JsonObject)JsonNode.Parse(preset)!;
    public JsonObject ReadReceipt()=>(JsonObject)JsonNode.Parse(receipt)!;
    public IReadOnlyList<ReplayRuntimeInputPin> ReadRuntimeInputPins()
    {
        var root=Targets.InputDirectory;var result=new List<ReplayRuntimeInputPin>();
        void Add(string path,byte[] bytes)=>result.Add(new(path,bytes.LongLength,Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes))));
        Add(Path.Combine(root,"source.json"),dataset);Add(Path.Combine(root,"preset.json"),preset);Add(Path.Combine(root,"runtime-bindings.json"),receipt);
        var marker=new JsonObject{["Version"]=1,["RunId"]=BindingRequest.RunId.ToString(),["Generation"]=BindingRequest.Generation,["RequestSha256"]=BindingRequest.RequestSha256,["InfrastructureInstance"]=BindingRequest.InfrastructureInstance,["PackageSha256"]=package.RootSha256,["Complete"]=false,["TradingAuthorized"]=false};
        Add(Path.Combine(root,".case-package-owner.json"),CanonicalJson.Serialize(marker));marker["Complete"]=true;Add(Path.Combine(root,"materialization-complete.json"),CanonicalJson.Serialize(marker));
        foreach(var artifact in package.Artifacts.Where(a=>a.SchemaId!="Zip.PreparedHistoryInputs.v1"))result.Add(new(ReplayArtifactRuntimePath.Owned(root,artifact.Sha256,artifact.SchemaId),artifact.Bytes,artifact.Sha256));
        if(historyBindings is not null)
        {
            var bindings=new JsonArray();
            foreach(var bundle in historyBindings["bundles"]!.AsArray().OrderBy(x=>x!["sha256"]!.GetValue<string>(),StringComparer.Ordinal))
            foreach(var value in historyBindings["entries"]!.AsArray().Where(x=>x!["bundleSha256"]!.GetValue<string>()==bundle!["sha256"]!.GetValue<string>()).OrderBy(x=>x!["sha256"]!.GetValue<string>(),StringComparer.Ordinal))
            {var hash=value!["sha256"]!.GetValue<string>();var bytes=value["bytes"]!.GetValue<long>();var path=Path.Combine(root,"history",hash);result.Add(new(path,bytes,hash));bindings.Add(new JsonObject{["Sha256"]=hash,["Bytes"]=bytes,["BoundPath"]=path});}
            Add(Path.Combine(root,"prepared-history-path-bindings.json"),CanonicalJson.Serialize(new JsonObject{["Version"]=1,["OriginalManifestSha256"]=historyBindings["originalManifest"]!["sha256"]!.DeepClone(),["OwnedInputDirectory"]=root,["RunId"]=BindingRequest.RunId.ToString(),["Generation"]=BindingRequest.Generation,["Bindings"]=bindings}));
        }
        return result.AsReadOnly();
    }
    /// <summary>Writes only new owned input files; never provisions a database, launches a child, or touches development.</summary>
    public Task MaterializeAsync(CancellationToken token=default)=>ReplayBindingMaterializer.WriteAsync(this,package,historyBindings,token,null);
    public Task MaterializeAsync(ReplayMaterializationAccess access,CancellationToken token=default)=>ReplayBindingMaterializer.WriteAsync(this,package,historyBindings,token,access??throw new ArgumentNullException(nameof(access)));
}
public sealed record ReplayRuntimeInputPin(string Path,long Bytes,string Sha256);
