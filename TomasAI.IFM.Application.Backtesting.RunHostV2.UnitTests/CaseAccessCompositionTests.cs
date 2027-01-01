using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using SimpleInjector;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.RunHost;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Shared.Storage;
namespace TomasAI.IFM.Application.Backtesting.RunHostV2.UnitTests;
public sealed class CaseAccessCompositionTests:IDisposable
{
    public CaseAccessCompositionTests()=>W10TestOwnerPins.Require();
    readonly string root=Path.Combine(Path.GetTempPath(),"ifm-caseaccess-compose-"+Guid.NewGuid().ToString("N"));
    static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    WorkerV2Invocation Invocation(bool accessPolicy=true,bool foreign=false)
    {
        W10TestOwnerPins.Require();Directory.CreateDirectory(root);var run=Guid.NewGuid();var policy=new CaseAccessPolicy(1,new(foreign?Guid.NewGuid():run,1,1,new('a',64),new('b',64)),[new("postgres-application","Connect","postgres://127.0.0.1:15432/owned/runtime")]);var policyBytes=JsonSerializer.SerializeToUtf8Bytes(policy);var path=Path.Combine(root,"access-policy.json");File.WriteAllBytes(path,policyBytes);var meta=JsonSerializer.SerializeToUtf8Bytes(accessPolicy?new JsonObject{["AccessPolicy"]=JsonSerializer.SerializeToNode(new WorkerPinnedFile(path,policyBytes.Length,Hash(policyBytes)))}:new JsonObject());var metadata=Path.Combine(root,"generation.json");File.WriteAllBytes(metadata,meta);var missing=new WorkerPinnedFile(Path.Combine(root,"not-opened"),0,new('0',64));
        return new(2,run,1,Guid.NewGuid(),1,Guid.NewGuid(),Guid.NewGuid(),new('a',64),new('b',64),root,new('a',64),new('b',64),new(123,1,"fixture-not-executed",new('a',64)),missing,missing,missing,missing,missing,new(metadata,meta.Length,Hash(meta)),root,root,Path.Combine(root,"not-created-cap"),Path.Combine(root,"not-created-owner"));
    }
    [Fact]public async Task Missing_policy_or_foreign_subject_blocks_before_normal_services_are_composed()
    {
        var missing=Invocation(false);Assert.Equal("ACCESS.NORMAL_POLICY.REQUIRED",(await Assert.ThrowsAsync<CaseAccessException>(()=>CaseAccessComposition.LoadAsync(missing,()=>{},default))).Code);
        var foreign=Invocation(foreign:true);Assert.Equal("ACCESS.NORMAL_POLICY.SUBJECT",(await Assert.ThrowsAsync<CaseAccessException>(()=>CaseAccessComposition.LoadAsync(foreign,()=>{},default))).Code);
    }
    [Fact]public async Task Real_pinned_policy_is_leased_and_cannot_claim_complete_normal_interception()
    {
        var invocation=Invocation();using var access=await CaseAccessComposition.LoadAsync(invocation,()=>{},default);Assert.Throws<IOException>(()=>new FileStream(access.PolicyFile.Path,FileMode.Open,FileAccess.Write,FileShare.ReadWrite));
        var composed=0;Assert.Equal("ACCESS.NORMAL_EFFECT_COVERAGE.INCOMPLETE",Assert.Throws<CaseAccessException>(()=>{access.RequireCompleteNormalCoverage();composed++;}).Code);Assert.Equal(0,composed);Assert.False(access.Session.Snapshot().CompleteNormalEffectCoverage);
    }
    [Fact]public async Task Actual_normal_named_setting_registration_is_same_guarded_instance_in_both_containers()
    {
        var invocation=Invocation();using var access=await CaseAccessComposition.LoadAsync(invocation,()=>{},default);var services=new ServiceCollection();services.AddSingleton<IDbConnectionSettings>(_=>new DbConnectionSettings().Add("EventSourceActorDbConnection","Host=127.0.0.1;Port=15432;Database=owned","System.Data.Postgres"));using var container=new Container();container.Options.AllowOverridingRegistrations=true;IServiceProvider? runtime=null;
        access.ApplyNamedSettings(services,container,()=>runtime,"owned","runtime",()=>"runtime");using var provider=services.BuildServiceProvider();runtime=provider;var ms=provider.GetRequiredService<IDbConnectionSettings>();var si=container.GetInstance<IDbConnectionSettings>();Assert.Same(ms,si);Assert.IsType<CaseAccessNamedConnectionSettings>(ms);Assert.Contains("Database=owned",ms["EventSourceActorDbConnection"].ConnectionString);Assert.Throws<CaseAccessException>(()=>ms["TradeTickQuoteDbConnection"]);Assert.True(access.Session.Snapshot().Counters.Sum(c=>c.Authorized)>0);Assert.Equal(0,access.Session.Snapshot().Counters.Sum(c=>c.Observed));
    }
    [Fact]public void Metadata_cannot_supply_a_Complete_true_escape_hatch(){var policy=JsonSerializer.SerializeToNode(new CaseAccessPolicy(1,new(Guid.NewGuid(),1,1,new('a',64),new('b',64)),[new("owned-file","Read",Path.GetTempPath())]))!.AsObject();policy["CompleteNormalEffectCoverage"]=true;Assert.Throws<JsonException>(()=>CaseAccessPolicyCodec.Read(JsonSerializer.SerializeToUtf8Bytes(policy)));}
    [Fact]public async Task Actual_named_settings_composition_binds_pool_caps_without_changing_financial_timeout()
    {
        var bytes=File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"resources.json"));var profile=TomasAI.IFM.Application.Backtesting.CaseSupervision.SupervisionProfile.Read(bytes,Hash(bytes));
        using var supervisor=new TomasAI.IFM.Application.Backtesting.CaseSupervision.AttemptSupervisor(profile,TomasAI.IFM.Application.Backtesting.CaseSupervision.AttemptBudgetIdentity.Create(Guid.NewGuid(),new('a',64),DateTimeOffset.UtcNow,profile),_=>{});
        var pools=new W10ConnectionPoolPolicy(supervisor);var invocation=Invocation();using var access=await CaseAccessComposition.LoadAsync(invocation,()=>{},default,supervisor);
        var services=new ServiceCollection();services.AddSingleton<IDbConnectionSettings>(_=>new DbConnectionSettings().Add("EventSourceActorDbConnection","Host=127.0.0.1;Port=15432;Database=owned;Command Timeout=30","System.Data.Postgres"));
        using var container=new Container();container.Options.AllowOverridingRegistrations=true;IServiceProvider? runtime=null;
        access.ApplyNamedSettings(services,container,()=>runtime,"owned","runtime",()=>"runtime",pools.WrapNormal);using var provider=services.BuildServiceProvider();runtime=provider;
        var settings=provider.GetRequiredService<IDbConnectionSettings>();Assert.Same(settings,container.GetInstance<IDbConnectionSettings>());
        var normal=new Npgsql.NpgsqlConnectionStringBuilder(settings["EventSourceActorDbConnection"].ConnectionString);Assert.Equal(62,normal.MaxPoolSize);Assert.Equal(30,normal.CommandTimeout);pools.RequireResolvedConnectionString(normal.ConnectionString);
        normal.CommandTimeout=120;pools.RequireResolvedConnectionString(normal.ConnectionString);Assert.Equal(120,normal.CommandTimeout);
        var charts=pools.WrapCharts(settings,["EventSourceActorDbConnection"]);var chart=new Npgsql.NpgsqlConnectionStringBuilder(charts["EventSourceActorDbConnection"].ConnectionString);Assert.Equal(2,chart.MaxPoolSize);Assert.Contains("default_transaction_read_only=on",chart.Options);pools.RequireResolvedConnectionString(chart.ConnectionString);
        normal.MaxPoolSize=100;Assert.Throws<TomasAI.IFM.Application.Backtesting.CaseSupervision.SupervisionException>(()=>pools.RequireResolvedConnectionString(normal.ConnectionString));Assert.Equal("SUPERVISION.RESOLVED_POSTGRES_POOL_LIMIT",supervisor.Snapshot().Failure!.Code);
    }
    [Fact]public async Task Identical_genesis_pins_are_deduplicated_and_conflicts_fail_before_composition()
    {
        var invocation=Invocation();using(var access=await CaseAccessComposition.LoadAsync(invocation with{NormalInvocation=invocation.GenerationMetadata},()=>{},default))
        {using var lease=access.Session.Begin("owned-file",invocation.GenerationMetadata.Path,"Read");lease.Complete();}
        var conflict=invocation with{NormalInvocation=invocation.GenerationMetadata with{Sha256=new('c',64)}};
        Assert.Equal("ACCESS.NORMAL_POLICY.GENESIS_CONFLICT",(await Assert.ThrowsAsync<CaseAccessException>(()=>CaseAccessComposition.LoadAsync(conflict,()=>{},default))).Code);
    }
    [Fact]public void Generation_metadata_cannot_choose_qualification_without_controller_pinned_package()
    {
        var invocation=Invocation();using var metadata=JsonDocument.Parse("{\"AccessEffectQualification\":{\"Complete\":true}}");
        Assert.Equal("ACCESS.REFERENCE.PACKAGE_REQUIRED",Assert.Throws<CaseAccessException>(()=>SelectedAccessReference.Load(invocation,metadata.RootElement)).Code);
    }
    [Theory][InlineData(false,"ACCESS.REFERENCE.INVOCATION_SELECTION")][InlineData(true,"ACCESS.REFERENCE.METADATA_SELECTION")]
    public void Selected_package_qualification_must_match_invocation_and_generation(bool wrongMetadata,string code)
    {
        var invocation=Invocation();var workerPath=Path.Combine(root,"worker.dll");var workerBytes=new byte[]{1,2,3};File.WriteAllBytes(workerPath,workerBytes);var worker=new WorkerPinnedFile(workerPath,workerBytes.Length,Hash(workerBytes));
        var artifact=new WorkerPinnedFile(Path.Combine(root,"qualification.json"),2,new('c',64));
        var selected=new SelectedAccessReference.Selection(artifact,new('d',64),new('e',64),wrongMetadata?invocation.ResolvedCaseSha256:new('f',64));
        var body=new{Version=2,ProtocolVersion="CaseWorkerEpochFence.v2",ExecutionMode="NormalApplication",WorkerAssembly=worker,WorkerAssemblySha256=worker.Sha256,Files=new[]{new{RelativePath="worker.dll",Bytes=worker.Bytes,Sha256=worker.Sha256}},AccessEffectQualification=selected};
        var bytes=JsonSerializer.SerializeToUtf8Bytes(body);var path=Path.Combine(root,"package.json");File.WriteAllBytes(path,bytes);
        invocation=invocation with{WorkerAssembly=worker,RuntimePackageManifest=new(path,bytes.Length,Hash(bytes))};
        using var metadata=JsonDocument.Parse(JsonSerializer.Serialize(new{AccessEffectQualification=artifact with{Sha256=new('a',64)}}));
        Assert.Equal(code,Assert.Throws<CaseAccessException>(()=>SelectedAccessReference.Load(invocation,metadata.RootElement)).Code);
        Assert.False(File.Exists(artifact.Path));
    }
    [Fact]public void Backend_owners_require_selected_controller_and_foreign_duplicates_cannot_substitute()
    {
        WorkerPinnedFile Pin(string directory,string name)=>new(Path.Combine(root,directory,name+".dll"),1,new('a',64));
        var worker=Pin("worker","WorkerEntry");var controller=Pin("controller","ControllerEntry");
        var backend=new[]{"TomasAI.IFM.Application.Backtesting.CaseBindings","TomasAI.IFM.Application.Backtesting.CasePreparation","TomasAI.IFM.Application.Backtesting.CaseResources"};
        var inventory=CaseAccessReferenceQualification.RequiredAssemblyNames.Select(n=>Pin(backend.Contains(n)?"controller":"worker",n)).Concat(new[]{worker,controller}).ToList();
        var actual=SelectedAccessReference.SelectAssemblies(worker,controller,inventory);
        Assert.All(actual.Where(a=>backend.Contains(a.Name)),a=>Assert.Equal(Path.Combine(root,"controller",a.Name+".dll"),a.File.Path));
        var removed=inventory.Single(p=>p.Path==Path.Combine(root,"controller",backend[0]+".dll"));inventory.Remove(removed);inventory.Add(Pin("foreign-controller",backend[0]));inventory.Add(Pin("worker",backend[0]));
        Assert.Equal("ACCESS.REFERENCE.CONTROLLER_ASSEMBLY_SELECTION",Assert.Throws<CaseAccessException>(()=>SelectedAccessReference.SelectAssemblies(worker,controller,inventory)).Code);
        inventory.Add(removed);var workerOwner=actual.First(a=>!backend.Contains(a.Name));inventory.RemoveAll(p=>p.Path==workerOwner.File.Path);inventory.Add(Pin("controller",workerOwner.Name));
        Assert.Equal("ACCESS.REFERENCE.WORKER_ASSEMBLY_SELECTION",Assert.Throws<CaseAccessException>(()=>SelectedAccessReference.SelectAssemblies(worker,controller,inventory)).Code);
        Assert.Equal("ACCESS.REFERENCE.CONTROLLER_SELECTION",Assert.Throws<CaseAccessException>(()=>SelectedAccessReference.SelectAssemblies(worker,controller with{Sha256=new('b',64)},inventory)).Code);
    }
    public void Dispose(){if(Directory.Exists(root)){var full=Path.GetFullPath(root);if(!full.StartsWith(Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(full).StartsWith("ifm-caseaccess-compose-",StringComparison.Ordinal))throw new InvalidOperationException("unsafe fixture cleanup");Directory.Delete(full,true);}}
}
