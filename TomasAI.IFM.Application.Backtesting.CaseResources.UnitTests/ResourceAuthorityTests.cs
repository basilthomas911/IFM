using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using TomasAI.IFM.Application.Backtesting.CaseResources;

public sealed class ResourceAuthorityTests
{
    const string H="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    [Fact] public async Task Exact_pending_prepare_reserves_only_new_namespace_outside_mutable_state()
    {
        using var f=new Fixture();var claim=await f.Reservations.ClaimFreshAsync(f.Plan);
        Assert.Equal("NotSelected.FileReplay",claim.ScyllaSelection);Assert.Equal(f.Plan.Bindings.Validate().PostgresDatabase,claim.PostgresDatabase);
        Assert.False(Directory.Exists(claim.MutableDirectory));Assert.Equal(claim,await f.Reservations.ClaimFreshAsync(f.Plan));
        Assert.Single(Directory.GetFiles(f.Profile.ReservationRoot));
    }
    [Fact] public async Task Existing_mutable_state_is_never_adopted_even_without_a_reservation()
    {
        using var f=new Fixture();Directory.CreateDirectory(f.Plan.Bindings.Validate().MutableDirectory);
        var error=await Assert.ThrowsAsync<CaseControlException>(()=>f.Reservations.ClaimFreshAsync(f.Plan));Assert.Equal("RESOURCE.CLAIM.EXISTING_MUTABLE_STATE",error.Code);
        Assert.False(Directory.Exists(f.Profile.ReservationRoot));
    }
    [Fact] public async Task A_different_prepare_intent_cannot_reuse_an_existing_namespace_claim()
    {
        using var f=new Fixture();_=await f.Reservations.ClaimFreshAsync(f.Plan);f.Change(s=>s with{Effects=[new(Guid.NewGuid(),f.Plan.Attempt.RunId,1,f.Lease.Epoch,"Prepare","Pending",DateTimeOffset.UtcNow)]});
        var error=await Assert.ThrowsAsync<CaseControlException>(()=>f.Reservations.ClaimFreshAsync(f.Plan));Assert.Equal("RESOURCE.CLAIM.NAMESPACE_ALREADY_RESERVED",error.Code);
    }
    [Theory][InlineData("StateRoot")][InlineData("Instance")][InlineData("Endpoint")]
    public void Undeclared_environment_binding_is_rejected_before_any_allocation(string field)
    {
        using var f=new Fixture();var b=field switch{"StateRoot"=>f.Plan.Bindings with{StateRoot=Path.Combine(f.Root,"other")},"Instance"=>f.Plan.Bindings with{InfrastructureInstance=new string('c',32)},_=>f.Plan.Bindings with{PostgresPort=5432}};
        Assert.ThrowsAny<Exception>(()=>f.Authority.Require(f.Plan with{Bindings=b},"Prepare"));Assert.False(Directory.Exists(f.Profile.ReservationRoot));
    }
    [Fact] public async Task Stop_while_substep_is_awaited_prevents_following_physical_effect()
    {
        using var f=new Fixture();_=await f.Reservations.ClaimFreshAsync(f.Plan);var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var effects=0;
        var task=f.Reservations.ObserveOwnedStepAsync(f.Plan,"Prepare",async(fence,token)=>{entered.TrySetResult();await release.Task;fence();effects++;return 1;});
        await entered.Task;f.Change(s=>s with{Current=s.Current! with{UserStopRequested=true}});release.TrySetResult();await Assert.ThrowsAsync<CaseControlException>(()=>task);Assert.Equal(0,effects);
    }
    [Fact] public async Task Late_physical_receipt_cannot_be_reported_as_prepared_after_owner_takeover()
    {
        using var f=new Fixture();_=await f.Reservations.ClaimFreshAsync(f.Plan);var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var task=f.Reservations.ObserveOwnedStepAsync(f.Plan,"Prepare",async(_,_)=>{entered.TrySetResult();await release.Task;return "BackendOriginalReceiptAlreadyRetained";});
        await entered.Task;f.Lease.Dispose();using var replacement=f.Store.AcquireOwner(Guid.NewGuid(),f.Store.Read().Epoch);release.TrySetResult();
        await Assert.ThrowsAsync<ControlStoreException>(()=>task);
    }
    [Fact] public async Task A_resource_callback_cannot_run_without_prior_namespace_reservation()
    {
        using var f=new Fixture();var called=0;
        var error=await Assert.ThrowsAsync<CaseControlException>(()=>f.Reservations.ObserveOwnedStepAsync(f.Plan,"Prepare",(_,_)=>{called++;return Task.FromResult(1);}));
        Assert.Equal("RESOURCE.CLAIM.REQUIRED",error.Code);Assert.Equal(0,called);
    }
    [Fact] public void Reservations_under_any_mutable_run_are_rejected_by_backend_profile()
    {
        using var f=new Fixture();var profile=f.Profile with{ReservationRoot=Path.Combine(f.Profile.StateRoot,"runs","unrelated","claims")};
        Assert.Equal("RESOURCE.PROFILE.RESERVATIONS_NOT_DURABLE",Assert.Throws<CaseControlException>(()=>profile.Require(f.Plan.Bindings)).Code);
    }
    [Fact] public void Retirement_requires_positive_financial_and_material_closure_even_with_reset_intent()
    {
        using var f=new Fixture();var op=Guid.NewGuid();f.Change(s=>s with{Current=s.Current! with{Phase=ControlPhase.Terminal,Worker=ControlWorkerState.Joined,Reconciliation=ControlReconciliation.Incomplete,Evidence=ControlEvidenceState.Complete,AdmissionClosed=true},ActiveReset=new(f.Plan.Attempt.RunId,1,f.Lease.Epoch,op),Effects=[new(Guid.NewGuid(),f.Plan.Attempt.RunId,1,f.Lease.Epoch,"ResetFresh","Pending",DateTimeOffset.UtcNow)]});
        var plan=f.Plan with{Attempt=f.Plan.Attempt with{EffectOperationId=op}};
        Assert.Equal("RESOURCE.RETIRE.CLOSURE_REQUIRED",Assert.Throws<CaseControlException>(()=>f.Authority.Require(plan,"ResetFresh")).Code);
    }
    [Theory][InlineData(false)][InlineData(true)]
    public async Task Malformed_or_oversized_claim_prevents_backend_callback(bool oversized)
    {
        using var f=new Fixture();var claim=await f.Reservations.ClaimFreshAsync(f.Plan);
        var path=Path.Combine(f.Profile.ReservationRoot,claim.NamespaceKey+".json");
        var original=await File.ReadAllTextAsync(path);
        await File.WriteAllTextAsync(path,oversized?new string(' ',4194305):"{\"Version\":1,"+original[1..]);
        var called=0;var error=await Assert.ThrowsAsync<CaseControlException>(()=>f.Reservations.ObserveOwnedStepAsync(f.Plan,"Prepare",(_,_)=>{called++;return Task.FromResult(1);}));
        Assert.Equal(oversized?"RESOURCE.CLAIM.FILE_BOUND":"RESOURCE.CLAIM.DUPLICATE_JSON",error.Code);Assert.Equal(0,called);
    }
    [Theory][InlineData("None",true)][InlineData("Start",false)][InlineData("PreparePending",false)]
    public void No_business_admission_requires_unissued_start_and_no_other_pending_effect(string history,bool expected)
    {
        using var f=new Fixture();var op=Guid.NewGuid();var effects=new List<ControlEffectWitness>{new(Guid.NewGuid(),f.Plan.Attempt.RunId,1,f.Lease.Epoch,"ResetFresh","Pending",DateTimeOffset.UtcNow)};
        if(history!="None")effects.Add(new(Guid.NewGuid(),f.Plan.Attempt.RunId,1,f.Lease.Epoch,history=="Start"?"Start":"Prepare",history=="Start"?"Complete":"Pending",DateTimeOffset.UtcNow));
        f.Change(s=>s with{Current=s.Current! with{Phase=ControlPhase.Terminal,Worker=ControlWorkerState.NotCreated,Reconciliation=ControlReconciliation.NotRequired,Evidence=ControlEvidenceState.Complete,AdmissionClosed=true},ActiveReset=new(f.Plan.Attempt.RunId,1,f.Lease.Epoch,op),Effects=effects.ToArray()});
        Assert.Equal(expected,f.Authority.IsNoBusinessAdmission(f.Plan with{Attempt=f.Plan.Attempt with{EffectOperationId=op}}));
    }
    sealed class Fixture:IDisposable
    {
        public string Root{get;}=Path.Combine(Path.GetTempPath(),"ifm-w04-resource-"+Guid.NewGuid().ToString("N"));
        public VersionedControlStore Store{get;}public ControlStoreOwnerLease Lease{get;}public CaseResourceEnvironmentProfile Profile{get;}public CaseResourceAuthority Authority{get;}public CaseResourceReservations Reservations{get;}public CaseResourcePlan Plan{get;}
        public Fixture()
        {
            var inventory=LegacyControlInventory.Parse(JsonSerializer.SerializeToUtf8Bytes(new{schema="IFM.Backtesting.LegacyControlInventory.v1",version=1,scope="isolated resource authority fixture only",coverage="Complete",exportRevision="FixtureOnly",sourceSchemaSha256=H,sourceSnapshotSha256=H,writerAdmissionClosed=true,operations=Array.Empty<object>()}));
            Store=VersionedControlStore.Open(Path.Combine(Root,"control"),inventory);Lease=Store.AcquireOwner(Guid.NewGuid(),0);var run=Guid.NewGuid();
            var current=new ControlAttempt(run,1,Guid.NewGuid(),H,H,H,1,Lease.Epoch,ControlPhase.Preparing,ControlOutcome.None,ControlReconciliation.NotRequired,ControlWorkerState.NotCreated,ControlEvidenceState.Pending,DateTimeOffset.UtcNow,DateTimeOffset.UtcNow,DateTimeOffset.UtcNow.AddMinutes(1),new());
            var state=new CaseControlState(LastGeneration:1,Current:current,Effects:[new(Guid.NewGuid(),run,1,Lease.Epoch,"Prepare","Pending",DateTimeOffset.UtcNow)]);
            Store.Commit(Lease,Store.Read().Revision,JsonSerializer.SerializeToNode(state,WorkerBridgeFiles.Json)!.AsObject());
            Profile=new(2,new string('b',32),Path.Combine(Root,"runtime"),Path.Combine(Root,"claims"));Authority=new(Store,Lease,Profile);Reservations=new(Profile.ReservationRoot,Authority);
            Plan=new(2,new(run,1,H,H,Lease.Epoch),new(run,1,H,Profile.InfrastructureInstance,Profile.StateRoot,"127.0.0.1",15432,"nats://127.0.0.1:14222","pg-role","nats-role","emulator-account"),H);
        }
        public void Change(Func<CaseControlState,CaseControlState> transform){var snapshot=Store.Read();var state=snapshot.State.Deserialize<CaseControlState>(WorkerBridgeFiles.Json)!;Store.Commit(Lease,snapshot.Revision,JsonSerializer.SerializeToNode(transform(state),WorkerBridgeFiles.Json)!.AsObject());}
        public void Dispose(){Lease.Dispose();var path=Path.GetFullPath(Root);if(!path.StartsWith(Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(path).StartsWith("ifm-w04-resource-",StringComparison.Ordinal))throw new InvalidOperationException("Unsafe fixture cleanup");Directory.Delete(path,true);}
    }
}
