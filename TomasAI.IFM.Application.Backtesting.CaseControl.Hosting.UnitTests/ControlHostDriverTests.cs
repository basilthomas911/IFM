using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.CaseControl.Hosting;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;

public sealed class ControlHostDriverTests
{
    const string Token="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    [Fact] public async Task Shutdown_during_preparation_commits_stop_and_joins_before_driver_returns()
    {
        using var f=new Fixture();await f.Start();using var lifetime=new CancellationTokenSource();var running=f.Driver.RunAsync(lifetime.Token);
        await f.Worker.Preparing.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await f.Driver.StopOwnedAttemptAsync().WaitAsync(TimeSpan.FromSeconds(3));await running.WaitAsync(TimeSpan.FromSeconds(3));
        var final=(await f.Controller.ReadStatusAsync(Token)).Current!;
        Assert.Equal(ControlOutcome.Stopped,final.Outcome);Assert.Equal(ControlWorkerState.NotCreated,final.Worker);Assert.Equal(0,f.Worker.Starts);Assert.Equal(1,f.Worker.Prepares);Assert.True(f.Worker.Closed);
    }
    [Fact] public async Task Replacement_owner_driver_never_advances_an_interrupted_accepted_attempt()
    {
        using var f=new Fixture();await f.Start();f.Lease.Dispose();f.Lease=f.Store.AcquireOwner(Guid.NewGuid(),f.Store.Read().Epoch);
        var controller=f.CreateController();var driver=new ControlHostAttemptDriver(f.Store,f.Lease,controller,Token);using var lifetime=new CancellationTokenSource(TimeSpan.FromMilliseconds(150));
        try{await driver.RunAsync(lifetime.Token);}catch(OperationCanceledException)when(lifetime.IsCancellationRequested){}
        Assert.Equal(0,f.Worker.Prepares);Assert.Equal(ControlPhase.Accepted,(await controller.ReadStatusAsync(Token)).Current!.Phase);
    }
    [Fact] public async Task Shutdown_waits_for_existing_finalization_without_journaling_repeated_stop_commands()
    {
        using var f=new Fixture();f.Worker.DelayDrain=true;await f.Start();using var lifetime=new CancellationTokenSource();var driving=f.Driver.RunAsync(lifetime.Token);
        await f.Worker.Preparing.Task.WaitAsync(TimeSpan.FromSeconds(3));var current=(await f.Controller.ReadStatusAsync(Token)).Current!;
        var stopping=f.Controller.StopAsync(new(Guid.NewGuid(),current.RunId,current.Generation,current.Revision),Token);
        await f.Worker.Draining.Task.WaitAsync(TimeSpan.FromSeconds(3));var shutdown=f.Driver.StopOwnedAttemptAsync();
        await Task.Delay(200);Assert.Equal(3,f.Store.Read().Operations.Count);
        f.Worker.ReleaseDrain.TrySetResult();await Task.WhenAll(stopping,shutdown,driving).WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(ControlOutcome.Stopped,(await f.Controller.ReadStatusAsync(Token)).Current!.Outcome);
    }
    sealed class Fixture:IDisposable
    {
        readonly string root=Path.Combine(Path.GetTempPath(),"ifm-w13-driver-"+Guid.NewGuid().ToString("N"));
        public VersionedControlStore Store{get;}public ControlStoreOwnerLease Lease{get;set;}public Boundary Worker{get;}=new();
        public CaseController Controller{get;}public ControlHostAttemptDriver Driver{get;}
        public Fixture()
        {
            var inventory=LegacyControlInventory.Parse(JsonSerializer.SerializeToUtf8Bytes(new{schema="IFM.Backtesting.LegacyControlInventory.v1",version=1,scope="isolated host scheduling fixture only",coverage="Complete",exportRevision="FixtureOnly",sourceSchemaSha256=Token,sourceSnapshotSha256=Token,writerAdmissionClosed=true,operations=Array.Empty<object>()}));
            Store=VersionedControlStore.Open(root,inventory);Lease=Store.AcquireOwner(Guid.NewGuid(),0);Controller=CreateController();Driver=new(Store,Lease,Controller,Token);
        }
        public CaseController CreateController()=>new(Store,Lease,new Preflight(),Worker,new ControlCapabilityAuthorization(Token,[ControlPermission.Read,ControlPermission.Start,ControlPermission.Stop]),new(TimeSpan.FromSeconds(3),TimeSpan.FromSeconds(2)));
        public Task<JsonObject> Start()=>Controller.StartAsync(new(Guid.NewGuid(),0,new(){["schemaVersion"]=2,["caseSha256"]=Token}),Token);
        public void Dispose()
        {
            Lease.Dispose();var path=Path.GetFullPath(root);
            if(!path.StartsWith(Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(path).StartsWith("ifm-w13-driver-",StringComparison.Ordinal))throw new InvalidOperationException("Unsafe fixture cleanup");
            Directory.Delete(path,true);
        }
    }
    sealed class Preflight:ICaseControlPreflight
    {public Task<QualifiedControlCase> VerifyAsync(JsonObject input,CancellationToken token)=>Task.FromResult(new QualifiedControlCase(Token,Token,DateTimeOffset.Parse("2026-11-04T14:25:00Z"),DateTimeOffset.Parse("2026-11-04T14:38:00Z")));}
    sealed class Boundary:ICaseControlWorkerBoundary
    {
        public bool SupportsEpochFenceAndFinalCut=>true;public int Prepares,Starts;public bool Closed,DelayDrain;
        public TaskCompletionSource Preparing=new(TaskCreationOptions.RunContinuationsAsynchronously),Draining=new(TaskCreationOptions.RunContinuationsAsynchronously),ReleaseDrain=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task PrepareAsync(ControlAttemptAddress a,JsonObject input,CancellationToken token){Prepares++;Preparing.TrySetResult();await Task.Delay(Timeout.Infinite,token);}
        public Task<ControlledWorkerIdentity> StartAsync(ControlAttemptAddress a,CancellationToken token){Starts++;throw new InvalidOperationException("No process belongs to this host-driver fixture.");}
        public Task<WorkerCloseReceipt> CloseAdmissionAsync(ControlAttemptAddress a,ControlledWorkerIdentity? worker,ControlCloseReason reason,CancellationToken token){Closed=true;return Task.FromResult(new WorkerCloseReceipt(true,true,null,null,[],Token,false));}
        public async Task<WorkerDrainReceipt> DrainAndJoinAsync(ControlAttemptAddress a,WorkerCloseReceipt closed,CancellationToken token)
        {Draining.TrySetResult();if(DelayDrain)await ReleaseDrain.Task.WaitAsync(token);return new(true,null,ControlReconciliation.NotRequired,true,false,[],Token);}
        public Task<WorkerRecoveryReceipt> AuthenticateAndFenceExistingAsync(ControlAttemptAddress a,ControlledWorkerIdentity? worker,CancellationToken token)=>throw new InvalidOperationException();
        public Task ResetFreshAsync(ControlAttemptAddress a,CancellationToken token)=>throw new InvalidOperationException();
    }
}
