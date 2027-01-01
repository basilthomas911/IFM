using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SimpleInjector;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>New versioned harness-only access binding. Does not modify the captured normal framework/business assemblies.</summary>
public sealed class CaseAccessComposition:IDisposable
{
    static CaseAccessComposition? processOwner;
    readonly FileStream policyLease;
    public CaseAccessReferenceProof? ReferenceQualification{get;private init;}
    public CaseAccessSession Session{get;}public WorkerPinnedFile PolicyFile{get;}
    CaseAccessComposition(FileStream lease,WorkerPinnedFile pin,CaseAccessSession session)=>(policyLease,PolicyFile,Session)=(lease,pin,session);
    public static Task<CaseAccessComposition> LoadAsync(WorkerV2Invocation invocation,Action ownerFence,CancellationToken token)=>LoadAsync(invocation,ownerFence,token,null);
    public static async Task<CaseAccessComposition> LoadAsync(WorkerV2Invocation invocation,Action ownerFence,CancellationToken token,AttemptSupervisor? supervision)
    {
        WorkerV2Files.Verify(invocation.GenerationMetadata);using var metadata=JsonDocument.Parse(await File.ReadAllBytesAsync(invocation.GenerationMetadata.Path,token));
        if(!metadata.RootElement.TryGetProperty("AccessPolicy",out var value))throw new CaseAccessException("ACCESS.NORMAL_POLICY.REQUIRED");
        WorkerV2Files.RejectDuplicateProperties(System.Text.Encoding.UTF8.GetBytes(value.GetRawText()));
        var pin=value.Deserialize<WorkerPinnedFile>(new JsonSerializerOptions{RespectRequiredConstructorParameters=true,UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow});
        if(pin is null)throw new CaseAccessException("ACCESS.NORMAL_POLICY.REQUIRED");WorkerV2Files.Within(invocation.MutableDirectory,pin.Path);WorkerV2Files.Verify(pin);
        FileStream? lease=null;
        try
        {
            lease=new(pin.Path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.Asynchronous);if(lease.Length is <2 or >4194304||lease.Length!=pin.Bytes)throw new CaseAccessException("ACCESS.NORMAL_POLICY.BOUND");
            var bytes=new byte[checked((int)lease.Length)];await lease.ReadExactlyAsync(bytes,token);if(Convert.ToHexStringLower(SHA256.HashData(bytes))!=pin.Sha256)throw new CaseAccessException("ACCESS.NORMAL_POLICY.HASH");
            var policy=CaseAccessPolicyCodec.Read(bytes);var expected=new CaseAccessSubject(invocation.RunId,invocation.Generation,invocation.ControllerEpoch,invocation.SubmittedRequestSha256,invocation.ResolvedCaseSha256);
            if(policy.Subject!=expected)throw new CaseAccessException("ACCESS.NORMAL_POLICY.SUBJECT");
            // These read identities come from the independently authenticated controller invocation.
            // Keeping them outside the policy file avoids a metadata -> policy -> metadata hash cycle.
            var genesis=new List<WorkerPinnedFile>{invocation.GenerationMetadata,invocation.NormalInvocation,invocation.SourceManifest,invocation.StrategyPreset,invocation.TargetManifest,invocation.WorkerAssembly,pin};
            if(invocation.PreparedHistoryPathBindings is{} history)genesis.Add(history);
            if(invocation.Ordering is{} ordering)genesis.Add(ordering.Profile);
            if(invocation.SupervisionProfile is{} profile)genesis.Add(profile);
            if(invocation.SupervisionIdentity is{} origin)genesis.Add(origin);
            if(invocation.ConfigurationFiles is{} config){genesis.Add(config.Application);genesis.Add(config.Development);}
            var declared=genesis.Where(p=>Path.IsPathFullyQualified(p.Path)&&p.Bytes>0&&p.Sha256 is{Length:64}).ToArray();
            var effectiveRules=policy.Rules.ToList();
            foreach(var declaredPin in declared)
            {
                bool Same(CaseAccessRule r)=>r.Capability=="owned-file"&&r.Mode.Equals("read",StringComparison.OrdinalIgnoreCase)&&!r.Descendants
                    &&Path.IsPathFullyQualified(r.Destination)&&Path.GetFullPath(r.Destination).Equals(Path.GetFullPath(declaredPin.Path),OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal);
                if(effectiveRules.Any(r=>Same(r)&&r.Sha256 is not null&&(r.Sha256!=declaredPin.Sha256||r.Bytes!=declaredPin.Bytes)))throw new CaseAccessException("ACCESS.NORMAL_POLICY.GENESIS_CONFLICT");
                effectiveRules.RemoveAll(r=>Same(r));effectiveRules.Add(new("owned-file","Read",declaredPin.Path,false,declaredPin.Bytes,declaredPin.Sha256));
            }
            var augmented=policy with{Rules=effectiveRules.ToArray(),ReadOnlyRoots=(policy.ReadOnlyRoots??[]).Concat(declared.Select(p=>p.Path)).Distinct().ToArray()};
            var proof=invocation.RuntimePackageManifest is null?null:SelectedAccessReference.Load(invocation,metadata.RootElement);
            var session=new CaseAccessSession(augmented,ownerFence,supervision is null?null:new SupervisorEffectObserver(supervision));return new(lease,pin,session){ReferenceQualification=proof};
        }
        catch{lease?.Dispose();throw;}
    }
    public void RequireCompleteNormalCoverage()
    {
        if(ReferenceQualification is null)CaseAccessNormalCoverage.RequireComplete();
        // This permits qualified infrastructure composition. The independent worker kernel still
        // requires BootstrapPackageReady, which source/component qualification cannot grant.
    }
    public void InstallProcessOwner()
    {
        RequireCompleteNormalCoverage();
        if(Interlocked.CompareExchange(ref processOwner,this,null) is{} other&&!ReferenceEquals(other,this))throw new CaseAccessException("ACCESS.NORMAL_POLICY.PROCESS_ALREADY_BOUND");
        NormalEffectAccess.Install(Session);AppContext.SetSwitch("IFM.Harness.RequireEffectAudit",true);
    }
    public static CaseAccessComposition RequireProcessOwner(WorkerV2Invocation invocation)
    {
        var current=Volatile.Read(ref processOwner)??throw new CaseAccessException("ACCESS.NORMAL_POLICY.PROCESS_NOT_BOUND");
        var expected=new CaseAccessSubject(invocation.RunId,invocation.Generation,invocation.ControllerEpoch,invocation.SubmittedRequestSha256,invocation.ResolvedCaseSha256);
        if(current.Session.Subject!=expected)throw new CaseAccessException("ACCESS.NORMAL_POLICY.SUBJECT");
        return current;
    }
    public void ApplyNamedSettings(IServiceCollection services,Container container,Func<IServiceProvider?> runtimeServices,string database,string principal,Func<string>? actualPrincipal=null,Func<IDbConnectionSettings,IDbConnectionSettings>? settingsPolicy=null)
    {
        var original=services.Single(d=>d.ServiceType==typeof(IDbConnectionSettings));
        if(original.ImplementationFactory is null||original.Lifetime!=ServiceLifetime.Singleton)throw new CaseAccessException("ACCESS.NORMAL_SETTINGS.REGISTRATION_SHAPE");
        services.RemoveAll<IDbConnectionSettings>();services.AddSingleton<IDbConnectionSettings>(provider=>(settingsPolicy??(value=>value))(new CaseAccessNamedConnectionSettings((IDbConnectionSettings)original.ImplementationFactory(provider),Session,database,principal,actualPrincipal??CurrentPrincipal,
            ["EventSourceActorDbConnection","ConfigurationDbConnection","MarketDataServiceDbConnection","SystemAdminDbConnection","SequenceIdDbConnection","PortfolioDbConnection","MarketDataDbConnection","ReferenceDbConnection","SecuritiesDbConnection","TradeDbConnection","TradePlanDbConnection","ScheduledTaskDbConnection"])));
        container.RegisterSingleton<IDbConnectionSettings>(()=>(runtimeServices()??throw new CaseAccessException("ACCESS.NORMAL_SETTINGS.RUNTIME_NOT_BOUND")).GetRequiredService<IDbConnectionSettings>());
    }
    static string CurrentPrincipal()
    {
        var raw=Environment.GetEnvironmentVariable("POSTGRES_BACKTEST_KEY");if(string.IsNullOrWhiteSpace(raw))throw new CaseAccessException("ACCESS.POSTGRES.CREDENTIAL_PRINCIPAL_MISSING");
        using var doc=JsonDocument.Parse(raw);var user=doc.RootElement.EnumerateObject().Where(p=>p.Name.Equals("userid",StringComparison.OrdinalIgnoreCase)).ToArray();
        if(user.Length!=1)return "";return user[0].Value.GetString()??"";
    }
    public void Dispose(){Session.Dispose();policyLease.Dispose();}
}
