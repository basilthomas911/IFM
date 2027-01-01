using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.Json;

namespace TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;

public static class WorkerRuntimePackageInventory
{
    public static IReadOnlyList<WorkerPinnedFile> ReadAndVerify(WorkerPinnedFile manifest,bool requireBootstrapReady=false,CancellationToken cancellation=default)
    {
        WorkerV2Files.Verify(manifest);var root=WorkerV2Files.ReadJson<JsonObject>(manifest.Path,16*1024*1024);
        if(root["Version"]?.GetValue<int>()!=2||root["ProtocolVersion"]?.GetValue<string>()!="CaseWorkerEpochFence.v2"||root["ExecutionMode"]?.GetValue<string>()!="NormalApplication")throw new InvalidDataException("WORKER.V2.PACKAGE_PROTOCOL");
        if(requireBootstrapReady&&root["BootstrapPackageReady"]?.GetValue<bool>()!=true)throw new InvalidDataException("WORKER.V2.BOOTSTRAP_NOT_QUALIFIED");
        if(root["Files"] is not JsonArray rows||rows.Count is <1 or >4096)throw new InvalidDataException("WORKER.V2.PACKAGE_INVENTORY_BOUNDS");
        var directory=Path.GetDirectoryName(Path.GetFullPath(manifest.Path))!;var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var pins=new List<WorkerPinnedFile>();long total=0;
        foreach(var node in rows)
        {
            cancellation.ThrowIfCancellationRequested();var row=node?.AsObject()??throw new InvalidDataException("WORKER.V2.PACKAGE_FILE_INVALID");
            if(row.Any(pair=>pair.Key is not("Role" or "RelativePath" or "SourcePath" or "Path" or "Bytes" or "Sha256")))throw new InvalidDataException("WORKER.V2.PACKAGE_FILE_FIELDS");
            var relative=row["RelativePath"]?.GetValue<string>()??throw new InvalidDataException("WORKER.V2.PACKAGE_PATH_REQUIRED");
            if(string.IsNullOrWhiteSpace(relative)||relative.Length>1024||Path.IsPathFullyQualified(relative)||relative.Contains('\\')||relative.Split('/').Any(part=>part is "" or "." or ".."||part.Contains(':')||part.EndsWith('.')||part!=part.Trim())||!names.Add(relative))throw new InvalidDataException("WORKER.V2.PACKAGE_PATH_INVALID");
            var path=WorkerV2Files.Within(directory,Path.Combine(directory,relative.Replace('/',Path.DirectorySeparatorChar)));
            if(row["Path"] is{} declared&&!string.Equals(Path.GetFullPath(declared.GetValue<string>()),path,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("WORKER.V2.PACKAGE_DECLARED_PATH_CHANGED");
            var bytes=row["Bytes"]?.GetValue<long>()??throw new InvalidDataException("WORKER.V2.PACKAGE_LENGTH_REQUIRED");var hash=row["Sha256"]?.GetValue<string>()??"";
            if(bytes is <1 or >512L*1024*1024||hash.Length!=64||!hash.All(char.IsAsciiHexDigitLower)||(total=checked(total+bytes))>4L*1024*1024*1024)throw new InvalidDataException("WORKER.V2.PACKAGE_FILE_BOUNDS");
            var pin=new WorkerPinnedFile(path,bytes,hash);VerifyStream(pin,cancellation);pins.Add(pin);
        }
        if(requireBootstrapReady&&root["SourceToArtifactInputs"] is not JsonObject)throw new InvalidDataException("WORKER.V2.PACKAGE_SOURCE_PIN_REQUIRED");
        if(root["SourceToArtifactInputs"] is JsonObject source)
        {
            var pin=new WorkerPinnedFile(source["Path"]!.GetValue<string>(),source["Bytes"]!.GetValue<long>(),source["Sha256"]!.GetValue<string>());
            WorkerV2Files.Within(directory,pin.Path);if(pin.Bytes is <1 or >16*1024*1024)throw new InvalidDataException("WORKER.V2.PACKAGE_SOURCE_BOUND");VerifyStream(pin,cancellation);pins.Add(pin);
        }
        var worker=root["WorkerAssembly"]?.Deserialize<WorkerPinnedFile>(WorkerV2Files.Json)??throw new InvalidDataException("WORKER.V2.PACKAGE_WORKER_REQUIRED");
        if(root["WorkerAssemblySha256"]?.GetValue<string>()!=worker.Sha256||!pins.Contains(worker))throw new InvalidDataException("WORKER.V2.PACKAGE_WORKER_MEMBER_CHANGED");
        return pins.AsReadOnly();
    }
    static void VerifyStream(WorkerPinnedFile pin,CancellationToken cancellation)
    {
        WorkerV2Files.RequireSafePath(pin.Path);using var input=new FileStream(pin.Path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(input.Length!=pin.Bytes)throw new InvalidDataException("WORKER.V2.PACKAGE_FILE_LENGTH");
        using var digest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);var buffer=new byte[1024*1024];int count;
        while((count=input.Read(buffer))!=0){cancellation.ThrowIfCancellationRequested();digest.AppendData(buffer,0,count);}
        if(Convert.ToHexStringLower(digest.GetHashAndReset())!=pin.Sha256)throw new InvalidDataException("WORKER.V2.PACKAGE_FILE_HASH");
    }
}
