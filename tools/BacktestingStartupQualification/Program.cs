using System.Diagnostics;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Reset;
using TomasAI.IFM.Application.Backtesting.RunHost;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
using TomasAI.IFM.Application.Backtesting.CaseData;
using System.Text.Json.Serialization;

if(args.Length!=3||args[0] is not("prepare" or "run"))throw new ArgumentException("prepare|run <frozen-source-manifest> <frozen-preset>");
var source=Path.GetFullPath(args[1]);var preset=Path.GetFullPath(args[2]);var workspace=Directory.GetCurrentDirectory();
const string root="E:/IFM/Backtesting";
using var resources=JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(workspace,".artifacts/blocker-resolution/evidence/daily-startup-resource-receipt.json")));
var id=resources.RootElement.GetProperty("RunId").GetGuid();var generation=resources.RootElement.GetProperty("Generation").GetInt64();
var instance=resources.RootElement.GetProperty("InfrastructureInstance").GetString()!;
if(id==Guid.Empty||generation<1)throw new InvalidDataException("An actual fresh resource identity is required.");
var operation=new Guid(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"StartupQualification/{id:N}/{generation}")).AsSpan(0,16));
var targets=new BacktestingRunTargets(new(id,generation),instance,root);
var sessions=await ReplayFrozenSessionSource.ReadAsync(source,default);
var presetBytes=await File.ReadAllBytesAsync(preset);
HarnessCaseReader.RejectDuplicateProperties(presetBytes);
var typedPreset=JsonSerializer.Deserialize<ReplayApplicationPreset>(presetBytes,new JsonSerializerOptions{
    UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,RespectRequiredConstructorParameters=true,Converters={new HarnessCaseConverter()}})
    ??throw new InvalidDataException("A frozen application preset is required.");
if(typedPreset.WorkloadProfile=="DailyFutures.v1"&&sessions.IsRange)
    throw new TomasAI.IFM.Application.Backtesting.MarketData.ReplayNoCoverageException("DailyFileReplayMultiSessionRawReadOwner");
foreach(var dataset in sessions.Sessions)await ReplayCaseFilePreflight.ValidateAsync(dataset,typedPreset);
using var presetDocument=JsonDocument.Parse(presetBytes);
if(presetDocument.RootElement.GetProperty("WorkloadProfile").GetString()!="DailyFutures.v1")throw new InvalidDataException("Daily futures only.");
var input=new BacktestingStartInput(operation,sessions.First.ValueDate,sessions.Sessions[^1].ValueDate,
    presetDocument.RootElement.GetProperty("CaseData").GetProperty("Funding").GetProperty("InitialCapitalUsd").GetDecimal(),
    BacktestingControlEvidence.Hash(await File.ReadAllBytesAsync(source)),BacktestingControlEvidence.Hash(await File.ReadAllBytesAsync(preset)));
var request=BacktestingInputFingerprint.Compute(input);
var targetPath=Path.GetFullPath(Path.Combine(root,"control/manifests",id.ToString("N")+".json"));
var targetBytes=await File.ReadAllBytesAsync(resources.RootElement.GetProperty("TargetsPath").GetString()!);
using(var actualTarget=JsonDocument.Parse(targetBytes))
    if(!JsonElement.DeepEquals(actualTarget.RootElement.GetProperty("Targets"),JsonSerializer.SerializeToElement(targets)))
        throw new InvalidDataException("Actual resource targets differ from the closed generation catalog.");
var targetHash=BacktestingControlEvidence.Hash(targetBytes);
var prepared=new PreparedBacktestingControlStart(new(id),generation,operation,request,targetHash,targetHash,instance,"Backend-owned startup-only component qualification; not a completed lifecycle.");
var frozenPath=Path.GetFullPath(Path.Combine(root,"control/operations",operation.ToString("N")+".json"));
var originalMetadata=resources.RootElement.GetProperty("GenerationMetadataPath").GetString()!;
// Retain the private source directory's user/SYSTEM ACL; never copy credentials into the public control tree.
var metadataPath=Path.Combine(Path.GetDirectoryName(originalMetadata)!,Path.GetFileName(targets.MutableDirectory)+".json");
await BacktestingControlEvidence.WriteOrVerifyAsync(metadataPath,await File.ReadAllBytesAsync(originalMetadata),default);
await BacktestingControlEvidence.WriteOrVerifyAsync(targetPath,targetBytes,default);
await BacktestingControlEvidence.WriteOrVerifyAsync(frozenPath,JsonSerializer.SerializeToUtf8Bytes(new BacktestingFrozenRunInput(1,input,prepared)),default);
var run=new BacktestingRun{Id=new(id),Revision=1,Generation=generation,OperationId=operation,RequestSha256=request,InfrastructureInstance=instance,
    TargetRegistrySha256=targetHash,Stage=BacktestingRunStage.Reset,EvidenceSha256=targetHash,Detail=prepared.Detail,
    AcceptedAtUtc=DateTimeOffset.UtcNow,UpdatedAtUtc=DateTimeOffset.UtcNow};
var specification=new{Version=1,RunId=id,Generation=generation,Targets=targets,TargetManifestPath=targetPath,TargetSha256=targetHash,
    GenerationMetadataPath=metadataPath,OwnerMarker=new{Instance=instance,RunId=id,Generation=generation,TargetSha256=targetHash},
    SelectedResources=new{Postgres="Required",Nats="Required",Scylla="NotSelected.FileReplay"},Source=source,Preset=preset};
var requestPath=Path.GetFullPath(Path.Combine(workspace,".artifacts/blocker-resolution/startup-qualification","request-"+id.ToString("N")+".json"));
await BacktestingControlEvidence.WriteOrVerifyAsync(requestPath,JsonSerializer.SerializeToUtf8Bytes(specification,new JsonSerializerOptions{WriteIndented=true}),default);
if(args[0]=="prepare"){Console.WriteLine(requestPath);return 0;}
if(!File.Exists(metadataPath))throw new InvalidOperationException("Real prepared PG/NATS metadata required; prepare does not provision or assert resources.");
var ownershipRoot=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"TomasAI/IFM/StackOwnership");
using var lease=StackSessionLease.Acquire(workspace,StackMode.Backtesting,ownershipRoot);
using var controller=Process.GetCurrentProcess();var controllerIdentity=StackProcessIdentity.Capture(controller);
var workerRoot=Path.GetFullPath(Path.Combine(root,"control/workers",id.ToString("N")));
var invocation=new BacktestingWorkerInvocation(1,run,input,frozenPath,source,preset,targetPath,metadataPath,targets.MutableDirectory,
    Path.Combine(workerRoot,"ready.json"),Path.Combine(workerRoot,"completed.json"),lease.Token,controllerIdentity,StackSessionLease.ReceiptPath(workspace,ownershipRoot));
var invocationPath=Path.Combine(workerRoot,"invocation.json");var invocationBytes=JsonSerializer.SerializeToUtf8Bytes(invocation);
await BacktestingControlEvidence.WriteOrVerifyAsync(invocationPath,invocationBytes,default);
if(File.Exists(BacktestingOwnedWorkerProcess.OwnershipPath(invocation)))throw new InvalidOperationException("A previous owned attempt cannot be resumed or overwritten; use a new qualification generation.");
var assembly=typeof(ReplayApplicationHost).Assembly.Location;
var start=new ProcessStartInfo("dotnet"){WorkingDirectory=workspace,UseShellExecute=false,CreateNoWindow=true,
    RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
foreach(var argument in new[]{assembly,"--backtesting-worker",invocationPath,"--qualify-startup-only"})start.ArgumentList.Add(argument);
BacktestingChildEnvironment.Sanitize(start);start.Environment["DOTNET_ENVIRONMENT"]="Backtesting";start.Environment["ASPNETCORE_ENVIRONMENT"]="Backtesting";
using var job=new BacktestingChildProcessJob();using var child=Process.Start(start)??throw new IOException("Owned qualification worker did not start.");
var stdout=child.StandardOutput.ReadToEndAsync();var stderr=child.StandardError.ReadToEndAsync();
try
{
    job.Assign(child);var identity=StackProcessIdentity.Capture(child);lease.TrackChild(identity);
    var ownership=new BacktestingWorkerOwnership(1,id,generation,targetHash,lease.Token,controllerIdentity,identity,BacktestingControlEvidence.Hash(invocationBytes));
    await BacktestingControlEvidence.WriteOrVerifyAsync(BacktestingOwnedWorkerProcess.OwnershipPath(invocation),JsonSerializer.SerializeToUtf8Bytes(ownership),default);
    var physical=Stopwatch.StartNew();var stopped=false;
    var exited=child.WaitForExitAsync();
    var stopRequest=Path.Combine(Path.GetDirectoryName(metadataPath)!,"startup-stop.request");
    while(!child.HasExited)
    {
        if(File.Exists(stopRequest)||physical.Elapsed>TimeSpan.FromMinutes(5))
        {
            stopped=true;
            await child.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new BacktestingWorkerCommand(1,id,generation,Guid.NewGuid(),"Stop")));
            await child.StandardInput.FlushAsync();
            using var joining=new CancellationTokenSource(TimeSpan.FromSeconds(45));
            try{await child.WaitForExitAsync(joining.Token);}catch(OperationCanceledException){await job.TerminateAndJoinAsync(TimeSpan.FromSeconds(10));}
            break;
        }
        await Task.WhenAny(exited,Task.Delay(TimeSpan.FromMilliseconds(250),TimeProvider.System));
    }
    await File.WriteAllTextAsync(Path.Combine(Path.GetDirectoryName(metadataPath)!,"worker.stdout.log"),await stdout);
    await File.WriteAllTextAsync(Path.Combine(Path.GetDirectoryName(metadataPath)!,"worker.stderr.log"),await stderr);
    var evidence=Path.Combine(targets.MutableDirectory,"startup-only-qualification.json");
    if(stopped||child.ExitCode!=0||!File.Exists(evidence)||File.Exists(invocation.CompletionReceiptPath))
        throw new InvalidOperationException("Startup-only qualification did not pass. Inspect retained redacted worker-execution.json; no full lifecycle completion is asserted.");
    var executionPath=Path.Combine(targets.MutableDirectory,"worker-execution.json");
    using var execution=JsonDocument.Parse(await File.ReadAllBytesAsync(executionPath));
    var shutdown=execution.RootElement.GetProperty("Shutdown");
    if(execution.RootElement.GetProperty("Status").GetString()!="Passed"||!shutdown.GetProperty("Complete").GetBoolean()
        ||shutdown.GetProperty("OutstandingCausalWork").GetInt64()!=0
        ||shutdown.GetProperty("PendingBusinessFailure").ValueKind!=JsonValueKind.Null)
        throw new InvalidOperationException("Startup-only worker did not prove quiescent joined cleanup.");
    var controllerReceipt=Path.Combine(targets.MutableDirectory,"startup-controller-qualification.json");
    await BacktestingControlEvidence.WriteOrVerifyAsync(controllerReceipt,JsonSerializer.SerializeToUtf8Bytes(new{
        Version=1,Mode="StartupOnly",RunId=id,Generation=generation,Controller=controllerIdentity,Worker=identity,
        ActualOwnedWorkerExited=true,ExitCode=child.ExitCode,NormalLifecycleCompleted=false,
        StartupReceiptSha256=BacktestingControlEvidence.Hash(await File.ReadAllBytesAsync(evidence)),
        RuntimeCapabilityReceiptSha256=BacktestingControlEvidence.Hash(await File.ReadAllBytesAsync(Path.Combine(targets.MutableDirectory,"runtime-capability-admission.json"))),
        ExecutionReceiptSha256=BacktestingControlEvidence.Hash(await File.ReadAllBytesAsync(executionPath)),Shutdown=shutdown.Clone()}),default);
    Console.WriteLine(controllerReceipt);return 0;
}
finally{if(!child.HasExited)await job.TerminateAndJoinAsync(TimeSpan.FromSeconds(10));}
