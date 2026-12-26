using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;

namespace TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;

/// <summary>Real process/file actuator. Protocol-only child qualification is explicit and cannot become normal application proof.</summary>
public sealed partial class ProcessCaseControlWorkerBoundary:ICaseControlWorkerBoundary,IAsyncDisposable
{
    sealed record Child(Process Process,WorkerV2LaunchPlan Plan,WorkerProcessIdentity Identity,Task Output,Task Error);
    readonly VersionedControlStore store;readonly ControlStoreOwnerLease owner;readonly ControllerEffectFence fence;
    readonly IWorkerV2LaunchFactory factory;readonly WorkerV2ProcessOptions options;readonly SemaphoreSlim launchGate=new(1,1);
    readonly Dictionary<Guid,WorkerV2LaunchPlan> plans=[];readonly Dictionary<Guid,Child> children=[];
    readonly List<WorkerBridgeObservation> observations=[];
    public bool SupportsEpochFenceAndFinalCut=>true;
    public WorkerBridgeObservation[] Observations{get{lock(observations)return observations.ToArray();}}
    public ProcessCaseControlWorkerBoundary(VersionedControlStore store,ControlStoreOwnerLease owner,IWorkerV2LaunchFactory factory,WorkerV2ProcessOptions? options=null)
    {
        (this.store,this.owner,this.factory,this.options)=(store,owner,factory,options??WorkerV2ProcessOptions.Default);fence=new(store,owner);
        if(this.options.ReplyTimeout<=TimeSpan.Zero||this.options.ReplyTimeout>TimeSpan.FromHours(1)||this.options.ExitTimeout<=TimeSpan.Zero||this.options.ExitTimeout>TimeSpan.FromMinutes(5))throw new ArgumentException("Finite worker reply and join budgets required.");
    }
    public async Task PrepareAsync(ControlAttemptAddress attempt,JsonObject submittedInputs,CancellationToken token)
    {
        fence.Require(attempt,"Prepare");var plan=await factory.PrepareAsync(attempt,(JsonObject)submittedInputs.DeepClone(),token);fence.Require(attempt,"Prepare");
        await ValidatePlanAsync(attempt,plan,token);await WorkerBridgeFiles.WriteImmutableAsync(plan.InvocationPath,plan.Invocation,token);
        await launchGate.WaitAsync(token);try{fence.Require(attempt,"Prepare");plans[attempt.RunId]=plan;}finally{launchGate.Release();}
    }
    public async Task<ControlledWorkerIdentity> StartAsync(ControlAttemptAddress attempt,CancellationToken token)
    {
        fence.Require(attempt,"Start");var plan=await PlanAsync(attempt,token);await ValidatePlanAsync(attempt,plan,token);fence.Require(attempt,"Start");
        Child child;
        await launchGate.WaitAsync(token);try
        {
            fence.Require(attempt,"Start");RequireNotSealed(plan);
            if(children.TryGetValue(attempt.RunId,out var prior))WorkerBridgeFiles.Fail("WORKER.BRIDGE.START_ALREADY_ISSUED");
            if(File.Exists(plan.Invocation.WorkerOwnershipPath)||File.Exists(Path.Combine(plan.Invocation.ProtocolDirectory,"launch-process.json")))WorkerBridgeFiles.Fail("WORKER.BRIDGE.PREVIOUS_LAUNCH_MUST_RECOVER");
            var start=new ProcessStartInfo(plan.Executable.Path){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=Path.GetDirectoryName(plan.Assembly.Path)!};
            start.ArgumentList.Add(plan.Assembly.Path);start.ArgumentList.Add("--backtesting-worker-v2");start.ArgumentList.Add(plan.InvocationPath);
            // No inherited operational connection strings, API keys or profile configuration.
            var temporary=WorkerProcessEnvironment.Configure(start,plan.Invocation.MutableDirectory);
            fence.Require(attempt,"Start");RequireNotSealed(plan);WorkerBridgeFiles.RequireNoLinks(temporary);Directory.CreateDirectory(temporary);WorkerBridgeFiles.RequireNoLinks(temporary);
            fence.Require(attempt,"Start");RequireNotSealed(plan);var process=Process.Start(start)??throw new IOException("WORKER.BRIDGE.CREATE_FAILED");
            // Retain the actual handle immediately. Windows may not expose MainModule yet;
            // a failed probe must never turn an already-created child into NotCreated.
            child=new(process,plan,new(process.Id,0,plan.Executable.Path,plan.Executable.Sha256),DrainAsync(process.StandardOutput),DrainAsync(process.StandardError));children.Add(attempt.RunId,child);
            var identity=await CaptureStartedAsync(process,plan.Executable.Sha256,token);child=child with{Identity=identity};children[attempt.RunId]=child;
            await WorkerBridgeFiles.WriteImmutableAsync(Path.Combine(plan.Invocation.ProtocolDirectory,"launch-process.json"),identity,token);
        }
        finally{launchGate.Release();}
        var reply=await WaitReplyAsync(plan,Path.Combine(plan.Invocation.ProtocolDirectory,"startup-ready.json"),plan.Invocation.StartOperationId,attempt,token);
        fence.Require(attempt,"Start");var ownership=await OwnershipAsync(plan,token);RequireSameProcess(ownership.Worker,child.Identity);RequireReplyOwnership(reply,ownership);
        var normal=plan.Invocation.ExecutionMode==WorkerV2ExecutionMode.NormalApplication;
        if(normal?(reply.Status!="Ready"||reply.Code!="WORKER.V2.READY"||!reply.NormalApplicationStarted):(reply.Status!="ProtocolReady"||reply.Code!="WORKER.V2.PROTOCOL_ONLY"||reply.NormalApplicationStarted))WorkerBridgeFiles.Fail("WORKER.BRIDGE.READINESS_SCOPE_INVALID");
        if(!WorkerBridgeFiles.IsHash(reply.ReadinessEvidenceSha256))WorkerBridgeFiles.Fail("WORKER.BRIDGE.READINESS_EVIDENCE_MISSING");
        if(normal)await VerifyNormalReadinessAsync(plan,ownership,reply,token);
        var identityResult=Identity(plan,ownership);lock(observations)observations.Add(new(attempt.RunId,attempt.Generation,identityResult.ProcessId,identityResult.ProcessStartedAtUtc.UtcTicks,plan.Assembly.Sha256,identityResult.ResourceOwnerSha256,!normal));
        if(normal)_=ReplayAfterRunningAsync(attempt,plan);
        return identityResult;
    }
    public async Task<WorkerCloseReceipt> CloseAdmissionAsync(ControlAttemptAddress attempt,ControlledWorkerIdentity? worker,ControlCloseReason reason,CancellationToken token)
    {
        fence.Require(attempt,"CloseAdmission");var plan=await PlanAsync(attempt,token);await SealAsync(attempt,plan,reason,token);fence.Require(attempt,"CloseAdmission");
        if(!File.Exists(plan.Invocation.WorkerOwnershipPath))
        {
            await launchGate.WaitAsync(token);try{fence.Require(attempt,"CloseAdmission");if(!children.ContainsKey(attempt.RunId))return new(true,true,null,null,[],await SealHashAsync(plan,token),false);}finally{launchGate.Release();}
        }
        await WaitOwnershipAsync(plan,token);var ownership=await OwnershipAsync(plan,token);var exact=Identity(plan,ownership);if(worker is not null&&exact!=worker)WorkerBridgeFiles.Fail("WORKER.BRIDGE.WORKER_IDENTITY_CHANGED");
        if(await ArchivedExitAsync(attempt,plan,ownership,token) is{} archived)
            return new(true,true,exact,Cut(archived),await PendingAsync(plan,archived,token),await ExitedWitnessHashAsync(plan,token),archived.BusinessAdmissionEstablished);
        var reply=await CommandAsync(attempt,plan,WorkerV2CommandKind.Seal,token);fence.Require(attempt,"CloseAdmission");RequireReplyOwnership(reply,ownership);
        using(var budget=CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            budget.CancelAfter(options.ReplyTimeout);
            while(!reply.AdmissionClosed||(reply.BusinessAdmissionEstablished&&reply.FinalCut is null))
            {await Task.Delay(25,budget.Token);fence.Require(attempt,"CloseAdmission");reply=await CommandAsync(attempt,plan,WorkerV2CommandKind.Inspect,budget.Token);RequireReplyOwnership(reply,ownership);}
        }
        return new(true,true,exact,Cut(reply),await PendingAsync(plan,reply,token),ReplyHash(reply),reply.BusinessAdmissionEstablished);
    }
    public async Task<WorkerDrainReceipt> DrainAndJoinAsync(ControlAttemptAddress attempt,WorkerCloseReceipt closed,CancellationToken token)
    {
        fence.Require(attempt,"DrainAndJoin");var plan=await PlanAsync(attempt,token);if(!File.Exists(SealPath(plan)))WorkerBridgeFiles.Fail("WORKER.BRIDGE.DRAIN_REQUIRES_SEAL");
        if(closed.Worker is null&&!File.Exists(plan.Invocation.WorkerOwnershipPath))
        {await launchGate.WaitAsync(token);try{fence.Require(attempt,"DrainAndJoin");if(children.ContainsKey(attempt.RunId))WorkerBridgeFiles.Fail("WORKER.BRIDGE.UNKNOWN_CREATED_CHILD");return new(true,closed.FinalCut,ControlReconciliation.NotRequired,true,false,[],await SealHashAsync(plan,token));}finally{launchGate.Release();}}
        var ownership=await OwnershipAsync(plan,token);if(Identity(plan,ownership)!=closed.Worker)WorkerBridgeFiles.Fail("WORKER.BRIDGE.DRAIN_IDENTITY_CHANGED");
        if(await ArchivedExitAsync(attempt,plan,ownership,token) is{} archived)return await DrainFactsAsync(plan,archived,closed.FinalCut,token);
        var reply=await CommandAsync(attempt,plan,WorkerV2CommandKind.Shutdown,token);RequireReplyOwnership(reply,ownership);
        using(var budget=CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            budget.CancelAfter(options.ExitTimeout);
            while(reply.Status!="Joined")
            {
                if(File.Exists(Path.Combine(plan.Invocation.ProtocolDirectory,"worker-exit.json")))
                {reply=await ReadExitAsync(attempt,plan,budget.Token);RequireReplyOwnership(reply,ownership);if(reply.Status!="Joined")WorkerBridgeFiles.Fail("WORKER.BRIDGE.CHILD_JOIN_NOT_PROVEN");break;}
                await Task.Delay(50,budget.Token);fence.Require(attempt,"DrainAndJoin");reply=await CommandAsync(attempt,plan,WorkerV2CommandKind.Shutdown,budget.Token);RequireReplyOwnership(reply,ownership);
            }
        }
        if(Cut(reply)!=closed.FinalCut||!reply.AdmissionClosed)WorkerBridgeFiles.Fail("WORKER.BRIDGE.CUT_CHANGED");
        await JoinAsync(attempt,plan,ownership,token);fence.Require(attempt,"DrainAndJoin");
        var exit=await ReadExitAsync(attempt,plan,token);RequireReplyOwnership(exit,ownership);
        if(exit.Version!=2||exit.RunId!=attempt.RunId||exit.Generation!=attempt.Generation||exit.ControllerEpoch!=owner.Epoch||exit.ControllerId!=owner.ControllerId||exit.Status!="Joined"||Cut(exit)!=closed.FinalCut)WorkerBridgeFiles.Fail("WORKER.BRIDGE.CHILD_JOIN_NOT_PROVEN");
        return await DrainFactsAsync(plan,exit,closed.FinalCut,token);
    }
    async Task<WorkerDrainReceipt> DrainFactsAsync(WorkerV2LaunchPlan plan,WorkerV2Reply exit,ControlBusinessCut? cut,CancellationToken token)
    {
        if(Cut(exit)!=cut)WorkerBridgeFiles.Fail("WORKER.BRIDGE.CUT_CHANGED");
        var pending=await PendingAsync(plan,exit,token);var protocolOnly=plan.Invocation.ExecutionMode==WorkerV2ExecutionMode.ProtocolQualificationOnly;
        var reconciled=false;var hasFinancial=WorkerBridgeFiles.IsHash(exit.FinancialEvidenceSha256);
        WorkerFinancialCutFacts? facts=null;
        if(hasFinancial)
        {var bytes=await WorkerBridgeFiles.ReadAsync(Path.Combine(plan.Invocation.ProtocolDirectory,"financial-at-cut.json"),token);if(WorkerBridgeFiles.Hash(bytes)!=exit.FinancialEvidenceSha256)WorkerBridgeFiles.Fail("WORKER.BRIDGE.FINANCIAL_ORIGINAL_CHANGED");facts=WorkerFinancialCutFacts.Read(bytes,plan.Invocation,exit);reconciled=facts.Reconciled;}
        var exposure=facts?.UnexpectedExposure??false;
        if(facts is{UnexpectedExposure:true}||facts is{PendingOperations:>0})pending=[..pending,new("FinancialAtCut:"+facts!.EvidenceSha256,facts.BrokerIdentity,null,"Unknown",facts.EvidenceSha256)];
        if(!protocolOnly&&(!exit.NormalApplicationStarted||!exit.NormalApplicationJoined))WorkerBridgeFiles.Fail("WORKER.BRIDGE.NORMAL_WRITERS_NOT_JOINED");
        if(protocolOnly&&(exit.NormalApplicationStarted||exit.NormalApplicationJoined))WorkerBridgeFiles.Fail("WORKER.BRIDGE.PROTOCOL_SCOPE_CONFLICT");
        var recon=pending.Length>0||exposure?ControlReconciliation.Incomplete:protocolOnly?ControlReconciliation.NotRequired:reconciled?ControlReconciliation.Complete:ControlReconciliation.Incomplete;
        return new(true,cut,recon,exit.OriginalsPreserved,exposure,pending,ReplyHash(exit));
    }
    public async Task<WorkerRecoveryReceipt> AuthenticateAndFenceExistingAsync(ControlAttemptAddress attempt,ControlledWorkerIdentity? recordedWorker,CancellationToken token)
    {
        fence.Require(attempt,"AuthenticateExisting");var plan=await PlanAsync(attempt,token);await SealAsync(attempt,plan,ControlCloseReason.ControllerRecovery,token);fence.Require(attempt,"AuthenticateExisting");
        if(!File.Exists(plan.Invocation.WorkerOwnershipPath))
        {await launchGate.WaitAsync(token);try{if(!children.ContainsKey(attempt.RunId))return new(true,true,null,await SealHashAsync(plan,token));}finally{launchGate.Release();}}
        var ownership=await OwnershipAsync(plan,token);var identity=Identity(plan,ownership);if(recordedWorker is not null&&recordedWorker!=identity)WorkerBridgeFiles.Fail("WORKER.BRIDGE.RECOVERY_IDENTITY_CHANGED");
        if(ExactProcessHasExited(ownership.Worker))
        {await ObserveExitedRecoveryAsync(attempt,plan,ownership,token);fence.Require(attempt,"AuthenticateExisting");return new(true,true,identity,await ExitedWitnessHashAsync(plan,token));}
        RequireLiveProcess(ownership.Worker);var reply=await CommandAsync(attempt,plan,WorkerV2CommandKind.AuthenticateAndFence,token);fence.Require(attempt,"AuthenticateExisting");RequireReplyOwnership(reply,ownership);
        if(reply.Status!="AuthenticatedFenced")WorkerBridgeFiles.Fail("WORKER.BRIDGE.RECOVERY_FENCE_MISSING");
        using(var budget=CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            budget.CancelAfter(options.ReplyTimeout);
            while(!reply.AdmissionClosed||(reply.BusinessAdmissionEstablished&&reply.FinalCut is null))
            {await Task.Delay(25,budget.Token);fence.Require(attempt,"AuthenticateExisting");reply=await CommandAsync(attempt,plan,WorkerV2CommandKind.Inspect,budget.Token);RequireReplyOwnership(reply,ownership);}
        }
        fence.Require(attempt,"AuthenticateExisting");return new(true,true,identity,ReplyHash(reply));
    }
    public async Task ResetFreshAsync(ControlAttemptAddress predecessor,CancellationToken token)
    {fence.Require(predecessor,"ResetFresh");if(predecessor.EffectOperationId is null)WorkerBridgeFiles.Fail("WORKER.BRIDGE.RESET_OPERATION_MISSING");await factory.ResetOwnedAsync(predecessor,token);fence.Require(predecessor,"ResetFresh");}
    internal static async Task VerifyNormalReadinessAsync(WorkerV2LaunchPlan plan,WorkerV2Ownership ownership,WorkerV2Reply reply,CancellationToken token)
    {
        await WorkerBridgeFiles.VerifyPinAsync(plan.Invocation.NormalInvocation,token);
        var normal=await WorkerBridgeFiles.ReadAsync<JsonObject>(plan.Invocation.NormalInvocation.Path,token);
        var readyPath=WorkerBridgeFiles.Owned(plan.Invocation.MutableDirectory,normal["ReadinessReceiptPath"]?.GetValue<string>()??"");
        var bytes=await WorkerBridgeFiles.ReadAsync(readyPath,token);var ready=JsonNode.Parse(bytes)!.AsObject();var run=normal["Run"]!;
        if(ready["Version"]?.GetValue<int>()!=1||ready["RunId"]?.GetValue<Guid>()!=plan.Invocation.RunId||ready["Generation"]?.GetValue<long>()!=plan.Invocation.Generation
            ||ready["RequestSha256"]?.GetValue<string>()!=run["RequestSha256"]?.GetValue<string>()||ready["TargetRegistrySha256"]?.GetValue<string>()!=plan.Invocation.TargetManifest.Sha256
            ||ready["TargetRegistrySha256"]?.GetValue<string>()!=run["TargetRegistrySha256"]?.GetValue<string>()||ready["ApplicationState"]?.GetValue<string>()!="Running"
            ||ready["FeedsAndSeedsReady"]?.GetValue<bool>()!=true||ready["CapitalReady"]?.GetValue<bool>()!=true||ready["ReplayAdmissionClosed"]?.GetValue<bool>()!=true
            ||ready["Worker"]?["ProcessId"]?.GetValue<int>()!=ownership.Worker.ProcessId||ready["Worker"]?["StartedUtcTicks"]?.GetValue<long>()!=ownership.Worker.ProcessStartedUtcTicks
            ||!string.Equals(ready["Worker"]?["ExecutablePath"]?.GetValue<string>(),ownership.Worker.ExecutablePath,StringComparison.OrdinalIgnoreCase))WorkerBridgeFiles.Fail("WORKER.BRIDGE.NORMAL_READINESS_IDENTITY");
        var evidencePath=WorkerBridgeFiles.Owned(plan.Invocation.MutableDirectory,ready["EvidencePath"]?.GetValue<string>()??"");var evidence=await WorkerBridgeFiles.ReadAsync(evidencePath,token);
        var sha=ready["EvidenceSha256"]?.GetValue<string>();if(!WorkerBridgeFiles.IsHash(sha)||WorkerBridgeFiles.Hash(evidence)!=sha)WorkerBridgeFiles.Fail("WORKER.BRIDGE.NORMAL_READINESS_ORIGINAL_CHANGED");
        // The protocol binds the actual ordinary readiness evidence bytes, not a syntactic health hash.
        if(reply.ReadinessEvidenceSha256!=sha)WorkerBridgeFiles.Fail("WORKER.BRIDGE.NORMAL_READINESS_PROTOCOL_BINDING");
    }
    /// <summary>Host-owned completion observation only. It cannot start/replay a worker or provide a public evidence-injection route.</summary>
    public async Task<WorkerV2Reply> InspectAsync(ControlAttemptAddress address,CancellationToken token=default)
    {
        RequireSelectedOwner(address);var plan=await PlanAsync(address,token);var ownership=await OwnershipAsync(plan,token);var reply=await CommandAsync(address,plan,WorkerV2CommandKind.Inspect,token);RequireSelectedOwner(address);RequireReplyOwnership(reply,ownership);return reply;
    }
    /// <summary>Reads the immutable normal-host completion; creates no IPC command and never grants financial acceptance.</summary>
    public async Task<WorkerV2Reply?> ReadNormalCompletionIfPresentAsync(ControlAttemptAddress address,CancellationToken token=default)
    {
        RequireSelectedOwner(address);var plan=await PlanAsync(address,token);var path=Path.Combine(plan.Invocation.ProtocolDirectory,"normal-result.json");
        if(!File.Exists(path))
        {
            var owned=await OwnershipAsync(plan,token);
            try{RequireLiveProcess(owned.Worker);}catch(ArgumentException){WorkerBridgeFiles.Fail("WORKER.BRIDGE.NORMAL_RESULT_MISSING_AFTER_EXIT");}
            catch(InvalidOperationException error)when(error is not CaseControlException){WorkerBridgeFiles.Fail("WORKER.BRIDGE.NORMAL_RESULT_MISSING_AFTER_EXIT");}
            catch(CaseControlException error)when(error.Code=="WORKER.BRIDGE.PROCESS_NOT_LIVE"){WorkerBridgeFiles.Fail("WORKER.BRIDGE.NORMAL_RESULT_MISSING_AFTER_EXIT");}
            RequireSelectedOwner(address);return null;
        }
        if(plan.Invocation.ExecutionMode!=WorkerV2ExecutionMode.NormalApplication)WorkerBridgeFiles.Fail("WORKER.BRIDGE.NORMAL_COMPLETION_SCOPE");
        var reply=await WorkerBridgeFiles.ReadAsync<WorkerV2Reply>(path,token);var ownership=await OwnershipAsync(plan,token);RequireSelectedOwner(address);RequireReplyOwnership(reply,ownership);
        ValidateNormalCompletionReply(reply,plan.Invocation,owner.ControllerId,owner.Epoch);
        if(reply.FinalCut is{} reported)
        {
            var final=await WorkerBridgeFiles.ReadAsync<WorkerV2FinalCut>(Path.Combine(plan.Invocation.ProtocolDirectory,"final-cut.json"),token);
            if(WorkerBridgeFiles.Hash(JsonSerializer.SerializeToUtf8Bytes(final,WorkerBridgeFiles.Json))!=WorkerBridgeFiles.Hash(JsonSerializer.SerializeToUtf8Bytes(reported,WorkerBridgeFiles.Json)))WorkerBridgeFiles.Fail("WORKER.BRIDGE.NORMAL_COMPLETION_CUT_CHANGED");
        }
        return reply;
    }
    internal static void ValidateNormalCompletionReply(WorkerV2Reply reply,WorkerV2Invocation invocation,Guid controllerId,long epoch)
    {
        if(reply.Version!=2||reply.RunId!=invocation.RunId||reply.Generation!=invocation.Generation||reply.ControllerId!=controllerId||reply.ControllerEpoch!=epoch
            ||reply.OperationId!=invocation.StartOperationId||!reply.AdmissionClosed||!reply.NormalApplicationStarted||!reply.NormalApplicationJoined
            ||!(reply.Status=="Completed"&&reply.Code=="WORKER.V2.NORMAL_COMPLETED"||reply.Status=="Failed"&&reply.Code=="WORKER.V2.NORMAL_FAILED"))WorkerBridgeFiles.Fail("WORKER.BRIDGE.NORMAL_COMPLETION_INVALID");
        _=Cut(reply);
    }
    void RequireSelectedOwner(ControlAttemptAddress address)
    {
        store.RequireCurrent(owner);var selected=store.Read().State.Deserialize<CaseControlState>(WorkerBridgeFiles.Json)?.Current;
        if(address.OwnerEpoch!=owner.Epoch||selected is null||selected.RunId!=address.RunId||selected.Generation!=address.Generation||selected.SubmittedRequestSha256!=address.SubmittedRequestSha256||selected.ResolvedCaseSha256!=address.ResolvedCaseSha256)WorkerBridgeFiles.Fail("WORKER.BRIDGE.INSPECT_ATTEMPT_FENCED");
    }
    async Task<WorkerV2LaunchPlan> PlanAsync(ControlAttemptAddress address,CancellationToken token)
    {
        WorkerV2LaunchPlan? plan;await launchGate.WaitAsync(token);try{plans.TryGetValue(address.RunId,out plan);}finally{launchGate.Release();}
        if(plan is null){plan=await factory.ResolveAsync(address,token);ValidateLayout(address,plan);if(File.Exists(plan.InvocationPath)){await launchGate.WaitAsync(token);try{plans.TryAdd(address.RunId,plan);}finally{launchGate.Release();}}}
        RequireAddress(address,plan);return plan;
    }
    async Task ValidatePlanAsync(ControlAttemptAddress address,WorkerV2LaunchPlan plan,CancellationToken token)
    {
        store.RequireCurrent(owner);ValidateLayout(address,plan);var v=plan.Invocation;
        foreach(var pin in new[]{plan.Executable,plan.Assembly,plan.PackageManifest,v.NormalInvocation,v.SourceManifest,v.StrategyPreset,v.TargetManifest,v.GenerationMetadata})await WorkerBridgeFiles.VerifyPinAsync(pin,token);
        if(v.PreparedHistoryPathBindings is{} bindings)await WorkerBridgeFiles.VerifyPinAsync(bindings,token);
        if(v.ExecutionMode==WorkerV2ExecutionMode.NormalApplication)
        {
            if(v.SupervisionProfile is null||v.SupervisionIdentity is null||v.Ordering is null)WorkerBridgeFiles.Fail("WORKER.BRIDGE.PHYSICAL_AND_ORDERING_BINDINGS_REQUIRED");
            foreach(var selected in new[]{v.SupervisionProfile!,v.SupervisionIdentity!,v.Ordering!.Profile}){WorkerV2Files.Within(v.ControlNamespace,selected.Path);await WorkerBridgeFiles.VerifyPinAsync(selected,token);}
            var profile=TomasAI.IFM.Application.Backtesting.CaseSupervision.SupervisionProfile.Read(await WorkerBridgeFiles.ReadAsync(v.SupervisionProfile!.Path,token),v.SupervisionProfile.Sha256);
            var identity=await WorkerBridgeFiles.ReadAsync<TomasAI.IFM.Application.Backtesting.CaseSupervision.AttemptBudgetIdentity>(v.SupervisionIdentity!.Path,token);
            if(identity.RunId!=v.RunId||identity.Generation!=v.Generation||identity.StartOperationId!=v.StartOperationId||identity.SubmittedRequestSha256!=v.SubmittedRequestSha256||identity.ProfileSha256!=profile.Sha256)WorkerBridgeFiles.Fail("WORKER.BRIDGE.SUPERVISION_SUBJECT");
        }

        if(v.ExecutionMode==WorkerV2ExecutionMode.NormalApplication&&v.ConfigurationFiles is null)WorkerBridgeFiles.Fail("WORKER.BRIDGE.PINNED_CONFIGURATION_REQUIRED");
        if(v.ConfigurationFiles is{} configuration){await WorkerBridgeFiles.VerifyPinAsync(configuration.Application,token);await WorkerBridgeFiles.VerifyPinAsync(configuration.Development,token);}
        var package=await WorkerBridgeFiles.ReadAsync<JsonObject>(plan.PackageManifest.Path,token);
        if(package["Version"]?.GetValue<int>()!=2||package["ProtocolVersion"]?.GetValue<string>()!="CaseWorkerEpochFence.v2"||package["WorkerAssemblySha256"]?.GetValue<string>()!=plan.Assembly.Sha256||package["ExecutionMode"]?.GetValue<string>()!=v.ExecutionMode.ToString())WorkerBridgeFiles.Fail("WORKER.BRIDGE.MIXED_PACKAGE_PROTOCOL");
        if(v.ExecutionMode==WorkerV2ExecutionMode.NormalApplication)
        {
            if(v.RuntimePackageManifest!=plan.PackageManifest)WorkerBridgeFiles.Fail("WORKER.BRIDGE.RUNTIME_PACKAGE_MANIFEST_REQUIRED");
            _=WorkerRuntimePackageInventory.ReadAndVerify(plan.PackageManifest,requireBootstrapReady:true,cancellation:token);
        }
        _=await WorkerBridgeFiles.CapabilityHashAsync(v.CapabilityFile,token);store.RequireCurrent(owner);
    }
    void ValidateLayout(ControlAttemptAddress address,WorkerV2LaunchPlan plan)
    {
        store.RequireCurrent(owner);RequireAddress(address,plan);var v=plan.Invocation;
        if(plan.Version!=2||v.Version!=2||v.WorkerToken==Guid.Empty||v.StartOperationId==Guid.Empty||v.ControllerId==Guid.Empty||v.ControllerEpoch<=0||v.WorkerAssembly!=plan.Assembly)WorkerBridgeFiles.Fail("WORKER.BRIDGE.VERSION_OR_PACKAGE_INVALID");
        if(v.ExecutionMode!=WorkerV2ExecutionMode.NormalApplication&&!options.AllowProtocolQualificationOnly)WorkerBridgeFiles.Fail("WORKER.BRIDGE.NORMAL_PACKAGE_REQUIRED");
        WorkerBridgeFiles.Owned(v.MutableDirectory,v.ProtocolDirectory);WorkerBridgeFiles.Owned(v.MutableDirectory,plan.InvocationPath);WorkerBridgeFiles.Owned(v.ProtocolDirectory,v.CapabilityFile);
        if(Path.GetFullPath(v.WorkerOwnershipPath)!=Path.Combine(Path.GetFullPath(v.ProtocolDirectory),"worker-ownership.json"))WorkerBridgeFiles.Fail("WORKER.BRIDGE.OWNERSHIP_PATH");
    }
    static void RequireAddress(ControlAttemptAddress a,WorkerV2LaunchPlan p)
    {var v=p.Invocation;if(a.RunId!=v.RunId||a.Generation!=v.Generation||a.SubmittedRequestSha256!=v.SubmittedRequestSha256||a.ResolvedCaseSha256!=v.ResolvedCaseSha256)WorkerBridgeFiles.Fail("WORKER.BRIDGE.ATTEMPT_MISMATCH");}
    async Task SealAsync(ControlAttemptAddress a,WorkerV2LaunchPlan p,ControlCloseReason reason,CancellationToken token)
    {
        await launchGate.WaitAsync(token);try
        {
            store.RequireCurrent(owner);if(File.Exists(SealPath(p)))
            {var prior=await WorkerBridgeFiles.ReadAsync<WorkerV2Seal>(SealPath(p),token);if(prior.Version!=2||prior.RunId!=a.RunId||prior.Generation!=a.Generation||!prior.PermanentlyClosed)WorkerBridgeFiles.Fail("WORKER.BRIDGE.SEAL_CONFLICT");return;}
            await WorkerBridgeFiles.WriteImmutableAsync(SealPath(p),new WorkerV2Seal(2,a.RunId,a.Generation,owner.ControllerId,owner.Epoch,Guid.NewGuid(),reason.ToString(),null,false,true,DateTimeOffset.UtcNow),token);
        }finally{launchGate.Release();}
    }
    static string SealPath(WorkerV2LaunchPlan p)=>Path.Combine(p.Invocation.ProtocolDirectory,"permanent-seal.json");
    static void RequireNotSealed(WorkerV2LaunchPlan p){if(File.Exists(SealPath(p)))WorkerBridgeFiles.Fail("WORKER.BRIDGE.PERMANENTLY_SEALED");}
    static async Task<string> SealHashAsync(WorkerV2LaunchPlan p,CancellationToken token)=>WorkerBridgeFiles.Hash(await WorkerBridgeFiles.ReadAsync(SealPath(p),token));
    async Task<WorkerV2Ownership> OwnershipAsync(WorkerV2LaunchPlan p,CancellationToken token)
    {
        var x=await WorkerBridgeFiles.ReadAsync<WorkerV2Ownership>(p.Invocation.WorkerOwnershipPath,token);var v=p.Invocation;
        var rawInvocation=await WorkerBridgeFiles.ReadAsync(p.InvocationPath,token);if(JsonSerializer.Deserialize<WorkerV2Invocation>(rawInvocation,WorkerBridgeFiles.Json)!=v)WorkerBridgeFiles.Fail("WORKER.BRIDGE.RETAINED_INVOCATION_CHANGED");
        if(x.Version!=2||x.RunId!=v.RunId||x.Generation!=v.Generation||x.WorkerToken!=v.WorkerToken||x.SubmittedRequestSha256!=v.SubmittedRequestSha256||x.ResolvedCaseSha256!=v.ResolvedCaseSha256||x.WorkerAssemblySha256!=p.Assembly.Sha256||x.InvocationSha256!=WorkerBridgeFiles.Hash(rawInvocation)||x.TargetManifestSha256!=v.TargetManifest.Sha256||x.GenerationMetadataSha256!=v.GenerationMetadata.Sha256||x.LaunchControllerId!=v.ControllerId||x.LaunchControllerEpoch!=v.ControllerEpoch)WorkerBridgeFiles.Fail("WORKER.BRIDGE.OWNERSHIP_INVALID");
        if(x.Worker.ExecutableSha256!=p.Executable.Sha256||!string.Equals(Path.GetFullPath(x.Worker.ExecutablePath),Path.GetFullPath(p.Executable.Path),StringComparison.OrdinalIgnoreCase))WorkerBridgeFiles.Fail("WORKER.BRIDGE.PROCESS_BINARY_CHANGED");
        await WorkerBridgeFiles.VerifyPinAsync(p.Executable,token);return x;
    }
    static ControlledWorkerIdentity Identity(WorkerV2LaunchPlan p,WorkerV2Ownership o)=>new(o.WorkerToken,o.Worker.ProcessId,new DateTimeOffset(o.Worker.ProcessStartedUtcTicks,TimeSpan.Zero),WorkerBridgeFiles.Hash(JsonSerializer.SerializeToUtf8Bytes(o,WorkerBridgeFiles.Json)),"CaseWorkerEpochFence.v2");
    static void RequireReplyOwnership(WorkerV2Reply reply,WorkerV2Ownership expected){if(reply.Ownership!=expected)WorkerBridgeFiles.Fail("WORKER.BRIDGE.REPLY_PROCESS_CHANGED");}
    async Task<WorkerV2Reply> CommandAsync(ControlAttemptAddress a,WorkerV2LaunchPlan p,WorkerV2CommandKind kind,CancellationToken token)
    {
        store.RequireCurrent(owner);var op=Guid.NewGuid();var command=new WorkerV2Command(2,a.RunId,a.Generation,owner.ControllerId,owner.Epoch,op,kind,a.SubmittedRequestSha256,a.ResolvedCaseSha256,await WorkerBridgeFiles.CapabilityHashAsync(p.Invocation.CapabilityFile,token),CaptureCurrent());
        store.RequireCurrent(owner);await WorkerBridgeFiles.WriteImmutableAsync(Path.Combine(p.Invocation.ProtocolDirectory,"commands",op.ToString("N")+".json"),command,token);
        return await WaitReplyAsync(p,Path.Combine(p.Invocation.ProtocolDirectory,"replies",op.ToString("N")+".json"),op,a,token,kind==WorkerV2CommandKind.Shutdown);
    }
    async Task<WorkerV2Reply> WaitReplyAsync(WorkerV2LaunchPlan p,string path,Guid operation,ControlAttemptAddress a,CancellationToken token,bool allowExit=false)
    {
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(token);budget.CancelAfter(options.ReplyTimeout);
        while(!File.Exists(path)){store.RequireCurrent(owner);if(allowExit&&File.Exists(Path.Combine(p.Invocation.ProtocolDirectory,"worker-exit.json")))return await ReadExitAsync(a,p,budget.Token);await Task.Delay(10,budget.Token);}
        var reply=await WorkerBridgeFiles.ReadAsync<WorkerV2Reply>(path,budget.Token);
        if(reply.Version!=2||reply.RunId!=a.RunId||reply.Generation!=a.Generation||reply.OperationId!=operation||reply.ControllerId!=owner.ControllerId||reply.ControllerEpoch!=owner.Epoch)WorkerBridgeFiles.Fail("WORKER.BRIDGE.REPLY_FENCED");return reply;
    }
    async Task<WorkerV2Reply> ReadExitAsync(ControlAttemptAddress address,WorkerV2LaunchPlan plan,CancellationToken token)
    {
        var exit=await WorkerBridgeFiles.ReadAsync<WorkerV2Reply>(Path.Combine(plan.Invocation.ProtocolDirectory,"worker-exit.json"),token);
        if(exit.Version!=2||exit.RunId!=address.RunId||exit.Generation!=address.Generation||exit.ControllerId!=owner.ControllerId||exit.ControllerEpoch!=owner.Epoch||exit.Status is not("Joined" or "Unjoined"))WorkerBridgeFiles.Fail("WORKER.BRIDGE.EXIT_FENCED");return exit;
    }
    static ControlBusinessCut? Cut(WorkerV2Reply reply)
    {
        if(reply.FinalCut is null){if(reply.BusinessAdmissionEstablished)WorkerBridgeFiles.Fail("WORKER.BRIDGE.BUSINESS_CUT_MISSING");return null;}
        var cut=reply.FinalCut;if(cut.BusinessUtc.Offset!=TimeSpan.Zero||cut.FrameSequence<0||cut.LastSourceOrdinal<0||cut.Sources.Any(s=>string.IsNullOrWhiteSpace(s.SourceId)||s.Ordinal<0)||cut.Sources.Select(s=>s.SourceId).Distinct(StringComparer.Ordinal).Count()!=cut.Sources.Length)WorkerBridgeFiles.Fail("WORKER.BRIDGE.BUSINESS_CUT_INVALID");
        if(reply.BusinessAdmissionEstablished&&cut.LastFrameKind!="Final")WorkerBridgeFiles.Fail("WORKER.BRIDGE.CUT_NOT_FINAL_BOUNDARY");
        if(cut.LastSourceId is{} last&&!cut.Sources.Any(s=>s.SourceId==last&&s.Ordinal==cut.LastSourceOrdinal))WorkerBridgeFiles.Fail("WORKER.BRIDGE.SOURCE_WATERMARK_CHANGED");
        return new(cut.BusinessUtc,cut.LastSourceOrdinal,cut.FrameSequence,WorkerBridgeFiles.Hash(JsonSerializer.SerializeToUtf8Bytes(cut,WorkerBridgeFiles.Json)));
    }
    static string ReplyHash(WorkerV2Reply reply)=>WorkerBridgeFiles.Hash(JsonSerializer.SerializeToUtf8Bytes(reply,WorkerBridgeFiles.Json));
    static async Task<ControlPendingObligation[]> PendingAsync(WorkerV2LaunchPlan p,WorkerV2Reply reply,CancellationToken token)
    {
        var paths=reply.PendingOriginalEvidenceFiles??[];if(paths.Length>1024||paths.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=paths.Length)WorkerBridgeFiles.Fail("WORKER.BRIDGE.PENDING_BOUND");var pending=new List<ControlPendingObligation>();
        foreach(var original in paths){var path=WorkerBridgeFiles.Owned(p.Invocation.MutableDirectory,original);var bytes=await WorkerBridgeFiles.ReadAsync(path,token);var sha=WorkerBridgeFiles.Hash(bytes);pending.Add(new("OriginalFile:"+sha,"Emulator/OriginalUnknown",null,"Unknown",sha));}return pending.ToArray();
    }
    async Task JoinAsync(ControlAttemptAddress a,WorkerV2LaunchPlan p,WorkerV2Ownership ownership,CancellationToken token)
    {
        Process process;Child? owned;await launchGate.WaitAsync(token);try{children.TryGetValue(a.RunId,out owned);}finally{launchGate.Release();}
        if(owned is not null){var observed=owned.Identity.ProcessStartedUtcTicks==0?await CaptureStartedAsync(owned.Process,ownership.Worker.ExecutableSha256,token):owned.Identity;RequireSameProcess(observed,ownership.Worker);process=owned.Process;}
        else
        {
            try{process=Process.GetProcessById(ownership.Worker.ProcessId);}
            catch(ArgumentException){store.RequireCurrent(owner);return;/* A fresh authenticated Shutdown reply plus immutable exit proof is still required by the caller. */}
            if(process.HasExited){store.RequireCurrent(owner);process.Dispose();return;}
            RequireSameProcess(Capture(process,ownership.Worker.ExecutableSha256),ownership.Worker);
        }
        await process.WaitForExitAsync(token).WaitAsync(options.ExitTimeout,token);if(owned is not null)await Task.WhenAll(owned.Output,owned.Error).WaitAsync(options.ExitTimeout,token);store.RequireCurrent(owner);
    }
    static WorkerProcessIdentity Capture(Process process,string executableSha)
    {process.Refresh();var module=process.MainModule?.FileName;if(string.IsNullOrEmpty(module))throw new IOException("WORKER.BRIDGE.PROCESS_MODULE_NOT_OBSERVABLE");return new(process.Id,process.StartTime.ToUniversalTime().Ticks,Path.GetFullPath(module),executableSha);}
    async Task<WorkerProcessIdentity> CaptureStartedAsync(Process process,string sha,CancellationToken token)
    {
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(token);budget.CancelAfter(options.ReplyTimeout);
        while(true){try{return Capture(process,sha);}catch(IOException)when(!process.HasExited){await Task.Delay(10,budget.Token);}}
    }
    async Task WaitOwnershipAsync(WorkerV2LaunchPlan plan,CancellationToken token)
    {using var budget=CancellationTokenSource.CreateLinkedTokenSource(token);budget.CancelAfter(options.ReplyTimeout);while(!File.Exists(plan.Invocation.WorkerOwnershipPath)){store.RequireCurrent(owner);await Task.Delay(10,budget.Token);}}
    static WorkerProcessIdentity CaptureCurrent(){using var process=Process.GetCurrentProcess();var path=process.MainModule!.FileName;return Capture(process,WorkerBridgeFiles.Hash(File.ReadAllBytes(path)));}
    static void RequireSameProcess(WorkerProcessIdentity a,WorkerProcessIdentity b){if(a.ProcessId!=b.ProcessId||a.ProcessStartedUtcTicks!=b.ProcessStartedUtcTicks||a.ExecutableSha256!=b.ExecutableSha256||!string.Equals(a.ExecutablePath,b.ExecutablePath,StringComparison.OrdinalIgnoreCase))WorkerBridgeFiles.Fail("WORKER.BRIDGE.PROCESS_IDENTITY_CHANGED");}
    static void RequireLiveProcess(WorkerProcessIdentity expected){using var p=Process.GetProcessById(expected.ProcessId);if(p.HasExited)WorkerBridgeFiles.Fail("WORKER.BRIDGE.PROCESS_NOT_LIVE");RequireSameProcess(Capture(p,expected.ExecutableSha256),expected);}
    async Task ReplayAfterRunningAsync(ControlAttemptAddress a,WorkerV2LaunchPlan p)
    {
        try
        {
            using var budget=new CancellationTokenSource(options.ReplyTimeout);
            while(true)
            {
                store.RequireCurrent(owner);var current=store.Read().State.Deserialize<CaseControlState>(WorkerBridgeFiles.Json)?.Current;
                if(current is null||current.RunId!=a.RunId||current.Generation!=a.Generation||current.OwnerEpoch!=owner.Epoch||current.UserStopRequested||File.Exists(SealPath(p)))return;
                if(current.Phase==ControlPhase.Running)
                {
                    if(current.AdmissionClosed||current.SubmittedRequestSha256!=a.SubmittedRequestSha256||current.ResolvedCaseSha256!=a.ResolvedCaseSha256)return;
                    var op=WorkerV2OperationIds.Replay(p.Invocation.StartOperationId);var cmd=new WorkerV2Command(2,a.RunId,a.Generation,owner.ControllerId,owner.Epoch,op,WorkerV2CommandKind.Replay,a.SubmittedRequestSha256,a.ResolvedCaseSha256,await WorkerBridgeFiles.CapabilityHashAsync(p.Invocation.CapabilityFile,budget.Token),CaptureCurrent());
                    store.RequireCurrent(owner);RequireNotSealed(p);await WorkerBridgeFiles.WriteImmutableAsync(Path.Combine(p.Invocation.ProtocolDirectory,"commands",op.ToString("N")+".json"),cmd,budget.Token);return;
                }
                if(current.Phase is ControlPhase.Terminal or ControlPhase.Finalizing)return;await Task.Delay(10,budget.Token);
            }
        }
        catch{try{await WorkerBridgeFiles.WriteImmutableAsync(Path.Combine(p.Invocation.ProtocolDirectory,"replay-dispatch-unproven.json"),new{Version=2,a.RunId,a.Generation,Code="WORKER.BRIDGE.REPLAY_DISPATCH_UNPROVEN"},CancellationToken.None);}catch{/* Durable package/attempt evidence remains authoritative; never claim replay success. */}}
    }
    static async Task DrainAsync(StreamReader reader){var buffer=new char[4096];while(await reader.ReadAsync(buffer)>0){/* Bounded drain only: child output is never control evidence or a secret log. */}}
    public ValueTask DisposeAsync(){foreach(var child in children.Values)child.Process.Dispose();launchGate.Dispose();return ValueTask.CompletedTask;}
}
