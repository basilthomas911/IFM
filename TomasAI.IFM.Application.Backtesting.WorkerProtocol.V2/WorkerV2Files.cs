using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;

public static class WorkerV2Files
{
    public static readonly JsonSerializerOptions Json=new(){UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,RespectRequiredConstructorParameters=true,Converters={new JsonStringEnumConverter(allowIntegerValues:false)}};
    public static string Hash(ReadOnlySpan<byte> bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    public static byte[] Read(string path,long limit=32*1024*1024)
    {
        RequireSafePath(path);using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length<1||stream.Length>limit)throw new InvalidDataException("WORKER.V2.FILE_BOUNDS");
        var bytes=new byte[checked((int)stream.Length)];stream.ReadExactly(bytes);return bytes;
    }
    public static T ReadJson<T>(string path,long limit=32*1024*1024)
    {var bytes=Read(path,limit);RejectDuplicateProperties(bytes);return JsonSerializer.Deserialize<T>(bytes,Json)??throw new InvalidDataException("WORKER.V2.JSON_NULL");}
    public static void RejectDuplicateProperties(ReadOnlySpan<byte> bytes)
    {
        var reader=new Utf8JsonReader(bytes);var scopes=new Stack<HashSet<string>>();
        while(reader.Read())if(reader.TokenType==JsonTokenType.StartObject)scopes.Push(new(StringComparer.Ordinal));
        else if(reader.TokenType==JsonTokenType.EndObject)scopes.Pop();
        else if(reader.TokenType==JsonTokenType.PropertyName&&!scopes.Peek().Add(reader.GetString()!))throw new InvalidDataException("WORKER.V2.JSON_DUPLICATE");
    }
    public static void RequireSafePath(string path)
    {
        if(!Path.IsPathFullyQualified(path))throw new InvalidDataException("WORKER.V2.ABSOLUTE_PATH_REQUIRED");
        for(var at=Path.GetFullPath(path);!string.IsNullOrEmpty(at);at=Path.GetDirectoryName(at))
            if((File.Exists(at)||Directory.Exists(at))&&(File.GetAttributes(at)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("WORKER.V2.REPARSE_PATH");
    }
    public static string Within(string root,string path)
    {RequireSafePath(root);RequireSafePath(path);var full=Path.GetFullPath(path);var prefix=Path.TrimEndingDirectorySeparator(Path.GetFullPath(root))+Path.DirectorySeparatorChar;
        if(!full.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("WORKER.V2.PATH_ESCAPE");return full;}
    public static void Verify(WorkerPinnedFile pin)
    {var data=Read(pin.Path,Math.Max(pin.Bytes,1));if(data.LongLength!=pin.Bytes||Hash(data)!=pin.Sha256)throw new InvalidDataException("WORKER.V2.PIN_CHANGED");}
    public static void VerifyConfiguration(WorkerV2Invocation invocation)
    {
        if(invocation.ExecutionMode!=WorkerV2ExecutionMode.NormalApplication)return;
        var configuration=invocation.ConfigurationFiles??throw new InvalidDataException("WORKER.V2.CONFIGURATION_PINS_REQUIRED");
        if(Path.GetFileName(configuration.Application.Path)!="appsettings.json"||Path.GetFileName(configuration.Development.Path)!="appsettings.Development.json")throw new InvalidDataException("WORKER.V2.CONFIGURATION_ROLES");
        var mutable=Path.TrimEndingDirectorySeparator(Path.GetFullPath(invocation.MutableDirectory))+Path.DirectorySeparatorChar;
        foreach(var pin in new[]{configuration.Application,configuration.Development}){if(Path.GetFullPath(pin.Path).StartsWith(mutable,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("WORKER.V2.CONFIGURATION_IN_MUTABLE_GRANT");Verify(pin);}
    }
    public static void WriteImmutable<T>(string path,T value)=>WriteImmutableBytes(path,JsonSerializer.SerializeToUtf8Bytes(value,Json));
    public static void WriteImmutableBytes(string path,byte[] bytes)
    {
        RequireSafePath(path);Directory.CreateDirectory(Path.GetDirectoryName(path)!);RequireSafePath(path);
        if(File.Exists(path)){if(!Read(path,Math.Max(bytes.Length,1)).AsSpan().SequenceEqual(bytes))throw new InvalidDataException("WORKER.V2.IMMUTABLE_CONFLICT");return;}
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){stream.Write(bytes);stream.Flush(true);}try{File.Move(temp,path);}catch(IOException)when(File.Exists(path)){if(!Read(path,Math.Max(bytes.Length,1)).AsSpan().SequenceEqual(bytes))throw new InvalidDataException("WORKER.V2.IMMUTABLE_CONFLICT");}}
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
    public static WorkerProcessIdentity CurrentProcess()=>Inspect(Process.GetCurrentProcess());
    public static WorkerProcessIdentity Inspect(Process process)
    {var path=process.MainModule?.FileName??throw new InvalidDataException("WORKER.V2.PROCESS_IMAGE_MISSING");using var image=File.OpenRead(path);return new(process.Id,process.StartTime.ToUniversalTime().Ticks,path,Convert.ToHexStringLower(SHA256.HashData(image)));}
    public static bool IsAlive(WorkerProcessIdentity identity)
    {try{using var p=Process.GetProcessById(identity.ProcessId);return !p.HasExited&&p.StartTime.ToUniversalTime().Ticks==identity.ProcessStartedUtcTicks&&string.Equals(p.MainModule?.FileName,identity.ExecutablePath,StringComparison.OrdinalIgnoreCase);}catch(ArgumentException){return false;}catch(InvalidOperationException){return false;}}
    public static bool AuthenticateProcess(WorkerProcessIdentity identity)
    {if(!IsAlive(identity))return false;using var p=Process.GetProcessById(identity.ProcessId);return Inspect(p)==identity;}
}

/// <summary>Read-only validation of an existing durable controller. Never creates, migrates, or takes its lock/lease.</summary>
public sealed record WorkerControllerFenceSubject(Guid RunId,long Generation,Guid StartOperationId,string SubmittedRequestSha256,string ResolvedCaseSha256,string ControlNamespace,string LegacyInventorySha256,string LegacyTrustSha256);
public sealed class WorkerReadOnlyControllerFence(WorkerControllerFenceSubject invocation)
{
    public WorkerReadOnlyControllerFence(WorkerV2Invocation invocation):this(new WorkerControllerFenceSubject(invocation.RunId,invocation.Generation,invocation.StartOperationId,invocation.SubmittedRequestSha256,invocation.ResolvedCaseSha256,invocation.ControlNamespace,invocation.LegacyInventorySha256,invocation.LegacyTrustSha256)){}
    readonly object gate=new();
    string? cachedHash;JsonObject? cached,cachedState;long lastRevision=-1,lastEpoch=-1;
    public JsonObject ReadCurrent(){lock(gate)return (JsonObject)ReadCurrentCore().DeepClone();}
    JsonObject ReadCurrentCore()
    {
        var root=invocation.ControlNamespace;var headPath=Path.Combine(root,"head.json");WorkerV2Files.RequireSafePath(headPath);
        byte[] headBytes;using(var handle=new FileStream(headPath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){if(handle.Length is <1 or >4096)throw new InvalidDataException("WORKER.V2.HEAD_BOUNDS");headBytes=new byte[handle.Length];handle.ReadExactly(headBytes);}
        WorkerV2Files.RejectDuplicateProperties(headBytes);var head=JsonNode.Parse(headBytes)!.AsObject();
        if(head.Count!=3||!head.ContainsKey("Version")||!head.ContainsKey("Revision")||!head.ContainsKey("Sha256"))throw new InvalidDataException("WORKER.V2.CONTROL_HEAD_FIELDS");
        if(head["Revision"]!.GetValue<long>()<lastRevision)throw new InvalidDataException("WORKER.V2.CONTROL_ROLLBACK");
        if(head["Version"]?.GetValue<int>()!=2)throw new InvalidDataException("WORKER.V2.CONTROL_VERSION");
        var sha=head["Sha256"]?.GetValue<string>()??throw new InvalidDataException("WORKER.V2.CONTROL_HASH");
        if(sha.Length!=64||sha.Any(c=>!char.IsAsciiHexDigit(c)))throw new InvalidDataException("WORKER.V2.CONTROL_HASH");
        if(cachedHash!=sha)
        {
            var bytes=WorkerV2Files.Read(Path.Combine(root,"snapshots",sha+".json"));
            if(WorkerV2Files.Hash(bytes)!=sha)throw new InvalidDataException("WORKER.V2.CONTROL_TAMPER");
            WorkerV2Files.RejectDuplicateProperties(bytes);var envelope=JsonNode.Parse(bytes)!.AsObject();
            if(envelope["Version"]?.GetValue<int>()!=2||envelope["Revision"]?.GetValue<long>()!=head["Revision"]?.GetValue<long>()
                ||envelope["LegacyInventorySha256"]?.GetValue<string>()!=invocation.LegacyInventorySha256
                ||envelope["LegacyTrustSha256"]?.GetValue<string>()!=invocation.LegacyTrustSha256)throw new InvalidDataException("WORKER.V2.CONTROL_IDENTITY");
            cached=envelope;cachedState=null;cachedHash=sha;
        }
        if(cached!["Revision"]?.GetValue<long>()!=head["Revision"]?.GetValue<long>())throw new InvalidDataException("WORKER.V2.CONTROL_REVISION");
        if(cached["Epoch"]!.GetValue<long>()<lastEpoch)throw new InvalidDataException("WORKER.V2.EPOCH_ROLLBACK");
        lastRevision=cached["Revision"]!.GetValue<long>();lastEpoch=cached["Epoch"]!.GetValue<long>();
        return cached!;
    }
    /// <summary>Validates the current mutable head on every call without exporting cached state.</summary>
    public void RequireCurrent(long epoch,Guid controller,bool running=false){lock(gate)_=RequireCore(epoch,controller,running);}
    public JsonObject Require(long epoch,Guid controller,bool running=false){lock(gate)return (JsonObject)RequireCore(epoch,controller,running).DeepClone();}
    JsonObject RequireCore(long epoch,Guid controller,bool running=false)
    {
        var envelope=ReadCurrentCore();if(envelope["Epoch"]?.GetValue<long>()!=epoch||envelope["ControllerId"]?.GetValue<Guid>()!=controller)throw new InvalidDataException("WORKER.V2.STALE_EPOCH");
        var state=cachedState??=JsonNode.Parse(envelope["StateJson"]!.GetValue<string>())!.AsObject();var at=state["Current"]?.AsObject()??throw new InvalidDataException("WORKER.V2.ATTEMPT_MISSING");
        if(state["Version"]?.GetValue<int>()!=2)throw new InvalidDataException("WORKER.V2.CONTROL_STATE_VERSION");
        if(at["RunId"]?.GetValue<Guid>()!=invocation.RunId||at["Generation"]?.GetValue<long>()!=invocation.Generation
            ||at["SubmittedRequestSha256"]?.GetValue<string>()!=invocation.SubmittedRequestSha256||at["ResolvedCaseSha256"]?.GetValue<string>()!=invocation.ResolvedCaseSha256)
            throw new InvalidDataException("WORKER.V2.ATTEMPT_FENCED");
        if(running&&(at["OwnerEpoch"]?.GetValue<long>()!=epoch||at["Phase"]?.GetValue<string>()!="Running"||at["UserStopRequested"]?.GetValue<bool>()==true||at["MandatoryFailure"] is not null))throw new InvalidDataException("WORKER.V2.NOT_RUNNING");
        return state;
    }
    public void RequireLaunch(long epoch,Guid controller)
    {lock(gate){
        var state=RequireCore(epoch,controller);var at=state["Current"]!.AsObject();
        if(at["OwnerEpoch"]?.GetValue<long>()!=epoch||at["Phase"]?.GetValue<string>()!="Launching"||at["StartOperationId"]?.GetValue<Guid>()!=invocation.StartOperationId||at["UserStopRequested"]?.GetValue<bool>()==true||at["MandatoryFailure"] is not null
            ||state["Effects"] is not JsonArray effects||!effects.OfType<JsonObject>().Any(e=>e["RunId"]?.GetValue<Guid>()==invocation.RunId&&e["Generation"]?.GetValue<long>()==invocation.Generation&&e["ControllerEpoch"]?.GetValue<long>()==epoch&&e["Kind"]?.GetValue<string>()=="Start"&&e["Status"]?.GetValue<string>()=="Pending"))
            throw new InvalidDataException("WORKER.V2.LAUNCH_INTENT_FENCED");
    }}
}

