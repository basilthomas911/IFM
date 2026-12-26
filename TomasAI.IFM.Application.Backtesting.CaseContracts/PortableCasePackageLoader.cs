using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace TomasAI.IFM.Application.Backtesting.CaseContracts;

public sealed record PackageLoadLimits(long MaximumArtifactBytes=536870912,long MaximumTotalBytes=1073741824,int MaximumArtifacts=256,int MaximumDepth=32);

/// <summary>Accepted bytes are detached from the filesystem. Every accessor returns a copy.</summary>
public sealed class AcceptedCaseArtifact
{
    readonly byte[] bytes;
    public string Role{get;}public string SchemaId{get;}public int SchemaVersion{get;}public string Sha256{get;}public string ContentId=>"sha256:"+Sha256;
    public long Bytes=>bytes.LongLength;public bool Opaque{get;}
    internal AcceptedCaseArtifact(string role,string schema,int version,string hash,byte[] content,bool opaque)
    {(Role,SchemaId,SchemaVersion,Sha256,bytes,Opaque)=(role,schema,version,hash,content.ToArray(),opaque);}
    public byte[] ReadBytes()=>bytes.ToArray();
    public JsonObject ReadDocument()=>!Opaque?(JsonNode.Parse(bytes) as JsonObject)??throw new InvalidDataException("Expected object.")
        :throw new CaseContractException("PKG.OPAQUE","/","Opaque content has no JSON document.");
}

public sealed class AcceptedCasePackage:IDisposable
{
    readonly byte[] root;readonly Dictionary<string,AcceptedCaseArtifact> artifacts;
    public string RootSha256{get;}public string CanonicalRootSha256{get;}
    internal AcceptedCasePackage(byte[] root,Dictionary<string,AcceptedCaseArtifact> artifacts)
    {this.root=root.ToArray();this.artifacts=new(artifacts,StringComparer.Ordinal);RootSha256=Convert.ToHexStringLower(SHA256.HashData(root));CanonicalRootSha256=CanonicalJson.Hash(ReadCase());}
    public JsonObject ReadCase()=>(JsonObject)JsonNode.Parse(root)!;
    public IReadOnlyList<AcceptedCaseArtifact> Artifacts=>artifacts.Values.OrderBy(value=>value.ContentId,StringComparer.Ordinal).ToArray();
    public AcceptedCaseArtifact Resolve(JsonObject descriptor)
    {
        var hash=descriptor["sha256"]!.GetValue<string>();
        if(!artifacts.TryGetValue(hash,out var artifact))throw new CaseContractException("PKG.UNRESOLVED","/","Descriptor was not accepted.");
        if(artifact.SchemaId!=descriptor["schemaId"]!.GetValue<string>()||artifact.SchemaVersion!=descriptor["schemaVersion"]!.GetValue<int>()||artifact.Bytes!=descriptor["bytes"]!.GetValue<long>())
            throw new CaseContractException("PKG.IDENTITY_CONFLICT","/","Descriptor disagrees with accepted content.");
        return artifact;
    }
    public void Dispose(){ }
}

public sealed class PortableCasePackageLoader(PackageLoadLimits? declaredLimits=null)
{
    readonly PackageLoadLimits limits=declaredLimits??new();
    public async Task<AcceptedCasePackage> LoadAsync(string packageRoot,string casePath="case.json",string? contentStoreRoot=null,CancellationToken token=default)
    {
        if(limits.MaximumArtifactBytes is <1 or >1073741824||limits.MaximumTotalBytes<limits.MaximumArtifactBytes||limits.MaximumTotalBytes>2147483647||limits.MaximumArtifacts is <1 or >4096||limits.MaximumDepth is <1 or >64)
            throw new ArgumentException("Finite bounded load limits are required.");
        var root=Path.GetFullPath(packageRoot);RequireNoLinks(root);
        var caseFile=ContainedPath(root,casePath);var original=await ReadAsync(caseFile,Math.Min(limits.MaximumArtifactBytes,4194304),token);
        var document=CaseContractValidator.Validate(original,"ApplicationBacktestCase.v1").Document;
        var accepted=new Dictionary<string,AcceptedCaseArtifact>(StringComparer.Ordinal);var identities=new Dictionary<string,string>(StringComparer.Ordinal);
        var active=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var verifiedLocations=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);long total=original.Length;
        async Task Visit(JsonObject descriptor,int depth)
        {
            if(depth>limits.MaximumDepth)Fail("PKG.DEPTH","Reference graph depth exceeds its bound.");
            var role=Text(descriptor,"role");var schema=Text(descriptor,"schemaId");var version=descriptor["schemaVersion"]!.GetValue<int>();
            var hash=Text(descriptor,"sha256");var count=descriptor["bytes"]!.GetValue<long>();
            var identity=role+"/"+schema+"/"+version;
            if(identities.TryGetValue(identity,out var prior)&&prior!=hash)Fail("PKG.IDENTITY_CONFLICT","A logical role identifies different content.");
            identities[identity]=hash;
            var path=descriptor["path"] is JsonValue location?ContainedPath(root,location.GetValue<string>()):ResolveContent(contentStoreRoot,Text(descriptor,"contentId"),hash);
            if(active.Contains(path))Fail("PKG.CYCLE","Cyclic package reference: "+role);
            if(accepted.TryGetValue(hash,out var previous))
            {
                if(previous.SchemaId!=schema||previous.SchemaVersion!=version||previous.Bytes!=count)Fail("PKG.IDENTITY_CONFLICT","Same content hash has incompatible schema/length.");
                if(!verifiedLocations.TryGetValue(path,out var verified)||verified!=hash)
                {
                    var alternate=await ReadAsync(path,count,token);
                    if(alternate.LongLength!=count||Convert.ToHexStringLower(SHA256.HashData(alternate))!=hash)Fail("PKG.CONTENT_MISMATCH","Alternate content locator disagrees with its pin.");
                    verifiedLocations[path]=hash;
                }
                return;
            }
            if(accepted.Count>=limits.MaximumArtifacts||count<1||count>limits.MaximumArtifactBytes||checked(total+count)>limits.MaximumTotalBytes)Fail("PKG.BOUNDS","Package byte/item limits exceeded.");
            active.Add(path);
            try
            {
                var bytes=await ReadAsync(path,count,token);
                if(bytes.LongLength!=count||Convert.ToHexStringLower(SHA256.HashData(bytes))!=hash)Fail("PKG.CONTENT_MISMATCH","Content length/hash mismatch for "+role);
                verifiedLocations[path]=hash;
                var opaque=CaseSchemaCatalog.OpaqueSchemaIds.Contains(schema,StringComparer.Ordinal);
                JsonObject? payload=null;
                if(!opaque)
                {
                    payload=CaseContractValidator.Validate(bytes,schema).Document;
                    if(payload["schemaVersion"]!.GetValue<int>()!=version)Fail("PKG.SCHEMA_VERSION","Descriptor and payload versions differ.");
                }
                // Resolve children before publishing this content as accepted, preserving cycle detection.
                if(payload is not null)foreach(var child in Descriptors(payload))await Visit(child,depth+1);
                if(accepted.Count>=limits.MaximumArtifacts||total+bytes.LongLength>limits.MaximumTotalBytes)Fail("PKG.BOUNDS","Transitive package byte/item limits exceeded.");
                accepted.Add(hash,new(role,schema,version,hash,bytes,opaque));total+=bytes.Length;
            }
            finally{active.Remove(path);}
        }
        active.Add(caseFile);
        foreach(var descriptor in Descriptors(document))await Visit(descriptor,1);
        return new(original,accepted);
    }
    internal static IEnumerable<JsonObject> Descriptors(JsonNode? node)
    {
        if(node is JsonObject obj)
        {
            if(obj.ContainsKey("role")&&obj.ContainsKey("schemaId")&&obj.ContainsKey("schemaVersion")&&obj.ContainsKey("sha256")&&obj.ContainsKey("bytes")){yield return obj;yield break;}
            foreach(var pair in obj)foreach(var descriptor in Descriptors(pair.Value))yield return descriptor;
        }
        else if(node is JsonArray array)foreach(var item in array)foreach(var descriptor in Descriptors(item))yield return descriptor;
    }
    static string ResolveContent(string? store,string contentId,string hash)
    {
        if(contentId!="sha256:"+hash||store is null)throw new CaseContractException("PKG.CONTENT_ID","/","An explicit content store and exact sha256 identity are required.");
        return ContainedPath(Path.GetFullPath(store),hash);
    }
    internal static string ContainedPath(string root,string relative)
    {
        if(string.IsNullOrWhiteSpace(relative)||Path.IsPathRooted(relative)||relative.Contains('\\')||relative.Contains(':')||relative.Split('/').Any(part=>part is "" or "." or ".."||part.EndsWith('.')||part.EndsWith(' ')||Reserved(part)))
            throw new CaseContractException("PKG.PATH","/","Only canonical package-relative paths are allowed.");
        var absolute=Path.GetFullPath(Path.Combine(root,relative));var prefix=Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
        if(!absolute.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))throw new CaseContractException("PKG.PATH","/","Path escapes package root.");
        RequireNoLinks(absolute);return absolute;
    }
    static bool Reserved(string value)
    {
        var name=value.Split('.')[0].ToUpperInvariant();
        return name is "CON" or "PRN" or "AUX" or "NUL"||name.Length==4&&(name.StartsWith("COM",StringComparison.Ordinal)||name.StartsWith("LPT",StringComparison.Ordinal))&&name[3] is >= '1' and <= '9';
    }
    static void RequireNoLinks(string path)
    {
        for(var value=Path.GetFullPath(path);!string.IsNullOrEmpty(value);value=Path.GetDirectoryName(value))
            if((File.Exists(value)||Directory.Exists(value))&&(File.GetAttributes(value)&FileAttributes.ReparsePoint)!=0)
                throw new CaseContractException("PKG.LINK","/","Symlinks/junctions/reparse points are forbidden.");
    }
    static async Task<byte[]> ReadAsync(string path,long maximum,CancellationToken token)
    {
        RequireNoLinks(path);await using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.Asynchronous|FileOptions.SequentialScan);
        if(OperatingSystem.IsWindows())
        {
            var final=new StringBuilder(32768);var length=GetFinalPathNameByHandle(file.SafeFileHandle,final,(uint)final.Capacity,0);
            if(length==0||length>=final.Capacity)Fail("PKG.PATH_HANDLE","Cannot authenticate opened file location.");
            var actual=final.ToString();if(actual.StartsWith(@"\\?\",StringComparison.Ordinal))actual=actual[4..];
            if(!string.Equals(Path.GetFullPath(path),actual,StringComparison.OrdinalIgnoreCase))Fail("PKG.PATH_HANDLE","Opened file escaped its authenticated path.");
        }
        if(file.Length<1||file.Length>maximum||file.Length>int.MaxValue)Fail("PKG.BOUNDS","Artifact size exceeds its bound.");
        var bytes=new byte[checked((int)file.Length)];await file.ReadExactlyAsync(bytes,token);if(file.ReadByte()!=-1)Fail("PKG.CONTENT_CHANGED","Content changed during acceptance.");return bytes;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern uint GetFinalPathNameByHandle(SafeFileHandle handle,StringBuilder path,uint length,uint flags);
    static string Text(JsonObject value,string key)=>value[key]?.GetValue<string>()??throw new CaseContractException("PKG.DESCRIPTOR","/"+key,"Missing descriptor identity.");
    static void Fail(string code,string message)=>throw new CaseContractException(code,"/",message);
}
