using System.Net;
using System.Security.Cryptography;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.CaseControl.LegacyBridge;
using TomasAI.IFM.Application.Backtesting.CaseControl.Hosting;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;

try
{
    if(args.Length==2&&args[0]=="create-capability")
    {
        var target=Path.GetFullPath(args[1]);if(!Path.IsPathFullyQualified(args[1])||File.Exists(target))throw new ArgumentException("An explicit new private capability file is required.");
        RejectLinks(target);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        RejectLinks(target);
        await using var stream=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        if(OperatingSystem.IsWindows())
        {
            var security=new FileSecurity();security.SetAccessRuleProtection(true,false);
            security.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!,FileSystemRights.FullControl,AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null),FileSystemRights.FullControl,AccessControlType.Allow));
            new FileInfo(target).SetAccessControl(security);
        }
        else File.SetUnixFileMode(target,UnixFileMode.UserRead|UnixFileMode.UserWrite);
        await stream.WriteAsync(System.Text.Encoding.ASCII.GetBytes(Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32))));await stream.FlushAsync();
        Console.WriteLine("Created a restricted runtime capability file. No token value was printed.");return 0;
    }
    if(args.Length!=2||args[0] is not("inspect" or "verify-case" or "serve"))throw new ArgumentException("create-capability <new-absolute-file> | inspect|verify-case|serve <explicit-config.json>");
    var strict=new JsonSerializerOptions{UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,RespectRequiredConstructorParameters=true};
    var configuration=StrictControlJson.Parse(await File.ReadAllBytesAsync(args[1])).Deserialize<HostConfiguration>(strict)??throw new ArgumentException("An explicit configuration is required.");
    if(configuration.Version!=2||!Path.IsPathFullyQualified(configuration.NamespaceRoot)||configuration.Port is <1024 or >65535||configuration.ControllerId==Guid.Empty||configuration.ExpectedOwnerEpoch<0)throw new ArgumentException("Explicit version-two namespace/controller/epoch/port required.");
    var inventoryBytes=await ReadPinned(configuration.LegacyInventory);
    var trustedClosures=new HashSet<string>(StringComparer.Ordinal);
    foreach(var pin in configuration.TrustedLegacyClosureAttestations??[]){_=await ReadPinned(pin);trustedClosures.Add(pin.Sha256);}
    var legacy=LegacyControlInventory.Parse(inventoryBytes,new FrozenLegacyControlDecoder(),trustedClosures);
    var catalog=new QualifiedCaseCatalog(configuration.Cases);
    var workerConfigured=configuration.NormalWorker is not null;
    var bootstrapPackageReady=false;
    if(configuration.NormalWorker is{} backend)
    {
        if(backend.LegacyTrustSha256!=legacy.AdmissionPolicySha256)throw new ArgumentException("Normal worker trust must match the selected legacy admission policy.");
        if(backend.ConfigurationFiles is null)throw new ArgumentException("Normal worker configuration must be explicitly pinned.");
        foreach(var pin in new[]{backend.ConfigurationFiles.Application,backend.ConfigurationFiles.Development})await WorkerBridgeFiles.VerifyPinAsync(pin,default);
        foreach(var pin in new[]{backend.Executable,backend.Assembly,backend.PackageManifest})await WorkerBridgeFiles.VerifyPinAsync(pin,default);
        var package=await WorkerBridgeFiles.ReadAsync<System.Text.Json.Nodes.JsonObject>(backend.PackageManifest.Path,default);
        if(package["Version"]?.GetValue<int>()!=2||package["ProtocolVersion"]?.GetValue<string>()!="CaseWorkerEpochFence.v2"||package["ExecutionMode"]?.GetValue<string>()!="NormalApplication"||package["WorkerAssemblySha256"]?.GetValue<string>()!=backend.Assembly.Sha256)
            throw new ArgumentException("Exact normal version-two package required.");
        _=WorkerRuntimePackageInventory.ReadAndVerify(backend.PackageManifest);
        bootstrapPackageReady=package["BootstrapPackageReady"]?.GetValue<bool>()==true;
    }
    if(workerConfigured)
    {
        if(configuration.OwnedResources is null||configuration.TrustedResourceProfiles is not{Length:>0} selectedProfiles||selectedProfiles.Length!=configuration.Cases.Length||selectedProfiles.Select(p=>p.CaseSha256).Distinct(StringComparer.Ordinal).Count()!=selectedProfiles.Length)throw new CaseControlException(503,"CONTROL.SUPERVISION.REQUIRED","Normal control requires backend-selected resource profiles and owned preparation.");
        foreach(var entry in configuration.Cases)
        {
            var selected=selectedProfiles.SingleOrDefault(p=>p.CaseSha256==entry.CaseSha256)??throw new SupervisionException("SUPERVISION.CASE_NOT_SELECTED");
            var manifest=StrictControlJson.Parse(await ReadPinned(entry.CaseManifest));if(manifest["resourceProfile"]?["sha256"]?.GetValue<string>()!=selected.ResourceProfile.Sha256)throw new SupervisionException("SUPERVISION.PROFILE_NOT_CASE_PIN");
            _=SupervisionProfile.Read(await ReadPinned(selected.ResourceProfile),selected.ResourceProfile.Sha256);
        }
    }
    if(args[0]=="inspect")
    {
        var resolvedLegacy=legacy.DispositionResolutions.Where(row=>row.Trusted).Select(row=>row.OperationId).ToHashSet();
        Console.WriteLine(JsonSerializer.Serialize(new{Version=2,LegacyScope=legacy.Scope,LegacyInventoryComplete=legacy.Complete,LegacyOperations=legacy.Operations.Count,
            LegacyReservedOperationIds=legacy.ReservedOperations.Count,LegacyRowsRequiringClosure=legacy.Operations.Count(row=>row.BlocksFreshStart&&!resolvedLegacy.Contains(row.Receipt.OperationId)),
            LegacyFrozenInputsRequiringDisposition=legacy.ReservedOperations.Count(row=>row.Reason=="FrozenPreparedInputNotProvenAccepted"&&!resolvedLegacy.Contains(row.OperationId)),
            LegacyTrustedDispositionResolutions=resolvedLegacy.Count,LegacyFreshStartGateSatisfied=legacy.Complete&&!legacy.HasUnresolvedObligations,KnownCases=configuration.Cases.Length,
            NormalWorkerProtocolSupported=workerConfigured,OwnedResourceBackendConfigured=configuration.OwnedResources is not null,CompleteNormalEffectCoverage=false,BootstrapPackageReady=bootstrapPackageReady,TradingAuthorized=false,ControllerStarted=false,OwnedResourcePreparationRequired=true}));return 0;
    }
    if(args[0]=="verify-case")
    {
        foreach(var entry in configuration.Cases)
        {
            var proof=await catalog.VerifyAsync(new(){["schemaVersion"]=2,["caseSha256"]=entry.CaseSha256},default);
            Console.WriteLine(JsonSerializer.Serialize(new{Status="QualifiedCaseCatalogVerified",entry.CaseSha256,proof.ResolvedCaseSha256,proof.QualificationSha256,LegacyInventoryComplete=legacy.Complete,NormalWorkerProtocolSupported=workerConfigured,TradingAuthorized=false,ControllerStarted=false}));
        }
        return 0;
    }
    if(workerConfigured&&!bootstrapPackageReady)throw new CaseControlException(503,"CONTROL.PACKAGE.BOOTSTRAP_NOT_QUALIFIED","W13a requires W04/W05 source contracts and W10a supervision before normal worker deployment.");
    RequirePrivateCapabilityFile(configuration.CapabilityFile.Path);
    var capability=System.Text.Encoding.ASCII.GetString(await ReadPinned(configuration.CapabilityFile)).Trim();
    var authorization=new ControlCapabilityAuthorization(capability,[ControlPermission.Read,ControlPermission.Start,ControlPermission.Stop,ControlPermission.Reset,ControlPermission.Recover,ControlPermission.Report]);
    var store=VersionedControlStore.Open(configuration.NamespaceRoot,legacy);
    using var lease=store.AcquireOwner(configuration.ControllerId,configuration.ExpectedOwnerEpoch);
    using var supervision=workerConfigured?new PersistedControlSupervision(configuration.NamespaceRoot,configuration.TrustedResourceProfiles!,()=>store.RequireCurrent(lease)):null;
    await using var resources=configuration.NormalWorker is{} configured&&configuration.OwnedResources is{} resourceConfig?await OwnedResourceHostComposition.CreateAsync(store,lease,configuration.NamespaceRoot,configured,configuration.Cases,resourceConfig,supervision!):null;
    IWorkerV2LaunchFactory? launch=resources?.Factory;
    await using var normalWorker=launch is not null?new ProcessCaseControlWorkerBoundary(store,lease,launch):null;
    ICaseControlWorkerBoundary boundary=normalWorker is null?new UnavailableNormalWorkerBoundary():normalWorker;
    var controller=new CaseController(store,lease,catalog,boundary,authorization,supervision:supervision);
    var builder=WebApplication.CreateSlimBuilder(new WebApplicationOptions{EnvironmentName="BacktestingControl",Args=[]});builder.Configuration.Sources.Clear();builder.Logging.ClearProviders();builder.WebHost.ConfigureKestrel(server=>{server.Limits.MaxRequestBodySize=65536;server.Listen(IPAddress.Loopback,configuration.Port);});
    await using var application=builder.Build();application.MapCaseControlV2(controller,authorization,store);
    using var observationCancellation=new CancellationTokenSource();
    var observation=normalWorker is null?Task.CompletedTask:NormalWorkerCompletionObserver.RunAsync(store,lease,controller,normalWorker,capability,observationCancellation.Token,supervision);
    var monitor=supervision is null||launch is null?null:new ControlSupervisionMonitor(store,lease,controller,supervision,new AuthenticatedWorkerProgressSource(launch,lease.ControllerId,lease.Epoch),capability);
    var monitoring=monitor?.RunAsync(observationCancellation.Token)??Task.CompletedTask;
    var driver=normalWorker is null?null:new ControlHostAttemptDriver(store,lease,controller,capability);
    using var stoppingRegistration=application.Lifetime.ApplicationStopping.Register(()=>driver?.RequestStop());
    var driving=driver?.RunAsync(observationCancellation.Token)??Task.CompletedTask;
    _=observation.ContinueWith(_=>application.Lifetime.StopApplication(),CancellationToken.None,TaskContinuationOptions.OnlyOnFaulted,TaskScheduler.Default);
    _=monitoring.ContinueWith(_=>application.Lifetime.StopApplication(),CancellationToken.None,TaskContinuationOptions.OnlyOnFaulted,TaskScheduler.Default);
    _=driving.ContinueWith(_=>application.Lifetime.StopApplication(),CancellationToken.None,TaskContinuationOptions.OnlyOnFaulted,TaskScheduler.Default);
    Console.WriteLine(workerConfigured?"Started version-two control with the selected normal worker package. Each attempt still requires genuine owned W04 preparation.":"Started version-two administrative control only; no normal worker package is selected.");
    try{await application.RunAsync();}
    finally
    {
        try
        {
            if(driver is not null){var active=store.Read().State.Deserialize<CaseControlState>(WorkerBridgeFiles.Json)?.Current;var reserve=active is null?30:supervision?.Find(active.RunId,active.Generation)?.Owner.Profile.CleanupReserveSeconds??30;await driver.StopOwnedAttemptAsync().WaitAsync(TimeSpan.FromSeconds(reserve));}
        }
        finally
        {
            observationCancellation.Cancel();
            foreach(var task in new[]{observation,driving,monitoring})try{await task;}catch(OperationCanceledException)when(observationCancellation.IsCancellationRequested){}
        }
    }
    return 0;
}
catch(Exception error)when(error is IOException or ArgumentException or JsonException or InvalidOperationException or UnauthorizedAccessException)
{
    Console.Error.WriteLine(JsonSerializer.Serialize(new{Status="Rejected",Code=error is ControlStoreException store?store.Code:error is CaseControlException control?control.Code:"CONTROL.HOST.CONFIGURATION_OR_OWNER_UNAVAILABLE"}));return 2;
}

static async Task<byte[]> ReadPinned(ControlPinnedFile pin)
{
    if(!Path.IsPathFullyQualified(pin.Path)||pin.Sha256 is not{Length:64}||!pin.Sha256.All(char.IsAsciiHexDigitLower))throw new ArgumentException("Explicit pinned runtime file required.");
    for(var path=Path.GetFullPath(pin.Path);!string.IsNullOrEmpty(path);path=Path.GetDirectoryName(path))if((Directory.Exists(path)||File.Exists(path))&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new ArgumentException("Linked runtime inputs are forbidden.");
    await using var stream=new FileStream(pin.Path,FileMode.Open,FileAccess.Read,FileShare.Read);if(stream.Length is <1 or >16777216)throw new ArgumentException("Runtime input exceeds its finite bound.");
    var bytes=new byte[(int)stream.Length];await stream.ReadExactlyAsync(bytes);
    if(Convert.ToHexStringLower(SHA256.HashData(bytes))!=pin.Sha256)throw new ArgumentException("Pinned runtime input changed.");return bytes;
}

static void RejectLinks(string input)
{
    for(var path=Path.GetFullPath(input);!string.IsNullOrEmpty(path);path=Path.GetDirectoryName(path))
        if((Directory.Exists(path)||File.Exists(path))&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new ArgumentException("Linked runtime inputs are forbidden.");
}
static void RequirePrivateCapabilityFile(string path)
{
    RejectLinks(path);
    if(OperatingSystem.IsWindows())
    {
        var allowed=new HashSet<string>([WindowsIdentity.GetCurrent().User!.Value,new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null).Value],StringComparer.Ordinal);
        var security=new FileInfo(path).GetAccessControl();
        foreach(FileSystemAccessRule rule in security.GetAccessRules(true,true,typeof(SecurityIdentifier)))
            if(rule.AccessControlType==AccessControlType.Allow&&(rule.FileSystemRights&FileSystemRights.ReadData)!=0&&!allowed.Contains(rule.IdentityReference.Value))throw new ArgumentException("The control capability file must be readable only by the current account and SYSTEM.");
    }
    else if((File.GetUnixFileMode(path)&(UnixFileMode.GroupRead|UnixFileMode.GroupWrite|UnixFileMode.OtherRead|UnixFileMode.OtherWrite))!=0)throw new ArgumentException("The control capability file must be private to its owner.");
}

public sealed record HostConfiguration(int Version,string NamespaceRoot,Guid ControllerId,long ExpectedOwnerEpoch,int Port,
    ControlPinnedFile LegacyInventory,ControlPinnedFile CapabilityFile,ControlCaseCatalogEntry[] Cases,ControlPinnedFile[]? TrustedLegacyClosureAttestations=null,
    NormalWorkerBackendConfiguration? NormalWorker=null,OwnedResourceHostConfiguration? OwnedResources=null,ControlResourceSelection[]? TrustedResourceProfiles=null);
