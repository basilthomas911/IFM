using System.Diagnostics;
using System.Text.Json;
using TomasAI.IFM.IntegrationTesting;
using Xunit;

namespace TomasAI.IFM.Application.Storage.IntegrationTests;

public sealed class TestContainerLeaseRegressionTests
{
    [Fact]
    public async Task Fixture_replacement_removes_only_owned_container_and_keeps_the_lease()
    {
        using var fixture=new Fake();
        await using var lease=await fixture.Acquire(0);
        var owner=fixture.Owners().Single();fixture.Add(owner);
        await Assert.ThrowsAsync<ArgumentException>(()=>lease.RemoveContainerAsync("ifm-foreign"));
        await lease.RemoveContainerAsync(owner.Containers[0]);
        Assert.Contains(owner.Containers[0],fixture.Removed);
        Assert.True(File.Exists(fixture.Receipt(owner.Run)));
        Assert.False(fixture.Owners().Single().Released);
    }
    [Fact]
    public async Task Guardian_runtime_configuration_is_not_an_owner_receipt()
    {
        using var fixture=new Fake();
        File.WriteAllText(Path.Combine(fixture.Root,"guardian-net11.runtimeconfig.json"),"{}");
        await using var lease=await fixture.Acquire(0);
        Assert.True(File.Exists(Path.Combine(fixture.Root,"guardian-net11.runtimeconfig.json")));
    }
    [Fact]
    public async Task Guardian_reclaims_a_broker_after_abrupt_owner_death_without_another_fixture_starting()
    {
        var run=Guid.NewGuid().ToString("N")[..12];var name=$"ifm-owner-crash-probe-{run}";
        var ready=Path.Combine(TestContainerLease.DefaultDirectory,run+".probe-ready");
        using var process=Process.Start(TestContainerLease.GuardianStart("--test-owner-crash-probe",run))!;
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));
        try
        {
            while(!File.Exists(ready)){Assert.False(process.HasExited);await Task.Delay(100,timeout.Token);}
            process.Kill(entireProcessTree:false);await process.WaitForExitAsync(timeout.Token);
            while(true)
            {
                var result=await TestContainerLease.ExecuteDockerAsync(["container","inspect",name]);
                if(result.ExitCode!=0 && !File.Exists(Path.Combine(TestContainerLease.DefaultDirectory,run+".json")))break;
                await Task.Delay(100,timeout.Token);
            }
            Assert.False(File.Exists(Path.Combine(TestContainerLease.DefaultDirectory,run+".json")));
        }
        finally{if(!process.HasExited)process.Kill(false);File.Delete(ready);}
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Live_or_unverified_owners_are_never_reaped(bool unverified)
    {
        using var fixture=new Fake();var old=fixture.Record(released:false);
        fixture.Absent=false;
        if(unverified)fixture.Inspector=(_,_)=>false;
        await using var lease=await fixture.Acquire(0);
        Assert.Contains(old.Containers[0],fixture.Containers.Keys);Assert.Empty(fixture.Removed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Dead_or_explicitly_released_owners_are_reaped_before_admission(bool released)
    {
        using var fixture=new Fake();var old=fixture.Record(released);fixture.Absent=!released;
        await using var lease=await fixture.Acquire(0);
        Assert.Contains(old.Containers[0],fixture.Removed);Assert.False(File.Exists(fixture.Receipt(old.Run)));
    }

    [Fact]
    public async Task Foreign_container_labels_prevent_deletion_and_retain_evidence()
    {
        using var fixture=new Fake();var old=fixture.Record(false);fixture.Absent=true;
        fixture.Containers[old.Containers[0]]["ifm.integration.owner"]="foreign";
        await Assert.ThrowsAsync<AggregateException>(()=>fixture.Acquire(0));
        Assert.Empty(fixture.Removed);Assert.True(File.Exists(fixture.Receipt(old.Run)));
    }

    [Fact]
    public async Task Cleanup_failure_is_visible_and_a_later_run_recovers_its_receipt()
    {
        using var fixture=new Fake();var lease=await fixture.Acquire(0);
        var owner=fixture.Owners().Single();fixture.Add(owner);fixture.FailRemove=true;
        await Assert.ThrowsAsync<AggregateException>(()=>lease.DisposeAsync().AsTask());
        Assert.True(File.Exists(fixture.Receipt(owner.Run)));Assert.True(fixture.Owners().Single().Released);
        fixture.FailRemove=false;
        await using var next=await fixture.Acquire(0);
        Assert.Contains(owner.Containers[0],fixture.Removed);Assert.False(File.Exists(fixture.Receipt(owner.Run)));
    }

    [Fact]
    public async Task Three_node_budget_blocks_a_fourth_until_capacity_is_released()
    {
        using var fixture=new Fake();var first=await fixture.Acquire(3);
        using(var cancel=new CancellationTokenSource(TimeSpan.FromMilliseconds(150)))
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>fixture.Acquire(1,cancel.Token));
        Assert.Single(fixture.Owners());
        await first.DisposeAsync();await using var next=await fixture.Acquire(1);
        Assert.Single(fixture.Owners());
    }

    [Fact]
    public async Task Insufficient_host_io_capacity_fails_before_resource_creation_without_changing_kernel_limits()
    {
        using var fixture=new Fake {Used=1_000_000};
        var error=await Assert.ThrowsAsync<IOException>(()=>fixture.Acquire(1));
        Assert.Contains("AIO headroom",error.Message);Assert.Empty(fixture.Owners());
        Assert.DoesNotContain(fixture.Commands,c=>c.Contains("--privileged")||c.Contains("sysctl"));
    }

    [Fact]
    public async Task Docker_inspection_failure_never_masquerades_as_a_missing_container()
    {
        using var fixture=new Fake();var old=fixture.Record(false);fixture.Absent=true;fixture.FailInspect=true;
        await Assert.ThrowsAsync<AggregateException>(()=>fixture.Acquire(0));
        Assert.Empty(fixture.Removed);Assert.True(File.Exists(fixture.Receipt(old.Run)));
    }

    [Fact]
    public async Task Actual_docker_partial_startup_cleanup_and_dead_process_recovery_remove_only_the_owned_broker()
    {
        using var fixture=new Fake();
        using var child=Process.Start(new ProcessStartInfo("dotnet","--version") {UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true})!;
        var pid=child.Id;var started=child.StartTime.ToUniversalTime().Ticks;
        await child.WaitForExitAsync();
        var run=Guid.NewGuid().ToString("N")[..12];var name=$"ifm-cleanup-regression-nats-{run}";
        var owner=new TestContainerLease.Owner(1,run,pid,started,Environment.MachineName,[name],false);
        File.WriteAllText(fixture.Receipt(run),JsonSerializer.Serialize(owner));
        var labels=new[]{"--label","ifm.integration.managed=v1","--label","ifm.integration.run="+run,"--label","ifm.integration.owner="+pid+":"+started};
        var startedContainer=await TestContainerLease.ExecuteDockerAsync(["run","--detach","--network","none","--name",name,..labels,"nats:2.12.0-alpine"]);
        Assert.True(startedContainer.ExitCode==0,startedContainer.Error);
        try
        {
            var dependencies=new TestContainerLease.Dependencies(fixture.Root,TestContainerLease.ExecuteDockerAsync,(_,_)=>true);
            var nextRun=Guid.NewGuid().ToString("N")[..12];
            await using var next=await TestContainerLease.AcquireAsync(dependencies,nextRun,[$"ifm-cleanup-regression-nats-{nextRun}"],0);
            Assert.False(File.Exists(fixture.Receipt(run)));
            var result=await TestContainerLease.ExecuteDockerAsync(["container","inspect",name]);Assert.NotEqual(0,result.ExitCode);
        }
        finally {await TestContainerLease.ExecuteDockerAsync(["rm","--force",name]);}
    }

    sealed class Fake : IDisposable
    {
        public string Root {get;}=Path.Combine(Path.GetTempPath(),"ifm-container-lease-tests",Guid.NewGuid().ToString("N"));
        public bool Absent,FailRemove,FailInspect;
        public long Used=100_000;
        public Func<int,long,bool>? Inspector;
        public Dictionary<string,Dictionary<string,string>> Containers {get;}=[];
        public List<string> Removed {get;}=[];
        public List<string[]> Commands {get;}=[];
        public Fake()=>Directory.CreateDirectory(Root);
        public string Receipt(string run)=>Path.Combine(Root,run+".json");
        public TestContainerLease.Owner[] Owners()=>Directory.GetFiles(Root,"*.json").Select(f=>JsonSerializer.Deserialize<TestContainerLease.Owner>(File.ReadAllText(f))!).ToArray();
        public TestContainerLease.Owner Record(bool released)
        {
            var run=Guid.NewGuid().ToString("N")[..12];var owner=new TestContainerLease.Owner(1,run,123,123,Environment.MachineName,[$"ifm-cleanup-test-{run}"],released);
            File.WriteAllText(Receipt(run),JsonSerializer.Serialize(owner));Add(owner);return owner;
        }
        public void Add(TestContainerLease.Owner owner)=>Containers[owner.Containers[0]]=new()
            { ["ifm.integration.managed"]="v1",["ifm.integration.run"]=owner.Run,["ifm.integration.owner"]=owner.Pid+":"+owner.Started };
        public Task<TestContainerLease> Acquire(int nodes,CancellationToken token=default)
        {
            var run=Guid.NewGuid().ToString("N")[..12];
            return TestContainerLease.AcquireAsync(new(Root,Docker,(pid,ticks)=>Inspector?.Invoke(pid,ticks)??Absent),run,[$"ifm-cleanup-test-{run}"],nodes,token);
        }
        Task<TestContainerLease.CommandResult> Docker(IReadOnlyList<string> args)
        {
            Commands.Add(args.ToArray());var name=args[^1];
            if(args[0]=="run")return Task.FromResult(new TestContainerLease.CommandResult(0,$"{Used}\n1048576", ""));
            if(args[0]=="rm")
            {if(!FailRemove){Containers.Remove(name);Removed.Add(name);}return Task.FromResult(new TestContainerLease.CommandResult(FailRemove?1:0,"",FailRemove?"injected failure":""));}
            if(FailInspect)return Task.FromResult(new TestContainerLease.CommandResult(1,"","daemon unavailable"));
            return Task.FromResult(Containers.TryGetValue(name,out var labels)
                ?new TestContainerLease.CommandResult(0,JsonSerializer.Serialize(new[]{new{Config=new{Labels=labels}}}),"")
                :new TestContainerLease.CommandResult(1,"","No such container"));
        }
        public void Dispose()
        {
            if(!Path.GetFullPath(Root).StartsWith(Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Unexpected test root");
            Directory.Delete(Root,true);
        }
    }
}
