using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.CaseControl.Hosting;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;

public sealed class NormalLaunchSelectionTests
{
    [Fact] public async Task Unprepared_stop_layout_is_stable_readonly_and_has_no_startable_input_pins()
    {
        using var f=new Fixture();var one=await f.Factory.ResolveAsync(f.Address,default);var two=await f.Factory.ResolveAsync(f.Address,default);
        Assert.Equal(one,two);Assert.Equal(WorkerV2ExecutionMode.NormalApplication,one.Invocation.ExecutionMode);
        Assert.Equal(0,one.Invocation.NormalInvocation.Bytes);Assert.False(Directory.Exists(f.Runtime));Assert.False(Directory.Exists(f.Plans));
        Assert.False(File.Exists(one.Invocation.CapabilityFile));
    }
    [Fact] public async Task Missing_actual_preparation_fails_before_capability_or_resource_creation()
    {
        using var f=new Fixture();var error=await Assert.ThrowsAsync<CaseControlException>(()=>f.Factory.PrepareAsync(f.Address,f.Attempt.SubmittedInputs,default));
        Assert.Equal("WORKER.PREPARATION.W04_OWNED_RESOURCES_REQUIRED",error.Code);Assert.False(Directory.Exists(f.Runtime));
    }
    [Fact] public async Task Foreign_attempt_plan_is_rejected_without_reading_or_mutating_its_resource_paths()
    {
        using var f=new Fixture();var plan=await f.Factory.ResolveAsync(f.Address,default);Directory.CreateDirectory(f.Plans);
        var foreign=plan with{Invocation=plan.Invocation with{RunId=Guid.NewGuid()}};
        await File.WriteAllBytesAsync(f.PreparedPath,JsonSerializer.SerializeToUtf8Bytes(foreign,WorkerBridgeFiles.Json));
        var error=await Assert.ThrowsAsync<CaseControlException>(()=>f.Factory.PrepareAsync(f.Address,f.Attempt.SubmittedInputs,default));
        Assert.Equal("WORKER.PREPARATION.PACKAGE_OR_ATTEMPT_MISMATCH",error.Code);Assert.False(Directory.Exists(f.Runtime));
    }
    [Fact] public async Task Existing_permanent_seal_rejects_late_preparation_before_backend_plan_read()
    {
        using var f=new Fixture();var plan=await f.Factory.ResolveAsync(f.Address,default);Directory.CreateDirectory(plan.Invocation.ProtocolDirectory);
        await File.WriteAllTextAsync(Path.Combine(plan.Invocation.ProtocolDirectory,"permanent-seal.json"),"{}");
        var error=await Assert.ThrowsAsync<CaseControlException>(()=>f.Factory.PrepareAsync(f.Address,f.Attempt.SubmittedInputs,default));
        Assert.Equal("WORKER.BRIDGE.PERMANENTLY_SEALED",error.Code);Assert.False(Directory.Exists(f.Plans));
    }
    sealed class Fixture:IDisposable
    {
        readonly string root=Path.Combine(Path.GetTempPath(),"ifm-w13-selection-"+Guid.NewGuid().ToString("N"));readonly ControlStoreOwnerLease lease;
        public string Runtime=>Path.Combine(root,"runtime");public string Plans=>Path.Combine(root,"prepared-plans");
        public string PreparedPath=>Path.Combine(Plans,Attempt.RunId.ToString("N")+"-1.json");
        public ControlAttempt Attempt{get;}public ControlAttemptAddress Address{get;}public RetainedNormalWorkerLaunchFactory Factory{get;}
        public Fixture()
        {
            var h=new string('a',64);var inventory=LegacyControlInventory.Parse(JsonSerializer.SerializeToUtf8Bytes(new{schema="IFM.Backtesting.LegacyControlInventory.v1",version=1,scope="isolated normal selection component fixture",coverage="Complete",exportRevision="FixtureOnly",sourceSchemaSha256=h,sourceSnapshotSha256=h,writerAdmissionClosed=true,operations=Array.Empty<object>()}));
            var control=Path.Combine(root,"control");var store=VersionedControlStore.Open(control,inventory);lease=store.AcquireOwner(Guid.NewGuid(),0);
            Attempt=new(Guid.NewGuid(),1,Guid.NewGuid(),h,h,h,1,lease.Epoch,ControlPhase.Preparing,ControlOutcome.None,ControlReconciliation.NotRequired,ControlWorkerState.NotCreated,ControlEvidenceState.Pending,DateTimeOffset.UtcNow,DateTimeOffset.UtcNow,DateTimeOffset.UtcNow.AddMinutes(1),new JsonObject{["schemaVersion"]=2,["caseSha256"]=h});
            Address=new(Attempt.RunId,1,h,h,lease.Epoch);
            var state=new CaseControlState(LastGeneration:1,Current:Attempt,Effects:[new(Guid.NewGuid(),Attempt.RunId,1,lease.Epoch,"Prepare","Pending",DateTimeOffset.UtcNow)]);
            store.Commit(lease,store.Read().Revision,JsonSerializer.SerializeToNode(state,WorkerBridgeFiles.Json)!.AsObject());
            WorkerPinnedFile Pin(string name)=>new(Path.Combine(root,name),1,h);
            Factory=new(store,lease,control,new(2,Runtime,new string('b',32),Plans,Pin("dotnet.exe"),Pin("normal.dll"),Pin("package.json"),inventory.AdmissionPolicySha256));
        }
        public void Dispose()
        {
            lease.Dispose();var target=Path.GetFullPath(root);
            if(!target.StartsWith(Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(target).StartsWith("ifm-w13-selection-",StringComparison.Ordinal))throw new InvalidOperationException("Unsafe fixture cleanup");
            Directory.Delete(target,true);
        }
    }
}
