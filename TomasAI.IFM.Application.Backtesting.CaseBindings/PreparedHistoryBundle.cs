using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseContracts;
using static TomasAI.IFM.Application.Backtesting.CaseBindings.ReplayRuntimeBindingCompiler;

namespace TomasAI.IFM.Application.Backtesting.CaseBindings;

/// <summary>Hash-addressed finite archive inputs. Archive filenames are never interpreted as filesystem paths.</summary>
public static class PreparedHistoryBundle
{
    public static void ValidateManifest(AcceptedCasePackage package,JsonObject manifest)
    {
        Only(manifest,"schemaVersion originalManifest bundles entries totalExpandedBytes maximumEntryBytes");
        if(Number(manifest,"schemaVersion")!=1)Fail("BIND.HISTORY_VERSION","Unsupported original-input bundle version.");
        var original=package.Resolve(Object(manifest["originalManifest"]));
        if(original.SchemaId!="Json.EsDailyArchiveManifest.v1")Fail("BIND.HISTORY_ORIGINAL","A pinned normal original historical manifest is required.");
        var entries=Entries(manifest);var bundles=Bundles(manifest);
        foreach(var bundle in bundles.Values)if(package.Resolve(bundle).SchemaId!="Zip.PreparedHistoryInputs.v1")Fail("BIND.HISTORY_CODEC","Only a pinned history ZIP codec is supported.");
        foreach(var entry in entries.Values)if(!bundles.ContainsKey(Text(entry,"bundleSha256")))Fail("BIND.HISTORY_BUNDLE","An entry references a missing exact bundle.");
        var historical=Parse(original.ReadBytes());var required=new HashSet<string>(StringComparer.Ordinal);
        if(historical["Entries"] is not JsonArray)Fail("BIND.HISTORY_ORIGINAL","The original normal manifest requires an exact entry roster.");
        foreach(var row in (JsonArray)historical["Entries"]!)foreach(var (field,kind) in new[]{("TradesSha256","Trades"),("WarmupSha256","Warmup"),("OriginalProofSha256","OriginalProof")})
        {
            var hash=Text(Object(row),field);if(!entries.TryGetValue(hash,out var entry)||Text(entry,"kind")!=kind)Fail("BIND.HISTORY_DEPENDENCY","A normal cached-history original dependency is not authenticated in the bundle.");required.Add(hash);
        }
        if(required.Count!=entries.Count)Fail("BIND.HISTORY_EXTRA","Undeclared original history input is present in the bundle manifest.");
    }
    internal static Dictionary<string,JsonObject> Entries(JsonObject manifest)
    {
        var result=new Dictionary<string,JsonObject>(StringComparer.Ordinal);long total=0;long maximum=0;
        if(manifest["entries"] is not JsonArray rows||rows.Count is <1 or >4096)Fail("BIND.HISTORY_BOUNDS","A finite original-input roster is required.");
        foreach(var row in (JsonArray)manifest["entries"]!)
        {
            var entry=Object(row);Only(entry,"sha256 bytes archiveEntry kind bundleSha256");var hash=Text(entry,"sha256");var bytes=Number(entry,"bytes");
            if(!RuntimeBindingRequest.Hash(hash)||Text(entry,"archiveEntry")!=hash||!RuntimeBindingRequest.Hash(Text(entry,"bundleSha256"))||Text(entry,"kind") is not("Trades" or "Warmup" or "OriginalProof")||bytes is <1 or >536870912||!result.TryAdd(hash,entry))Fail("BIND.HISTORY_ENTRY","Original history entries require unique hashes, exact names and bounded lengths.");
            total=checked(total+bytes);maximum=Math.Max(maximum,bytes);
        }
        if(total!=Number(manifest,"totalExpandedBytes")||maximum!=Number(manifest,"maximumEntryBytes")||total>8589934592)Fail("BIND.HISTORY_BOUNDS","Expanded input length or maximum entry length differs from the explicit finite manifest.");
        return result;
    }
    static Dictionary<string,JsonObject> Bundles(JsonObject manifest)
    {
        var result=new Dictionary<string,JsonObject>(StringComparer.Ordinal);if(manifest["bundles"] is not JsonArray rows||rows.Count is <1 or >32)Fail("BIND.HISTORY_BOUNDS","A bounded bundle roster is required.");
        foreach(var row in (JsonArray)manifest["bundles"]!){var bundle=Object(row);if(!result.TryAdd(Text(bundle,"sha256"),bundle))Fail("BIND.HISTORY_BUNDLE","Duplicate bundle identity.");}return result;
    }
    /// <summary>Validates directory entries before opening any payload; every decompressed byte is subsequently bounded and hashed.</summary>
    public static void ValidateArchive(ZipArchive archive,IReadOnlyDictionary<string,(long Bytes,string BundleSha256)> expected,string bundleSha256)
    {
        var seen=new HashSet<string>(StringComparer.Ordinal);
        foreach(var entry in archive.Entries)
        {
            var mode=(entry.ExternalAttributes>>16)&0xF000;
            if(!RuntimeBindingRequest.Hash(entry.FullName)||!seen.Add(entry.FullName)||!expected.TryGetValue(entry.FullName,out var wanted)||wanted.BundleSha256!=bundleSha256||entry.Length!=wanted.Bytes||mode==0xA000||(entry.ExternalAttributes&(int)FileAttributes.ReparsePoint)!=0)
                Fail("BIND.HISTORY_ZIP_ENTRY","ZIP entries must exactly match unique pinned regular files; directories, links and paths are forbidden.");
        }
        if(seen.Count!=expected.Values.Count(row=>row.BundleSha256==bundleSha256))Fail("BIND.HISTORY_ZIP_MISSING","A pinned original input is missing from the ZIP directory.");
    }
    internal static async Task<JsonArray> ExtractAsync(AcceptedCasePackage package,JsonObject manifest,string directory,CancellationToken token,ReplayMaterializationAccess? access=null)
    {
        ValidateManifest(package,manifest);var entries=Entries(manifest);var expected=entries.ToDictionary(pair=>pair.Key,pair=>(Number(pair.Value,"bytes"),Text(pair.Value,"bundleSha256")),StringComparer.Ordinal);
        access?.File(directory,"Provision");Directory.CreateDirectory(directory);access?.File(directory,"Provision");var bindings=new JsonArray();
        foreach(var pair in Bundles(manifest).OrderBy(pair=>pair.Key,StringComparer.Ordinal))
        {
            token.ThrowIfCancellationRequested();var accepted=package.Resolve(pair.Value);access?.Content(accepted.Sha256,accepted.Bytes);using var memory=new MemoryStream(package.Resolve(pair.Value).ReadBytes(),writable:false);using var zip=new ZipArchive(memory,ZipArchiveMode.Read,leaveOpen:false);
            ValidateArchive(zip,expected,pair.Key);
            foreach(var entry in zip.Entries.OrderBy(row=>row.FullName,StringComparer.Ordinal))
            {
                token.ThrowIfCancellationRequested();var target=Path.Combine(directory,entry.FullName);access?.File(target,"Write");await using var input=entry.Open();await using var output=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,FileOptions.Asynchronous);
                var length=await CopyVerifiedPayloadAsync(input,output,expected[entry.FullName].Item1,entry.FullName,token,()=>access?.File(target,"Write"));
                await output.FlushAsync(token);access?.File(target,"Write");bindings.Add(new JsonObject{["Sha256"]=entry.FullName,["Bytes"]=length,["BoundPath"]=target});
            }
        }
        return bindings;
    }
    internal static async Task<long> CopyVerifiedPayloadAsync(Stream input,Stream output,long expectedBytes,string expectedSha256,CancellationToken token,Action? fence=null)
    {
        if(expectedBytes is <1 or >536870912||!RuntimeBindingRequest.Hash(expectedSha256))Fail("BIND.HISTORY_PAYLOAD_BOUNDS","A bounded exact payload identity is required.");
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);var buffer=new byte[65536];long length=0;int count;
        while(true)
        {fence?.Invoke();count=await input.ReadAsync(buffer,token);fence?.Invoke();if(count<=0)break;
        length=checked(length+count);if(length>expectedBytes)Fail("BIND.HISTORY_ZIP_EXPANSION","Decompressed payload exceeds its pinned byte budget.");hash.AppendData(buffer,0,count);fence?.Invoke();await output.WriteAsync(buffer.AsMemory(0,count),token);fence?.Invoke();}
        if(length!=expectedBytes||Convert.ToHexStringLower(hash.GetHashAndReset())!=expectedSha256)Fail("BIND.HISTORY_ZIP_HASH","Decompressed original bytes do not match their immutable content identity.");
        return length;
    }
}
