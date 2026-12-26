using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseContracts;

namespace TomasAI.IFM.Application.Backtesting.CaseBindings;

static class ReplayBindingMaterializer
{
    internal static async Task WriteAsync(CompiledReplayEnvelope envelope,AcceptedCasePackage package,JsonObject? history,CancellationToken token,ReplayMaterializationAccess? access)
    {
        if(!envelope.CoverageValidated)RuntimeBindingRequest.Fail("BIND.MATERIALIZE_UNQUALIFIED","A diagnostic plan cannot materialize worker inputs.");
        var root=envelope.Targets.InputDirectory;access?.File(root,"Read");RequireNoLinks(root);
        if(Directory.Exists(root)||File.Exists(root))RuntimeBindingRequest.Fail("BIND.MATERIALIZE_EXISTING","Existing runtime inputs are never resumed, merged or overwritten.");
        access?.File(root,"Provision");Directory.CreateDirectory(root);access?.File(root,"Provision");RequireNoLinks(root);
        var owner=new JsonObject{["Version"]=1,["RunId"]=envelope.BindingRequest.RunId.ToString(),["Generation"]=envelope.BindingRequest.Generation,
            ["RequestSha256"]=envelope.BindingRequest.RequestSha256,["InfrastructureInstance"]=envelope.BindingRequest.InfrastructureInstance,
            ["PackageSha256"]=package.RootSha256,["Complete"]=false,["TradingAuthorized"]=false};
        await WriteNew(Path.Combine(root,".case-package-owner.json"),CanonicalJson.Serialize(owner),token,access);
        var artifacts=Path.Combine(root,"artifacts");access?.File(artifacts,"Provision");Directory.CreateDirectory(artifacts);access?.File(artifacts,"Provision");
        foreach(var artifact in package.Artifacts.Where(row=>row.SchemaId!="Zip.PreparedHistoryInputs.v1"))
        {token.ThrowIfCancellationRequested();access?.Content(artifact.Sha256,artifact.Bytes);await WriteNew(ReplayArtifactRuntimePath.Owned(root,artifact.Sha256,artifact.SchemaId),artifact.ReadBytes(),token,access);}
        JsonArray? originals=null;if(history is not null)originals=await PreparedHistoryBundle.ExtractAsync(package,history,Path.Combine(root,"history"),token,access);
        await WriteNew(Path.Combine(root,"source.json"),envelope.ReadDatasetBytes(),token,access);await WriteNew(Path.Combine(root,"preset.json"),envelope.ReadPresetBytes(),token,access);
        await WriteNew(Path.Combine(root,"runtime-bindings.json"),envelope.ReadReceiptBytes(),token,access);
        if(originals is not null)await WriteNew(Path.Combine(root,"prepared-history-path-bindings.json"),CanonicalJson.Serialize(new JsonObject{["Version"]=1,["OriginalManifestSha256"]=history!["originalManifest"]!["sha256"]!.DeepClone(),["OwnedInputDirectory"]=root,["RunId"]=envelope.BindingRequest.RunId.ToString(),["Generation"]=envelope.BindingRequest.Generation,["Bindings"]=originals}),token,access);
        // This separate final receipt is the only completion marker. Partial attempts remain inspectable and non-admissible.
        owner["Complete"]=true;await WriteNew(Path.Combine(root,"materialization-complete.json"),CanonicalJson.Serialize(owner),token,access);
    }
    internal static async Task WriteNew(string path,byte[] bytes,CancellationToken token,ReplayMaterializationAccess? access)
    {access?.File(path,"Write");RequireNoLinks(path);await using var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,FileOptions.Asynchronous);await stream.WriteAsync(bytes,token);access?.File(path,"Write");await stream.FlushAsync(token);access?.File(path,"Write");}
    static void RequireNoLinks(string path)
    {for(var value=Path.GetFullPath(path);!string.IsNullOrEmpty(value);value=Path.GetDirectoryName(value))if((File.Exists(value)||Directory.Exists(value))&&(File.GetAttributes(value)&FileAttributes.ReparsePoint)!=0)RuntimeBindingRequest.Fail("BIND.MATERIALIZE_LINK","Runtime materialization cannot traverse a reparse point.");}
}


