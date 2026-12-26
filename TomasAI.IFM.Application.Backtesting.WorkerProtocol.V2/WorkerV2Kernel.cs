using System.Text.Json;

namespace TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;

/// <summary>One genuine worker attempt. Administrative IO never changes logical business time.</summary>
public sealed class WorkerV2Kernel:IWorkerEpochProtocol,IDisposable
{
    readonly WorkerV2Invocation invocation;readonly WorkerReadOnlyControllerFence fence;readonly string capabilityHash;
    readonly CancellationTokenSource admission=new(),startup=new();readonly object sync=new();
    readonly TaskCompletionSource<Guid> replay=new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly TaskCompletionSource shutdown=new(TaskCreationOptions.RunContinuationsAsynchronously);
    WorkerProcessIdentity controller;long epoch;Guid controllerId;bool ready,closed,started,joined,business,inFrame,finalBoundary;WorkerV2FinalCut? cut;
    string? readiness,financial;bool reconciled,preserved;string[] pending=[];
    bool? normalCompleted;
    readonly List<Task> ownedTasks=[];
    readonly List<FileStream> immutableConfiguration=[];
    public WorkerV2Ownership Ownership{get;}
    public WorkerPhysicalSupervision? PhysicalSupervision{get;private set;}
    public WorkerV2Invocation Invocation=>invocation;
    public Guid RunId=>invocation.RunId;public long Generation=>invocation.Generation;
    public bool AdmissionClosed{get{lock(sync)return closed||!business;}}
    public bool BusinessAdmissionEstablished{get{lock(sync)return business;}}
    public CancellationToken StopAdmission=>admission.Token;public CancellationToken StartupCancellation=>startup.Token;
    public WorkerV2FinalCut? LastCut{get{lock(sync)return cut is null?null:cut with{Sources=cut.Sources.ToArray()};}}
    public WorkerV2Kernel(string invocationPath)
    {
        try
        {
        var bytes=WorkerV2Files.Read(invocationPath);WorkerV2Files.RejectDuplicateProperties(bytes);
        invocation=JsonSerializer.Deserialize<WorkerV2Invocation>(bytes,WorkerV2Files.Json)??throw new InvalidDataException("WORKER.V2.INVOCATION_NULL");
        if(invocation.Version!=2||invocation.RunId==Guid.Empty||invocation.Generation<1||invocation.ControllerEpoch<1||invocation.WorkerToken==Guid.Empty||invocation.StartOperationId==Guid.Empty)throw new InvalidDataException("WORKER.V2.INVOCATION_IDENTITY");
        HoldPin(new(Path.GetFullPath(invocationPath),bytes.LongLength,WorkerV2Files.Hash(bytes)));
        foreach(var pin in new[]{invocation.NormalInvocation,invocation.WorkerAssembly,invocation.SourceManifest,invocation.StrategyPreset,invocation.TargetManifest,invocation.GenerationMetadata})HoldPin(pin);
        if(invocation.PreparedHistoryPathBindings is{} bindings)HoldPin(bindings);
        if(invocation.ExecutionMode==WorkerV2ExecutionMode.NormalApplication)
        {
            WorkerV2Files.VerifyConfiguration(invocation);
            if(invocation.ConfigurationFiles is not {} configuration||Path.GetFileName(configuration.Application.Path)!="appsettings.json"||Path.GetFileName(configuration.Development.Path)!="appsettings.Development.json")throw new InvalidDataException("WORKER.V2.CONFIGURATION_PINS_REQUIRED");
            foreach(var pin in new[]{configuration.Application,configuration.Development})HoldPin(pin);
            var package=invocation.RuntimePackageManifest??throw new InvalidDataException("WORKER.V2.PACKAGE_PIN_REQUIRED");HoldPin(package);
            var inventory=WorkerRuntimePackageInventory.ReadAndVerify(package,requireBootstrapReady:true);
            var packageDocument=WorkerV2Files.ReadJson<System.Text.Json.Nodes.JsonObject>(package.Path,16*1024*1024);
            if(packageDocument["WorkerAssembly"]?.Deserialize<WorkerPinnedFile>(WorkerV2Files.Json)!=invocation.WorkerAssembly)throw new InvalidDataException("WORKER.V2.PACKAGE_WORKER_SELECTION_CHANGED");
            foreach(var required in new[]{invocation.WorkerAssembly,configuration.Application,configuration.Development})
                if(!inventory.Contains(required))throw new InvalidDataException("WORKER.V2.PACKAGE_REQUIRED_MEMBER_MISSING");
            foreach(var pin in inventory)HoldPin(pin,512L*1024*1024);
            HoldPin(invocation.SupervisionProfile??throw new InvalidDataException("WORKER.V2.SUPERVISION_PROFILE_REQUIRED"));
            HoldPin(invocation.SupervisionIdentity??throw new InvalidDataException("WORKER.V2.SUPERVISION_ORIGIN_REQUIRED"));
            var ordering=invocation.Ordering??throw new InvalidDataException("WORKER.V2.ORDERING_REQUIRED");HoldPin(ordering.Profile,1048576);
            foreach(var hash in new[]{ordering.SourcesSha256,ordering.TimerProfileSha256})if(hash.Length!=64||!hash.All(char.IsAsciiHexDigitLower))throw new InvalidDataException("WORKER.V2.ORDERING_PROVENANCE");
        }
        WorkerV2Files.Within(invocation.MutableDirectory,invocation.ProtocolDirectory);WorkerV2Files.Within(invocation.ProtocolDirectory,invocation.CapabilityFile);WorkerV2Files.Within(invocation.ProtocolDirectory,invocation.WorkerOwnershipPath);
        var cap=WorkerV2Files.Read(invocation.CapabilityFile,4096);if(cap.Length<32)throw new InvalidDataException("WORKER.V2.CAPABILITY_SHORT");capabilityHash=WorkerV2Files.Hash(cap);
        HoldPin(new(invocation.CapabilityFile,cap.LongLength,capabilityHash));
        controller=invocation.Controller;epoch=invocation.ControllerEpoch;controllerId=invocation.ControllerId;fence=new(invocation);
        fence.RequireLaunch(epoch,controllerId);if(!WorkerV2Files.AuthenticateProcess(controller))throw new InvalidDataException("WORKER.V2.CONTROLLER_DEAD");
        Ownership=new(2,RunId,Generation,invocation.WorkerToken,invocation.SubmittedRequestSha256,invocation.ResolvedCaseSha256,WorkerV2Files.CurrentProcess(),invocation.WorkerAssembly.Sha256,WorkerV2Files.Hash(bytes),invocation.TargetManifest.Sha256,invocation.GenerationMetadata.Sha256,controllerId,epoch);
        if(invocation.ExecutionMode==WorkerV2ExecutionMode.NormalApplication)PhysicalSupervision=new(invocation,failure=>Seal(failure.Code));
        WorkerV2Files.WriteImmutable(invocation.WorkerOwnershipPath,Ownership);
        if(File.Exists(FileAt("permanent-seal.json")))Seal("PRELAUNCH_SEAL",false);
        }
        catch {PhysicalSupervision?.Dispose();foreach(var lease in immutableConfiguration)lease.Dispose();admission.Dispose();startup.Dispose();throw;}
    }
    void HoldPin(WorkerPinnedFile pin,long maximumBytes=64*1024*1024)
    {
        if(pin.Bytes<1||pin.Bytes>maximumBytes)throw new InvalidDataException("WORKER.V2.LAUNCH_PIN_BOUNDS");
        WorkerV2Files.RequireSafePath(pin.Path);var lease=new FileStream(pin.Path,FileMode.Open,FileAccess.Read,FileShare.Read);
        try{if(lease.Length!=pin.Bytes||Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(lease))!=pin.Sha256)throw new InvalidDataException("WORKER.V2.PIN_CHANGED");immutableConfiguration.Add(lease);}
        catch{lease.Dispose();throw;}
    }
    public string FileAt(string name)=>WorkerV2Files.Within(invocation.ProtocolDirectory,Path.Combine(invocation.ProtocolDirectory,name));
    public void NormalStarted(){lock(sync){if(invocation.ExecutionMode!=WorkerV2ExecutionMode.NormalApplication)throw new InvalidOperationException("WORKER.V2.PROTOCOL_NOT_NORMAL");started=true;}}
    public void TrackOwnedTask(Task task){lock(sync)ownedTasks.Add(task);}
    public void NormalJoined(){lock(sync){if(ownedTasks.Any(task=>!task.IsCompleted))throw new InvalidOperationException("WORKER.V2.OWNED_EFFECT_NOT_JOINED");joined=true;}}
    public void ProtocolJoined(){lock(sync){if(invocation.ExecutionMode!=WorkerV2ExecutionMode.ProtocolQualificationOnly||started)throw new InvalidOperationException("WORKER.V2.PROTOCOL_SCOPE_CONFLICT");joined=true;}}
    public void NormalCompleted(bool successful){lock(sync){normalCompleted=successful;Seal(successful?"NORMAL_EOF":"NORMAL_FAILURE");WriteCut();WorkerV2Files.WriteImmutable(FileAt("normal-result.json"),Reply(invocation.StartOperationId,successful?"Completed":"Failed",successful?"WORKER.V2.NORMAL_COMPLETED":"WORKER.V2.NORMAL_FAILED"));}}
    public void PublishFinancial(byte[] original,bool isReconciled,bool originalsPreserved,string[] originalPaths)
    {
        foreach(var path in originalPaths)WorkerV2Files.Within(invocation.MutableDirectory,path);
        WorkerV2Files.WriteImmutableBytes(FileAt("financial-at-cut.json"),original);
        lock(sync){financial=WorkerV2Files.Hash(original);reconciled=isReconciled;preserved=originalsPreserved;pending=originalPaths.ToArray();}
    }
    public void MarkReady(string? evidenceSha=null)
    {
        RequireAsync(WorkerEpochEffect.PublishReadiness,CancellationToken.None).GetAwaiter().GetResult();
        lock(sync){if(ready||closed||invocation.ExecutionMode==WorkerV2ExecutionMode.NormalApplication&&!started)throw new InvalidOperationException("WORKER.V2.READY_FENCED");ready=true;readiness=evidenceSha;}
        WorkerV2Files.WriteImmutable(FileAt("startup-ready.json"),Reply(invocation.StartOperationId,invocation.ExecutionMode==WorkerV2ExecutionMode.NormalApplication?"Ready":"ProtocolReady",invocation.ExecutionMode==WorkerV2ExecutionMode.NormalApplication?"WORKER.V2.READY":"WORKER.V2.PROTOCOL_ONLY"));
    }
    public Task<Guid> WaitForReplayAsync(CancellationToken token)=>replay.Task.WaitAsync(token);
    public Task WaitForShutdownAsync(CancellationToken token)=>shutdown.Task.WaitAsync(token);
    public ValueTask RequireAsync(WorkerEpochEffect effect,CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        try{lock(sync){fence.Require(epoch,controllerId,business&&effect is WorkerEpochEffect.ReadSource or WorkerEpochEffect.AdmitFrame or WorkerEpochEffect.AdvanceClock);
            if(!business&&effect is WorkerEpochEffect.Startup or WorkerEpochEffect.PrepareHistory or WorkerEpochEffect.PublishReadiness)fence.RequireLaunch(epoch,controllerId);
            if(!WorkerV2Files.IsAlive(controller))throw new InvalidDataException("WORKER.V2.CONTROLLER_LOST");
            if(File.Exists(FileAt("permanent-seal.json")))Seal("PERMANENT_SEAL",false);
            if(closed&&effect is not(WorkerEpochEffect.DispatchEstablished or WorkerEpochEffect.ReconcileAtCut or WorkerEpochEffect.Shutdown))throw new OperationCanceledException("WORKER.V2.ADMISSION_CLOSED",admission.Token);}}
        catch{Seal("EPOCH_OR_OWNER_FENCED",false);throw;}return ValueTask.CompletedTask;
    }
    public void ObserveQuiescentBoundary(WorkerV2FinalCut value)
    {
        PhysicalSupervision?.Observe(value);
        lock(sync){if(cut is{} previous&&(value.BusinessUtc<previous.BusinessUtc||value.FrameSequence<previous.FrameSequence))throw new InvalidDataException("WORKER.V2.CUT_REGRESSION");cut=value with{Sources=value.Sources.ToArray()};inFrame=false;finalBoundary=value.LastFrameKind=="Final";if(closed)WriteCut();}
    }
    public void BeginAdmittedFrame(){lock(sync){if(closed)throw new OperationCanceledException("WORKER.V2.ADMISSION_CLOSED",admission.Token);fence.Require(epoch,controllerId,true);inFrame=true;finalBoundary=false;}}
    public void Seal(string reason,bool writeSeal=true)
    {
        lock(sync){if(!closed){closed=true;admission.Cancel();if(!business){startup.Cancel();replay.TrySetCanceled(startup.Token);}}
            if(writeSeal&&!File.Exists(FileAt("permanent-seal.json")))WorkerV2Files.WriteImmutable(FileAt("permanent-seal.json"),new WorkerV2Seal(2,RunId,Generation,controllerId,epoch,invocation.StartOperationId,reason,null,false,true,DateTimeOffset.UtcNow));}
    }
    bool ClosedAtFinalBoundary=>closed&&!inFrame&&(!business||finalBoundary);
    void WriteCut(){if(ClosedAtFinalBoundary&&finalBoundary&&cut is not null&&!File.Exists(FileAt("final-cut.json")))WorkerV2Files.WriteImmutable(FileAt("final-cut.json"),cut);}
    public async Task RunCommandsAsync(CancellationToken token)
    {
        Directory.CreateDirectory(FileAt("commands"));Directory.CreateDirectory(FileAt("replies"));
        var handled=new HashSet<Guid>();
        while(!token.IsCancellationRequested)
        {
            if(File.Exists(FileAt("permanent-seal.json")))Seal("PERMANENT_SEAL",false);
            var commandPaths=Directory.EnumerateFiles(FileAt("commands"),"*.json").Order(StringComparer.Ordinal).Take(4097).ToArray();
            if(commandPaths.Length>4096){Seal("COMMAND_BOUND_EXCEEDED");throw new InvalidDataException("WORKER.V2.COMMAND_BOUND");}
            foreach(var path in commandPaths)
            {
                var command=WorkerV2Files.ReadJson<WorkerV2Command>(path,16384);if(handled.Contains(command.OperationId))continue;
                WorkerV2Reply response;
                try{response=Handle(command);}catch(InvalidDataException){response=Reply(command.OperationId,"Rejected","WORKER.V2.COMMAND_FENCED");}
                if(response.Status=="ReplayAccepted"){PhysicalSupervision?.Phase("Replay");replay.TrySetResult(command.OperationId);}
                WorkerV2Files.WriteImmutable(FileAt("replies/"+command.OperationId.ToString("N")+".json"),response);handled.Add(command.OperationId);
            }
            try{await RequireAsync(WorkerEpochEffect.DispatchEstablished,token);}catch(OperationCanceledException)when(token.IsCancellationRequested){break;}catch{Seal("OWNER_LOST");}
            await Task.Delay(TimeSpan.FromMilliseconds(25),TimeProvider.System,token);
        }
    }
    WorkerV2Reply Handle(WorkerV2Command command)
    {
        lock(sync)
        {
            if(command.Version!=2||command.RunId!=RunId||command.Generation!=Generation||command.OperationId==Guid.Empty||command.SubmittedRequestSha256!=invocation.SubmittedRequestSha256||command.ResolvedCaseSha256!=invocation.ResolvedCaseSha256||command.CapabilitySha256!=capabilityHash)throw new InvalidDataException("WORKER.V2.COMMAND_AUTH");
            fence.Require(command.ControllerEpoch,command.ControllerId);
            if(command.Kind==WorkerV2CommandKind.AuthenticateAndFence)
            {
                if(command.ControllerProcess is not{} process||!WorkerV2Files.AuthenticateProcess(process))throw new InvalidDataException("WORKER.V2.RECOVERY_CONTROLLER_AUTH");
                if(command.ControllerEpoch<epoch)throw new InvalidDataException("WORKER.V2.STALE_EPOCH");
                Seal("TAKEOVER");epoch=command.ControllerEpoch;controllerId=command.ControllerId;controller=process;
                return Reply(command.OperationId,"AuthenticatedFenced","WORKER.V2.SAME_ATTEMPT_FENCED");
            }
            if(command.ControllerEpoch!=epoch||command.ControllerId!=controllerId)throw new InvalidDataException("WORKER.V2.STALE_EPOCH");
            switch(command.Kind)
            {
                case WorkerV2CommandKind.Replay:
                    fence.Require(epoch,controllerId,true);
                    if(closed||!ready||command.OperationId!=WorkerV2OperationIds.Replay(invocation.StartOperationId))throw new InvalidDataException("WORKER.V2.REPLAY_FENCED");
                    business=true;return Reply(command.OperationId,"ReplayAccepted","WORKER.V2.REPLAY_ACCEPTED");
                case WorkerV2CommandKind.Seal:Seal("CONTROLLER_SEAL");WriteCut();return Reply(command.OperationId,ClosedAtFinalBoundary?"AdmissionClosed":"Sealing",ClosedAtFinalBoundary?"WORKER.V2.ADMISSION_SEALED":"WORKER.V2.SEAL_PENDING_CUT");
                case WorkerV2CommandKind.Shutdown:Seal("SHUTDOWN");shutdown.TrySetResult();return Reply(command.OperationId,joined?"Joined":"Unjoined",joined?"WORKER.V2.JOINED":"WORKER.V2.JOIN_PENDING");
                default:return Reply(command.OperationId,normalCompleted is true?"Completed":normalCompleted is false?"Failed":"Inspected",normalCompleted is true?"WORKER.V2.NORMAL_COMPLETED":normalCompleted is false?"WORKER.V2.NORMAL_FAILED":"WORKER.V2.INSPECTED");
            }
        }
    }
    public WorkerV2Reply Reply(Guid operation,string status,string code)=>new(2,RunId,Generation,operation,controllerId,epoch,status,code,Ownership,(!business&&!inFrame)||ClosedAtFinalBoundary,ClosedAtFinalBoundary&&finalBoundary?LastCut:null,BusinessAdmissionEstablished,readiness,financial,reconciled,preserved,pending.ToArray(),started,invocation.ExecutionMode==WorkerV2ExecutionMode.NormalApplication&&joined);
    public void PublishExit(string code){Seal("EXIT");lock(sync)WriteCut();WorkerV2Files.WriteImmutable(FileAt("worker-exit.json"),Reply(invocation.StartOperationId,joined?"Joined":"Unjoined",code));}
    public void Dispose(){try{PhysicalSupervision?.Dispose();}finally{foreach(var lease in immutableConfiguration)lease.Dispose();admission.Dispose();startup.Dispose();}}
}

