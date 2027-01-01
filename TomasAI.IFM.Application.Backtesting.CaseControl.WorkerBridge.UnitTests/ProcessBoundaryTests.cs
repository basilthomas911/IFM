using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;

public sealed class ProcessBoundaryTests
{
    const string Hash="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    [Fact] public async Task Real_protocol_component_child_has_exact_identity_permanent_seal_and_physical_exit()
    {
        await using var f=new Fixture();var running=await f.Run();Assert.True(running.Phase==ControlPhase.Running,JsonSerializer.Serialize(running));Assert.NotNull(running.WorkerIdentity);Assert.Single(f.Bridge.Observations);
        await f.Controller.StopAsync(Mutation(running),"fixture");var terminal=(await f.Status()).Current!;Assert.Equal(ControlOutcome.Stopped,terminal.Outcome);Assert.Equal(ControlWorkerState.Joined,terminal.Worker);Assert.Equal(ControlReconciliation.NotRequired,terminal.Reconciliation);Assert.True(File.Exists(Path.Combine(f.Factory.Plan!.Invocation.ProtocolDirectory,"permanent-seal.json")));Assert.True(f.Bridge.Observations.Single().ProtocolQualificationOnly);
        Assert.False(Alive(running.WorkerIdentity!));Assert.False(WorkerBridgeFiles.Json is null);
    }
    [Fact] public async Task Production_default_rejects_protocol_only_package_before_process_creation()
    {
        await using var f=new Fixture(allowProtocol:false);var result=await f.Run();Assert.Equal(ControlOutcome.Failed,result.Outcome);Assert.Empty(f.Bridge.Observations);Assert.False(File.Exists(f.Factory.Plan!.Invocation.WorkerOwnershipPath));
    }
    [Theory][InlineData("ForeignReady")][InlineData("ChangedCut")][InlineData("Pending")]
    public async Task Foreign_readiness_changed_cut_or_unknown_original_cannot_become_passed(string mode)
    {
        await using var f=new Fixture(mode);var current=await f.Run();if(current.Phase!=ControlPhase.Terminal)await f.Controller.StopAsync(Mutation(current),"fixture");var terminal=(await f.Status()).Current!;Assert.NotEqual(ControlOutcome.Passed,terminal.Outcome);
        if(mode=="Pending"){Assert.Equal(ControlReconciliation.Incomplete,terminal.Reconciliation);Assert.NotEmpty(terminal.PendingObligations!);await Assert.ThrowsAsync<CaseControlException>(()=>f.Controller.ResetAsync(Mutation(terminal),"fixture"));}
        if(mode=="ChangedCut")Assert.Equal(ControlWorkerState.Unjoined,terminal.Worker);
        if(mode=="ForeignReady")Assert.Equal(ControlOutcome.Failed,terminal.Outcome);
    }
    [Fact] public async Task Same_attempt_takeover_authenticates_existing_process_and_never_launches_another()
    {
        await using var f=new Fixture();var running=await f.Run();f.Lease.Dispose();f.Lease=f.Store.AcquireOwner(Guid.NewGuid(),f.Store.Read().Epoch);
        await using var replacement=new ProcessCaseControlWorkerBoundary(f.Store,f.Lease,f.Factory,new(TimeSpan.FromSeconds(4),TimeSpan.FromSeconds(4),true));var controller=f.ControllerWith(replacement);
        await controller.RecoverAsync(Mutation(running),"fixture");var final=(await controller.ReadStatusAsync("fixture")).Current!;Assert.Equal(ControlOutcome.Failed,final.Outcome);Assert.Equal(ControlWorkerState.Joined,final.Worker);Assert.Equal(running.RunId,final.RunId);Assert.Equal(running.Generation,final.Generation);Assert.Equal(running.WorkerIdentity,final.WorkerIdentity);Assert.Equal(1,f.Factory.Prepares);Assert.Empty(replacement.Observations);Assert.False(Alive(running.WorkerIdentity!));
    }
    [Fact] public async Task Actual_RunHostV2_entry_named_wire_protocol_only_shutdown_is_physically_joined_without_application_start()
    {
        await using var f=new Fixture("ActualKernel");var running=await f.Run();Assert.True(running.Phase==ControlPhase.Running,JsonSerializer.Serialize(running));var plan=f.Factory.Plan!;
        Assert.Equal("TomasAI.IFM.Application.Backtesting.RunHostV2.dll",Path.GetFileName(plan.Assembly.Path));var ready=await WorkerBridgeFiles.ReadAsync<WorkerV2Reply>(Path.Combine(plan.Invocation.ProtocolDirectory,"startup-ready.json"),default);
        Assert.Equal("ProtocolReady",ready.Status);Assert.False(ready.NormalApplicationStarted);Assert.False(ready.NormalApplicationJoined);Assert.False(ready.BusinessAdmissionEstablished);
        await f.Controller.StopAsync(Mutation(running),"fixture");var terminal=(await f.Status()).Current!;Assert.True(terminal.Worker==ControlWorkerState.Joined,JsonSerializer.Serialize(terminal));Assert.False(Alive(running.WorkerIdentity!));
        var exit=await WorkerBridgeFiles.ReadAsync<WorkerV2Reply>(Path.Combine(plan.Invocation.ProtocolDirectory,"worker-exit.json"),default);Assert.Equal("Joined",exit.Status);Assert.False(exit.NormalApplicationStarted);Assert.False(exit.NormalApplicationJoined);Assert.False(exit.FinancialReconciled);
        var evidenceRoot=Path.Combine(Factory.RepositoryRoot(),".artifacts","w13","evidence");var selected=Environment.GetEnvironmentVariable("IFM_W13_QUALIFICATION_EVIDENCE_PATH");var evidencePath=selected??Path.Combine(evidenceRoot,"w13-bridge-genuine-entry-"+running.RunId.ToString("N")+".json");WorkerBridgeFiles.Owned(evidenceRoot,evidencePath);
        await WorkerBridgeFiles.WriteImmutableAsync(evidencePath,new{Version=1,Scope="SameBinaryProtocolQualificationOnly",WorkerAssembly=plan.Assembly,Executable=plan.Executable,Worker=exit.Ownership.Worker,running.RunId,running.Generation,Handshake=true,PermanentlySealed=true,PhysicalProcessJoined=true,NormalApplicationStarted=false,NormalApplicationJoined=false,NativeReplayStarted=false,FinancialLifecycleExecuted=false,TradingAuthorized=false,ReadinessSha256=WorkerBridgeFiles.Hash(await File.ReadAllBytesAsync(Path.Combine(plan.Invocation.ProtocolDirectory,"startup-ready.json"))),ExitSha256=WorkerBridgeFiles.Hash(await File.ReadAllBytesAsync(Path.Combine(plan.Invocation.ProtocolDirectory,"worker-exit.json")))},default);
    }
    [Fact] public async Task Already_exited_exact_worker_is_recovered_from_originals_without_relaunch_or_old_evidence_rewrite()
    {
        await using var f=new Fixture("ExitAfterReady");var running=await f.Run();Assert.Equal(ControlPhase.Running,running.Phase);var plan=f.Factory.Plan!;
        using(var process=Process.GetProcessById(running.WorkerIdentity!.ProcessId))
        {Assert.Equal(running.WorkerIdentity.ProcessStartedAtUtc.UtcTicks,process.StartTime.ToUniversalTime().Ticks);await File.WriteAllTextAsync(Path.Combine(plan.Invocation.ProtocolDirectory,"fixture-exit-request.json"),"{}");await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));}
        var exitPath=Path.Combine(plan.Invocation.ProtocolDirectory,"worker-exit.json");var original=await File.ReadAllBytesAsync(exitPath);f.Lease.Dispose();f.Lease=f.Store.AcquireOwner(Guid.NewGuid(),f.Store.Read().Epoch);
        await using var replacement=new ProcessCaseControlWorkerBoundary(f.Store,f.Lease,f.Factory,new(TimeSpan.FromSeconds(3),TimeSpan.FromSeconds(3),true));var controller=f.ControllerWith(replacement);await controller.RecoverAsync(Mutation(running),"fixture");
        var final=(await controller.ReadStatusAsync("fixture")).Current!;Assert.True(final.Worker==ControlWorkerState.Joined,JsonSerializer.Serialize(final));Assert.Equal(ControlOutcome.Failed,final.Outcome);Assert.Equal(running.RunId,final.RunId);Assert.Equal(1,f.Factory.Prepares);Assert.Empty(replacement.Observations);Assert.Equal(original,await File.ReadAllBytesAsync(exitPath));
        var witness=await WorkerBridgeFiles.ReadAsync<WorkerExitedRecoveryWitness>(Path.Combine(plan.Invocation.ProtocolDirectory,"recovery","observed-exit-"+f.Lease.Epoch+".json"),default);Assert.Equal(f.Lease.Epoch,witness.ControllerEpoch);Assert.Equal(running.WorkerIdentity.ProcessId,witness.Worker.ProcessId);
    }
    [Fact] public async Task Mixed_package_marker_is_rejected_before_launch()
    {
        await using var f=new Fixture("MixedPackage");var final=await f.Run();Assert.Equal(ControlOutcome.Failed,final.Outcome);Assert.Empty(f.Bridge.Observations);Assert.False(File.Exists(f.Factory.Plan!.Invocation.WorkerOwnershipPath));
    }
    [Fact] public async Task Absent_normal_completion_poll_is_readonly_and_creates_no_commands()
    {
        await using var f=new Fixture();var running=await f.Run();Assert.Equal(ControlPhase.Running,running.Phase);var address=new ControlAttemptAddress(running.RunId,running.Generation,running.SubmittedRequestSha256,running.ResolvedCaseSha256,running.OwnerEpoch);
        for(var i=0;i<10;i++)Assert.Null(await f.Bridge.ReadNormalCompletionIfPresentAsync(address));
        Assert.False(Directory.Exists(Path.Combine(f.Factory.Plan!.Invocation.ProtocolDirectory,"commands")));await f.Controller.StopAsync(Mutation(running),"fixture");
    }
    [Fact] public async Task Dead_owned_child_without_normal_result_is_failure_not_endless_running_or_EOF()
    {
        await using var f=new Fixture();var running=await f.Run();Assert.Equal(ControlPhase.Running,running.Phase);using(var child=Process.GetProcessById(running.WorkerIdentity!.ProcessId)){Assert.Equal(running.WorkerIdentity.ProcessStartedAtUtc.UtcTicks,child.StartTime.ToUniversalTime().Ticks);child.Kill(true);await child.WaitForExitAsync();}
        var failure=await Assert.ThrowsAsync<CaseControlException>(()=>f.Bridge.ReadNormalCompletionIfPresentAsync(new(running.RunId,running.Generation,running.SubmittedRequestSha256,running.ResolvedCaseSha256,running.OwnerEpoch)));Assert.Equal("WORKER.BRIDGE.NORMAL_RESULT_MISSING_AFTER_EXIT",failure.Code);Assert.False(Directory.Exists(Path.Combine(f.Factory.Plan!.Invocation.ProtocolDirectory,"commands")));
    }
    [Fact] public async Task Protocol_component_cannot_forge_normal_application_completion()
    {
        await using var f=new Fixture();var running=await f.Run();var plan=f.Factory.Plan!;var ready=await WorkerBridgeFiles.ReadAsync<WorkerV2Reply>(Path.Combine(plan.Invocation.ProtocolDirectory,"startup-ready.json"),default);
        await WorkerBridgeFiles.WriteImmutableAsync(Path.Combine(plan.Invocation.ProtocolDirectory,"normal-result.json"),ready with{Status="Completed",Code="WORKER.V2.NORMAL_COMPLETED",NormalApplicationStarted=true,NormalApplicationJoined=true},default);
        await Assert.ThrowsAsync<CaseControlException>(()=>f.Bridge.ReadNormalCompletionIfPresentAsync(new(running.RunId,running.Generation,running.SubmittedRequestSha256,running.ResolvedCaseSha256,running.OwnerEpoch)));await f.Controller.StopAsync(Mutation(running),"fixture");
    }
    [Theory][InlineData("foreign")][InlineData("missingCut")]
    public async Task Normal_completion_contract_fixture_rejects_foreign_identity_or_missing_admitted_cut(string fault)
    {
        await using var f=new Fixture();var running=await f.Run();var p=f.Factory.Plan!;var ready=await WorkerBridgeFiles.ReadAsync<WorkerV2Reply>(Path.Combine(p.Invocation.ProtocolDirectory,"startup-ready.json"),default);
        // Pure contract fixture: no ordinary application is launched or qualified.
        var value=ready with{Status="Completed",Code="WORKER.V2.NORMAL_COMPLETED",NormalApplicationStarted=true,NormalApplicationJoined=true,AdmissionClosed=true,BusinessAdmissionEstablished=true};
        if(fault=="foreign")value=value with{RunId=Guid.NewGuid()};
        Assert.Throws<CaseControlException>(()=>ProcessCaseControlWorkerBoundary.ValidateNormalCompletionReply(value,p.Invocation,p.Invocation.ControllerId,p.Invocation.ControllerEpoch));
        Assert.False(Directory.Exists(Path.Combine(p.Invocation.ProtocolDirectory,"commands")));await f.Controller.StopAsync(Mutation(running),"fixture");
    }
    [Fact] public async Task Normal_readiness_original_contract_requires_actual_pinned_evidence_bytes()
    {
        await using var f=new Fixture();var running=await f.Run();var p=f.Factory.Plan!;var ownership=await WorkerBridgeFiles.ReadAsync<WorkerV2Ownership>(p.Invocation.WorkerOwnershipPath,default);var rawReady=await WorkerBridgeFiles.ReadAsync<WorkerV2Reply>(Path.Combine(p.Invocation.ProtocolDirectory,"startup-ready.json"),default);
        // Synthetic normal receipt contract fixture only; the real child remains explicitly protocol-only.
        var evidencePath=Path.Combine(p.Invocation.MutableDirectory,"normal-evidence-fixture.json");var evidence=JsonSerializer.SerializeToUtf8Bytes(new{SyntheticContractFixture=true,NormalApplicationExecuted=false});await File.WriteAllBytesAsync(evidencePath,evidence);var sha=WorkerBridgeFiles.Hash(evidence);
        var receiptPath=Path.Combine(p.Invocation.MutableDirectory,"normal-ready-fixture.json");await File.WriteAllBytesAsync(receiptPath,JsonSerializer.SerializeToUtf8Bytes(new{Version=1,RunId=running.RunId,running.Generation,RequestSha256=Hash,TargetRegistrySha256=p.Invocation.TargetManifest.Sha256,Worker=new{ownership.Worker.ProcessId,StartedUtcTicks=ownership.Worker.ProcessStartedUtcTicks,ownership.Worker.ExecutablePath},ApplicationState="Running",FeedsAndSeedsReady=true,CapitalReady=true,ReplayAdmissionClosed=true,EvidencePath=evidencePath,EvidenceSha256=sha}));
        var normalPath=Path.Combine(p.Invocation.MutableDirectory,"normal-input-contract-fixture.json");var bytes=JsonSerializer.SerializeToUtf8Bytes(new{ReadinessReceiptPath=receiptPath,Run=new{RequestSha256=Hash,TargetRegistrySha256=p.Invocation.TargetManifest.Sha256}});await File.WriteAllBytesAsync(normalPath,bytes);
        var contract=p with{Invocation=p.Invocation with{NormalInvocation=new(normalPath,bytes.Length,WorkerBridgeFiles.Hash(bytes))}};
        await ProcessCaseControlWorkerBoundary.VerifyNormalReadinessAsync(contract,ownership,rawReady with{ReadinessEvidenceSha256=sha},default);
        await File.WriteAllTextAsync(evidencePath,"{\"Changed\":true}");await Assert.ThrowsAsync<CaseControlException>(()=>ProcessCaseControlWorkerBoundary.VerifyNormalReadinessAsync(contract,ownership,rawReady with{ReadinessEvidenceSha256=sha},default));
        await f.Controller.StopAsync(Mutation(running),"fixture");
    }
    [Fact] public async Task Changed_package_bytes_are_not_accepted_by_full_pin_verification()
    {
        var root=Path.Combine(Path.GetTempPath(),"ifm-w13-pin-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);var path=Path.Combine(root,"package.json");try{await File.WriteAllTextAsync(path,"{}");await Assert.ThrowsAsync<CaseControlException>(()=>WorkerBridgeFiles.VerifyPinAsync(new(path,2,new string('f',64)),default));}finally{File.Delete(path);Directory.Delete(root);}
    }
    [Theory][InlineData("flat")][InlineData("position")][InlineData("order")][InlineData("pending")][InlineData("subscriptions")][InlineData("foreign")]
    public async Task Financial_contract_fixture_distinguishes_consistency_from_flatness_and_obligations(string mode)
    {
        await using var f=new Fixture();await f.Controller.StartAsync(new(Guid.NewGuid(),0,new(){["caseSha256"]=Hash}),"fixture");var current=(await f.Status()).Current!;
        var plan=await f.Factory.PrepareAsync(new(current.RunId,current.Generation,current.SubmittedRequestSha256,current.ResolvedCaseSha256,current.OwnerEpoch),new(),default);var v=plan.Invocation;
        var financial=JsonSerializer.SerializeToElement(new{Reconciled=true,FinancialRevision=1,OpenPositions=0,HeldCapacityRows=0,WorkingCapacityRows=0,PositionCapacityRows=0,Differences=Array.Empty<string>()});
        var checkpoint=JsonSerializer.SerializeToElement(new{AccountAlias="synthetic-financial-contract-fixture",Positions=mode=="position"?new[]{new{SignedQuantity=1}}:[],Orders=mode=="order"?new[]{new{Filled=false,Cancelled=false}}:[],PendingReplayOperations=mode=="pending"?new[]{new{OperationId="synthetic-contract-only"}}:[]});
        var proof=new WorkerV2FinancialAtCut(2,mode=="foreign"?Guid.NewGuid():v.RunId,v.Generation,v.SubmittedRequestSha256,v.ResolvedCaseSha256,null,financial,checkpoint,true,mode!="subscriptions",true,false,mode=="pending"?1:0,true);
        var bytes=JsonSerializer.SerializeToUtf8Bytes(proof);var ownership=new WorkerV2Ownership(2,v.RunId,v.Generation,v.WorkerToken,v.SubmittedRequestSha256,v.ResolvedCaseSha256,v.Controller,v.WorkerAssembly.Sha256,Hash,v.TargetManifest.Sha256,v.GenerationMetadata.Sha256,v.ControllerId,v.ControllerEpoch);
        var reply=new WorkerV2Reply(2,v.RunId,v.Generation,v.StartOperationId,v.ControllerId,v.ControllerEpoch,"Joined","SYNTHETIC_CONTRACT",ownership,true,null,false,FinancialEvidenceSha256:WorkerBridgeFiles.Hash(bytes),FinancialReconciled:true);
        if(mode=="foreign"){Assert.Throws<CaseControlException>(()=>WorkerFinancialCutFacts.Read(bytes,v,reply));return;}
        var facts=WorkerFinancialCutFacts.Read(bytes,v,reply);Assert.Equal(mode is "position" or "order",facts.UnexpectedExposure);Assert.Equal(mode=="pending"?1:0,facts.PendingOperations);Assert.Equal(mode!="subscriptions",facts.Reconciled);
        Assert.Empty(f.Bridge.Observations); // No process, application, order or financial database was used by this fixture.
    }
    static MutateControlRequest Mutation(ControlAttempt a)=>new(Guid.NewGuid(),a.RunId,a.Generation,a.Revision);
    static bool Alive(ControlledWorkerIdentity x){try{using var p=Process.GetProcessById(x.ProcessId);return !p.HasExited&&p.StartTime.ToUniversalTime().Ticks==x.ProcessStartedAtUtc.UtcTicks;}catch(ArgumentException){return false;}}
    sealed class Fixture:IAsyncDisposable
    {
        public string Root{get;}=Path.Combine(Path.GetTempPath(),"ifm-w13-bridge-"+Guid.NewGuid().ToString("N"));public VersionedControlStore Store{get;}public ControlStoreOwnerLease Lease{get;set;}public Factory Factory{get;}public ProcessCaseControlWorkerBoundary Bridge{get;}public CaseController Controller{get;}
        public Fixture(string mode="Normal",bool allowProtocol=true)
        {
            Directory.CreateDirectory(Root);var inventory=LegacyControlInventory.Parse(JsonSerializer.SerializeToUtf8Bytes(new{schema="IFM.Backtesting.LegacyControlInventory.v1",version=1,scope="private protocol component fixture only",coverage="Complete",exportRevision="fixture",sourceSchemaSha256=Hash,sourceSnapshotSha256=Hash,writerAdmissionClosed=true,operations=Array.Empty<object>()}));
            Store=VersionedControlStore.Open(Path.Combine(Root,"control"),inventory);Lease=Store.AcquireOwner(Guid.NewGuid(),0);Factory=new(this,inventory,mode);Bridge=new(Store,Lease,Factory,new(TimeSpan.FromSeconds(4),TimeSpan.FromSeconds(4),allowProtocol));Controller=ControllerWith(Bridge);
        }
        public CaseController ControllerWith(ICaseControlWorkerBoundary bridge)=>new(Store,Lease,new Preflight(),bridge,new Allow(),new(TimeSpan.FromSeconds(8),TimeSpan.FromSeconds(8)));
        public Task<CaseControlState> Status()=>Controller.ReadStatusAsync("fixture");
        public async Task<ControlAttempt> Run(){await Controller.StartAsync(new(Guid.NewGuid(),0,new(){["caseSha256"]=Hash}),"fixture");var a=(await Status()).Current!;await Controller.AdvanceAsync(a.RunId,a.Generation,a.Revision,"fixture");return (await Status()).Current!;}
        public async ValueTask DisposeAsync()
        {
            if(Factory.Plan is{} plan&&File.Exists(plan.Invocation.WorkerOwnershipPath))
            {
                var ownership=await WorkerBridgeFiles.ReadAsync<WorkerV2Ownership>(plan.Invocation.WorkerOwnershipPath,default);
                try{using var p=Process.GetProcessById(ownership.Worker.ProcessId);if(!p.HasExited&&p.StartTime.ToUniversalTime().Ticks==ownership.Worker.ProcessStartedUtcTicks){p.Kill(true);await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));}}catch(ArgumentException){}
            }
            await Bridge.DisposeAsync();Lease.Dispose();var absolute=Path.GetFullPath(Root);if(!absolute.StartsWith(Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(absolute).StartsWith("ifm-w13-bridge-",StringComparison.Ordinal))throw new InvalidOperationException("Unsafe fixture cleanup");Directory.Delete(absolute,true);
        }
    }
    sealed class Factory(Fixture fixture,LegacyControlInventory inventory,string mode):IWorkerV2LaunchFactory
    {
        public WorkerV2LaunchPlan? Plan;public int Prepares;
        static WorkerPinnedFile Pin(string path){var bytes=File.ReadAllBytes(path);return new(Path.GetFullPath(path),bytes.Length,WorkerBridgeFiles.Hash(bytes));}
        public async Task<WorkerV2LaunchPlan> PrepareAsync(ControlAttemptAddress a,JsonObject input,CancellationToken token)
        {
            Prepares++;var mutable=Path.Combine(fixture.Root,"runs",a.RunId.ToString("N"));var protocol=Path.Combine(mutable,"protocol");Directory.CreateDirectory(protocol);
            string Write(string name,object value){var path=Path.Combine(mutable,name);File.WriteAllBytes(path,JsonSerializer.SerializeToUtf8Bytes(value,WorkerBridgeFiles.Json));return path;}
            var normal=Pin(Write("normal.json",new{Mode=mode,ProtocolFixtureOnly=true}));var source=Pin(Write("source.json",new{Fixture=true}));var preset=Pin(Write("preset.json",new{Fixture=true}));var target=Pin(Write("target.json",new{Fixture=true}));var generation=Pin(Write("generation.json",new{Fixture=true}));
            var cap=Path.Combine(protocol,"capability");WorkerBridgeFiles.CreatePrivateCapability(cap);
            var assembly=Pin(mode=="ActualKernel"?ActualKernelAssembly():Path.Combine(AppContext.BaseDirectory,"ProtocolFixture","WorkerBridge.ProtocolFixture.dll"));var executable=Pin(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"dotnet","dotnet.exe"));
            var package=Pin(Write("package.json",new{Version=mode=="MixedPackage"?1:2,ProtocolVersion="CaseWorkerEpochFence.v2",WorkerAssemblySha256=assembly.Sha256,ExecutionMode="ProtocolQualificationOnly"}));
            using var self=Process.GetCurrentProcess();var path=self.MainModule!.FileName;var controller=new WorkerProcessIdentity(self.Id,self.StartTime.ToUniversalTime().Ticks,path,Pin(path).Sha256);
            var current=fixture.Store.Read().State.Deserialize<CaseControlState>(WorkerBridgeFiles.Json)!.Current!;
            var invocation=new WorkerV2Invocation(2,a.RunId,a.Generation,fixture.Lease.ControllerId,fixture.Lease.Epoch,Guid.NewGuid(),current.StartOperationId,a.SubmittedRequestSha256,a.ResolvedCaseSha256,Path.Combine(fixture.Root,"control"),inventory.Sha256,inventory.AdmissionPolicySha256,controller,normal,assembly,source,preset,target,generation,mutable,protocol,cap,Path.Combine(protocol,"worker-ownership.json"),ExecutionMode:WorkerV2ExecutionMode.ProtocolQualificationOnly);
            Plan=new(2,invocation,Path.Combine(protocol,"invocation.json"),executable,assembly,package);await Task.CompletedTask;return Plan;
        }
        public Task<WorkerV2LaunchPlan> ResolveAsync(ControlAttemptAddress a,CancellationToken token)=>Task.FromResult(Plan??throw new InvalidOperationException("No retained fixture plan"));
        public Task ResetOwnedAsync(ControlAttemptAddress a,CancellationToken token)=>throw new InvalidOperationException("Fixture never resets financial state");
        static string ActualKernelAssembly()
        {
            var selected=Environment.GetEnvironmentVariable("IFM_W13_QUALIFICATION_WORKER_ASSEMBLY");
            if(selected is not null){if(!Path.IsPathFullyQualified(selected)||Path.GetFileName(selected)!="TomasAI.IFM.Application.Backtesting.RunHostV2.dll")throw new InvalidOperationException("Explicit test-only RunHostV2 assembly selection required");return selected;}
            return Path.Combine(RepositoryRoot(),".artifacts","w13","overlay","TomasAI.IFM.Application.Backtesting.RunHostV2","net11.0","TomasAI.IFM.Application.Backtesting.RunHostV2.dll");
        }
        public static string RepositoryRoot(){for(var directory=new DirectoryInfo(AppContext.BaseDirectory);directory is not null;directory=directory.Parent)if(Directory.Exists(Path.Combine(directory.FullName,"TomasAI.IFM.Application.Backtesting.RunHostV2")))return directory.FullName;throw new InvalidOperationException("Explicit isolated candidate root required");}
    }
    sealed class Preflight:ICaseControlPreflight{public Task<QualifiedControlCase> VerifyAsync(JsonObject input,CancellationToken token)=>Task.FromResult(new QualifiedControlCase(Hash,Hash,DateTimeOffset.Parse("2026-11-04T14:25:00Z"),DateTimeOffset.Parse("2026-11-04T14:38:00Z")));}
    sealed class Allow:ICaseControlAuthorization{public ValueTask AuthorizeAsync(string capability,ControlPermission permission,CancellationToken token)=>capability=="fixture"?ValueTask.CompletedTask:ValueTask.FromException(new UnauthorizedAccessException());}
}
