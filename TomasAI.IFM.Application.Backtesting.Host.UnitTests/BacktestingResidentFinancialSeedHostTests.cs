using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;

/// <summary>Host restart/admission guards only. No database, broker, NATS, credentials or financial commands.</summary>
public sealed class BacktestingResidentFinancialSeedHostTests
{
    sealed class Fixture
    {
        public readonly string Root=Path.Combine(@"D:\IFM\Backtesting\SnapshotApplicationAcceptance\3a57351236e0\host-seed-tests\fixtures",Guid.NewGuid().ToString("N"));
        public readonly BacktestingResidentFinancialResources Resources;
        public readonly string Key=new('a',64);public readonly string OriginalHash=new('b',64);
        public string Marker=>"IFM.Backtesting.ResidentHost.v1|host-fixture|"+Path.GetFullPath(Root);
        public string SeedDirectory=>Path.Combine(Root,"financial-seeds",Key);
        public Fixture()
        {
            Directory.CreateDirectory(Root);File.WriteAllText(Path.Combine(Root,"nats.conf"),"private fixture, not a server configuration");
            var profile=new BacktestingResidentFinancialResources.Profile("host-fixture",Root,"ifm_bt_fixture","unused","unused","unused",new('c',64),"unused",new('d',64),"unused",new('e',64),Path.Combine(Root,"nats.conf"),OriginalHash,"fixture-server");
            Resources=(BacktestingResidentFinancialResources)typeof(BacktestingResidentFinancialResources).GetConstructors(BindingFlags.Instance|BindingFlags.NonPublic).Single().Invoke([profile,"not-used","not-used","not-used"]);
        }
        public void EnableReadGuard()
        {
            Field("initialized").SetValue(Resources,true);
            // Deliberately uninitialized: each tested guard must refuse before examining financial data or opening SQL.
            Field("setup").SetValue(Resources,RuntimeHelpers.GetUninitializedObject(typeof(BacktestingPreparedFinancialHostSetup)));
        }
        public static FieldInfo Field(string name)=>typeof(BacktestingResidentFinancialResources).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!;
        public void Revision(string? marker=null,string? profileHash=null,string? currentHash=null)
        {
            var hash=Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(Root,"nats.conf"))));
            File.WriteAllText(Path.Combine(Root,"owned-nats-revision.json"),JsonSerializer.Serialize(new{Contract="Backtesting.OwnedNatsRevision.v1",HostMarker=marker??Marker,ContainerId=new string('e',64),ServerId="fixture-server",ProfileHash=profileHash??OriginalHash,CurrentHash=currentHash??hash}));
        }
        public void LoadRevision()=>typeof(BacktestingResidentFinancialResources).GetMethod("LoadOwnedNatsRevision",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(Resources,null);
    }
    [Fact]public void Ordinary_run_refuses_before_startup_preparation()
    {
        var startup=new BacktestingResidentFinancialStartup(null!,true,null!);
        Assert.Equal("BACKTEST.FINANCIAL.STARTUP_PREPARATION_REQUIRED",Assert.Throws<BacktestingControlFailure>(()=>startup.CreateAsync(null!,null!,null!,default)).Message);
    }
    [Fact]public async Task Seed_read_requires_initialized_host_before_any_database_action()
    {
        var f=new Fixture();Assert.Equal("BACKTEST.RESOURCES.HOST_STARTUP_REQUIRED",(await Assert.ThrowsAsync<InvalidOperationException>(()=>f.Resources.ReadFinancialSeedAsync(f.Key,default))).Message);
    }
    [Fact]public async Task Missing_seed_is_explicit_preparation_work_not_a_previous_run_template()
    {var f=new Fixture();f.EnableReadGuard();Assert.Null(await f.Resources.ReadFinancialSeedAsync(f.Key,default));}
    [Fact]public async Task Interrupted_seed_intent_stays_recovery_pending_instead_of_being_reused_or_overwritten()
    {
        var f=new Fixture();f.EnableReadGuard();Directory.CreateDirectory(f.SeedDirectory);File.WriteAllText(Path.Combine(f.SeedDirectory,"preparation-intent.json"),"retained intent");
        Assert.Equal("BACKTEST.FINANCIAL.SEED_PREPARATION_INCOMPLETE_RECOVERY_PENDING",(await Assert.ThrowsAsync<InvalidOperationException>(()=>f.Resources.ReadFinancialSeedAsync(f.Key,default))).Message);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>f.Resources.BeginFinancialSeedAsync(f.Key,Guid.NewGuid(),default));
        Assert.Equal("retained intent",File.ReadAllText(Path.Combine(f.SeedDirectory,"preparation-intent.json")));
    }
    [Fact]public async Task Foreign_saved_seed_is_rejected_before_receipt_validation_or_database_access()
    {
        var f=new Fixture();f.EnableReadGuard();Directory.CreateDirectory(f.SeedDirectory);
        File.WriteAllText(Path.Combine(f.SeedDirectory,"clean-seed.json"),JsonSerializer.Serialize(new{Contract="Backtesting.CleanFinancialSeed.v1",SetupKey=f.Key,SeedRunId=Guid.NewGuid(),Database="ifm_ram_foreign",HostMarker="foreign",RuntimePrincipal="ifm_bt_fixture",Receipt=(object?)null}));
        Assert.Equal("BACKTEST.FINANCIAL.SEED_OWNERSHIP_MISMATCH",(await Assert.ThrowsAsync<InvalidDataException>(()=>f.Resources.ReadFinancialSeedAsync(f.Key,default))).Message);
    }
    [Fact]public async Task Cancelled_seed_preparation_creates_no_intent()
    {
        var f=new Fixture();using var cancellation=new CancellationTokenSource();cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>f.Resources.BeginFinancialSeedAsync(f.Key,Guid.NewGuid(),cancellation.Token));Assert.False(Directory.Exists(f.SeedDirectory));
    }
    [Fact]public void Restart_accepts_only_the_recorded_owned_nats_append_without_mutating_configuration()
    {
        var f=new Fixture();f.Revision();var path=Path.Combine(f.Root,"nats.conf");var before=File.ReadAllBytes(path);f.LoadRevision();
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(before)),Fixture.Field("expectedNatsHash").GetValue(f.Resources));Assert.Equal(before,File.ReadAllBytes(path));
    }
    [Theory][InlineData("foreign-owner")][InlineData("repinned-base")][InlineData("changed-config")]
    public void Foreign_or_changed_restart_revision_is_not_silently_adopted(string fault)
    {
        var f=new Fixture();f.Revision(marker:fault=="foreign-owner"?"foreign":null,profileHash:fault=="repinned-base"?new('f',64):null,currentHash:fault=="changed-config"?new('f',64):null);
        var exception=Assert.Throws<TargetInvocationException>(f.LoadRevision);Assert.Equal("BACKTEST.RESOURCES.OWNED_NATS_REVISION_RECOVERY_PENDING",Assert.IsType<InvalidDataException>(exception.InnerException).Message);
        Assert.Equal(f.OriginalHash,Fixture.Field("expectedNatsHash").GetValue(f.Resources));
    }
}
