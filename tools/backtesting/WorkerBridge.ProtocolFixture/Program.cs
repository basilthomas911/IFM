using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;

// Deliberately a protocol-component child. It cannot initialize or execute IFM.
if(args.Length!=2||args[0]!="--backtesting-worker-v2")return 2;
var json=new JsonSerializerOptions{Converters={new JsonStringEnumConverter(allowIntegerValues:false)}};
var invocationBytes=await File.ReadAllBytesAsync(args[1]);var v=JsonSerializer.Deserialize<WorkerV2Invocation>(invocationBytes,json)!;
if(v.Version!=2||v.ExecutionMode!=WorkerV2ExecutionMode.ProtocolQualificationOnly)return 3;
var mode=JsonDocument.Parse(await File.ReadAllBytesAsync(v.NormalInvocation.Path)).RootElement.GetProperty("Mode").GetString();
using var process=Process.GetCurrentProcess();var exe=process.MainModule!.FileName;
string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
var identity=new WorkerProcessIdentity(process.Id,process.StartTime.ToUniversalTime().Ticks,exe,Hash(await File.ReadAllBytesAsync(exe)));
var ownership=new WorkerV2Ownership(2,v.RunId,v.Generation,v.WorkerToken,v.SubmittedRequestSha256,v.ResolvedCaseSha256,identity,v.WorkerAssembly.Sha256,Hash(invocationBytes),v.TargetManifest.Sha256,v.GenerationMetadata.Sha256,v.ControllerId,v.ControllerEpoch);
async Task Write(string path,object value){Directory.CreateDirectory(Path.GetDirectoryName(path)!);var temp=path+".tmp";await File.WriteAllBytesAsync(temp,JsonSerializer.SerializeToUtf8Bytes(value,json));File.Move(temp,path);}
await Write(v.WorkerOwnershipPath,ownership);
WorkerV2Reply Reply(Guid operation,Guid controller,long epoch,string status,string code,bool closed,WorkerV2FinalCut? cut=null)=>new(2,v.RunId,v.Generation,operation,controller,epoch,status,code,ownership,closed,cut,false,Hash(System.Text.Encoding.UTF8.GetBytes("Explicit protocol component only")),null,false,true,[],false,false);
var ready=Reply(v.StartOperationId,v.ControllerId,v.ControllerEpoch,"ProtocolReady","WORKER.V2.PROTOCOL_ONLY",false);
if(mode=="ForeignReady")ready=ready with{Generation=v.Generation+1};
await Write(Path.Combine(v.ProtocolDirectory,"startup-ready.json"),ready);
var handled=new HashSet<Guid>();var deadline=Stopwatch.StartNew();
while(deadline.Elapsed<TimeSpan.FromSeconds(30))
{
    if(mode=="ExitAfterReady"&&File.Exists(Path.Combine(v.ProtocolDirectory,"fixture-exit-request.json")))
    {
        await Write(Path.Combine(v.ProtocolDirectory,"permanent-seal.json"),new WorkerV2Seal(2,v.RunId,v.Generation,v.ControllerId,v.ControllerEpoch,v.StartOperationId,"EXPLICIT_PROTOCOL_FIXTURE_EXIT",null,false,true,DateTimeOffset.UtcNow));
        await Write(Path.Combine(v.ProtocolDirectory,"worker-exit.json"),Reply(v.StartOperationId,v.ControllerId,v.ControllerEpoch,"Joined","WORKER.V2.PROTOCOL_FIXTURE_EXIT",true));return 0;
    }
    var dir=Path.Combine(v.ProtocolDirectory,"commands");if(!Directory.Exists(dir)){await Task.Delay(5);continue;}
    foreach(var path in Directory.GetFiles(dir,"*.json"))
    {
        var command=JsonSerializer.Deserialize<WorkerV2Command>(await File.ReadAllBytesAsync(path),json)!;
        if(!handled.Add(command.OperationId))continue;
        var head=JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(v.ControlNamespace,"head.json"))).RootElement;
        var envelope=JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(v.ControlNamespace,"snapshots",head.GetProperty("Sha256").GetString()+".json"))).RootElement;
        if(command.Version!=2||command.RunId!=v.RunId||command.Generation!=v.Generation||command.ControllerEpoch!=envelope.GetProperty("Epoch").GetInt64()
            ||command.ControllerId!=envelope.GetProperty("ControllerId").GetGuid()||command.SubmittedRequestSha256!=v.SubmittedRequestSha256||command.ResolvedCaseSha256!=v.ResolvedCaseSha256
            ||command.CapabilitySha256!=Hash(await File.ReadAllBytesAsync(v.CapabilityFile)))return 4;
        var sealedPath=Path.Combine(v.ProtocolDirectory,"permanent-seal.json");
        var kind=command.Kind;var status=kind switch{WorkerV2CommandKind.Seal=>"AdmissionClosed",WorkerV2CommandKind.AuthenticateAndFence=>"AuthenticatedFenced",WorkerV2CommandKind.Shutdown=>"Joined",_=>"Inspect"};
        var reply=Reply(command.OperationId,command.ControllerId,command.ControllerEpoch,status,"WORKER.V2.PROTOCOL_FIXTURE",File.Exists(sealedPath));
        if(mode=="ChangedCut"&&kind==WorkerV2CommandKind.Shutdown)reply=reply with{FinalCut=new(DateTimeOffset.Parse("2026-11-04T14:25:01Z"),1,"fixture",1,1,"Market",[new("fixture",1)])};
        if(mode=="Pending")
        {
            var evidence=Path.Combine(v.MutableDirectory,"fixture-pending-original.json");if(!File.Exists(evidence))await Write(evidence,new{Fixture=true,OperationId="pending-original"});
            reply=reply with{PendingOriginalEvidenceFiles=[evidence]};
        }
        await Write(Path.Combine(v.ProtocolDirectory,"replies",command.OperationId.ToString("N")+".json"),reply);
        if(kind==WorkerV2CommandKind.Shutdown){await Write(Path.Combine(v.ProtocolDirectory,"worker-exit.json"),reply);return 0;}
    }
    await Task.Delay(5);
}
return 5;
