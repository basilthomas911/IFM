using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;

namespace TomasAI.IFM.Application.Backtesting.CaseControl.Hosting;

/// <summary>Backend package selection. W04 supplies an authentic, freshly owned per-attempt plan; HTTP cannot supply paths.</summary>
public sealed record NormalWorkerBackendConfiguration(int Version,string RuntimeStateRoot,string InfrastructureInstance,
    string PreparedPlansDirectory,WorkerPinnedFile Executable,WorkerPinnedFile Assembly,WorkerPinnedFile PackageManifest,
    string LegacyTrustSha256,WorkerConfigurationFiles? ConfigurationFiles=null);

/// <summary>Retains the exact normal preparation result. It never fabricates resource grants, migrates trading state or launches.</summary>
public sealed class RetainedNormalWorkerLaunchFactory : IWorkerV2LaunchFactory
{
    readonly VersionedControlStore store;readonly ControlStoreOwnerLease owner;readonly NormalWorkerBackendConfiguration configuration;
    readonly string controlNamespace;
    readonly IReadOnlyDictionary<string,ControlCaseCatalogEntry> cases;
    public RetainedNormalWorkerLaunchFactory(VersionedControlStore store,ControlStoreOwnerLease owner,string controlNamespace,NormalWorkerBackendConfiguration configuration,
        IReadOnlyList<ControlCaseCatalogEntry>? cases=null)
    {
        this.store=store;this.owner=owner;this.controlNamespace=Path.GetFullPath(controlNamespace);this.configuration=configuration;
        this.cases=(cases??[]).ToDictionary(row=>row.CaseSha256,StringComparer.Ordinal);
        if(configuration.Version!=2||!Path.IsPathFullyQualified(controlNamespace)||!Path.IsPathFullyQualified(configuration.RuntimeStateRoot)
            ||!Path.IsPathFullyQualified(configuration.PreparedPlansDirectory)||configuration.InfrastructureInstance is not {Length:32}
            ||!configuration.InfrastructureInstance.All(char.IsAsciiHexDigitLower)||!WorkerBridgeFiles.IsHash(configuration.LegacyTrustSha256))
            throw new ArgumentException("Explicit version-two normal backend ownership and package selection required.");
        foreach(var path in new[]{controlNamespace,configuration.RuntimeStateRoot,configuration.PreparedPlansDirectory})WorkerBridgeFiles.RequireNoLinks(path);
    }
    public async Task<WorkerV2LaunchPlan> PrepareAsync(ControlAttemptAddress address,JsonObject submittedInputs,CancellationToken token)
    {
        var fence=new ControllerEffectFence(store,owner);fence.Require(address,"Prepare");var expected=Layout(address);
        if(File.Exists(Path.Combine(expected.Invocation.ProtocolDirectory,"permanent-seal.json")))WorkerBridgeFiles.Fail("WORKER.BRIDGE.PERMANENTLY_SEALED");
        var path=PreparedPath(address);
        if(!File.Exists(path))WorkerBridgeFiles.Fail("WORKER.PREPARATION.W04_OWNED_RESOURCES_REQUIRED");
        var plan=await WorkerBridgeFiles.ReadAsync<WorkerV2LaunchPlan>(path,token);fence.Require(address,"Prepare");
        ValidateSelection(address,plan);
        _=WorkerRuntimePackageInventory.ReadAndVerify(plan.PackageManifest,requireBootstrapReady:true,cancellation:token);
        var current=Current(address);
        if(CanonicalInput(submittedInputs)!=CanonicalInput(current.SubmittedInputs)||plan.Invocation.ControllerId!=owner.ControllerId||plan.Invocation.ControllerEpoch!=owner.Epoch)
            WorkerBridgeFiles.Fail("WORKER.PREPARATION.ACCEPTED_INPUT_OR_OWNER_MISMATCH");
        foreach(var pin in new[]{plan.Executable,plan.Assembly,plan.PackageManifest,plan.Invocation.NormalInvocation,plan.Invocation.SourceManifest,
            plan.Invocation.StrategyPreset,plan.Invocation.TargetManifest,plan.Invocation.GenerationMetadata})await WorkerBridgeFiles.VerifyPinAsync(pin,token);
        if(plan.Invocation.PreparedHistoryPathBindings is not {} history)WorkerBridgeFiles.Fail("WORKER.PREPARATION.HISTORY_BINDING_REQUIRED");
        await WorkerBridgeFiles.VerifyPinAsync(plan.Invocation.PreparedHistoryPathBindings!,token);
        if(configuration.ConfigurationFiles is not {} files||plan.Invocation.ConfigurationFiles!=files)WorkerBridgeFiles.Fail("WORKER.PREPARATION.PINNED_CONFIGURATION_REQUIRED");
        await WorkerBridgeFiles.VerifyPinAsync(configuration.ConfigurationFiles!.Application,token);
        await WorkerBridgeFiles.VerifyPinAsync(configuration.ConfigurationFiles.Development,token);
        _=await WorkerBridgeFiles.CapabilityHashAsync(plan.Invocation.CapabilityFile,token);
        await RequirePortableBindingAsync(current,plan,token);
        // The actual normal worker additionally checks its normal payload fingerprint, target marker and grants before Core DI.
        fence.Require(address,"Prepare");
        await WorkerBridgeFiles.WriteImmutableAsync(RetainedPath(address),plan,token);fence.Require(address,"Prepare");return plan;
    }
    public async Task<WorkerV2LaunchPlan> ResolveAsync(ControlAttemptAddress address,CancellationToken token)
    {
        store.RequireCurrent(owner);_=Current(address);var path=RetainedPath(address);
        // A layout with zero-byte, zero-hash unavailable inputs is only for sealing a never-prepared attempt. Start verifies every pin.
        if(!File.Exists(path))return Layout(address);
        var plan=await WorkerBridgeFiles.ReadAsync<WorkerV2LaunchPlan>(path,token);store.RequireCurrent(owner);ValidateSelection(address,plan);return plan;
    }
    public Task ResetOwnedAsync(ControlAttemptAddress address,CancellationToken token)
    {
        new ControllerEffectFence(store,owner).Require(address,"ResetFresh");token.ThrowIfCancellationRequested();
        return Task.FromException(new CaseControlException(503,"WORKER.RESET.W04_OWNER_REQUIRED","W04 must retire exact owned resources and retain originals before reset can complete."));
    }
    ControlAttempt Current(ControlAttemptAddress address)
    {
        store.RequireCurrent(owner);var current=store.Read().State.Deserialize<CaseControlState>(WorkerBridgeFiles.Json)?.Current;
        if(current is null||current.RunId!=address.RunId||current.Generation!=address.Generation||current.SubmittedRequestSha256!=address.SubmittedRequestSha256||current.ResolvedCaseSha256!=address.ResolvedCaseSha256)
            WorkerBridgeFiles.Fail("WORKER.PREPARATION.ATTEMPT_FENCED");return current!;
    }
    WorkerV2LaunchPlan Layout(ControlAttemptAddress address)
    {
        var current=Current(address);var key=WorkerBridgeFiles.Hash(Encoding.UTF8.GetBytes(configuration.InfrastructureInstance+":"+address.RunId.ToString("N")+":"+address.Generation.ToString(CultureInfo.InvariantCulture)))[..32];
        var mutable=Path.Combine(configuration.RuntimeStateRoot,"runs",key);var protocol=Path.Combine(mutable,"protocol");
        WorkerPinnedFile Missing(string file)=>new(Path.Combine(mutable,file),0,new string('0',64));
        using var process=Process.GetCurrentProcess();var executable=process.MainModule!.FileName;
        var identity=new WorkerProcessIdentity(process.Id,process.StartTime.ToUniversalTime().Ticks,executable,WorkerBridgeFiles.Hash(File.ReadAllBytes(executable)));
        var workerToken=new Guid(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("IFM.WorkerV2:"+address.RunId.ToString("N")+":"+address.Generation.ToString(CultureInfo.InvariantCulture))).AsSpan(0,16));
        var invocation=new WorkerV2Invocation(2,address.RunId,address.Generation,owner.ControllerId,owner.Epoch,workerToken,current.StartOperationId,
            address.SubmittedRequestSha256,address.ResolvedCaseSha256,controlNamespace,store.Read().LegacyInventorySha256,configuration.LegacyTrustSha256,
            identity,Missing("normal-invocation.json"),configuration.Assembly,Missing("inputs/source.json"),Missing("inputs/preset.json"),Missing("target.json"),Missing("generation.json"),
            mutable,protocol,Path.Combine(protocol,"capability"),Path.Combine(protocol,"worker-ownership.json"),RuntimeStateRoot:configuration.RuntimeStateRoot,ConfigurationFiles:configuration.ConfigurationFiles,RuntimePackageManifest:configuration.PackageManifest);
        return new(2,invocation,Path.Combine(protocol,"invocation.json"),configuration.Executable,configuration.Assembly,configuration.PackageManifest);
    }
    void ValidateSelection(ControlAttemptAddress address,WorkerV2LaunchPlan plan)
    {
        var expected=Layout(address);var a=plan.Invocation;var e=expected.Invocation;
        if(plan.Version!=2||a.Version!=2||a.ExecutionMode!=WorkerV2ExecutionMode.NormalApplication||a.RunId!=address.RunId||a.Generation!=address.Generation
            ||a.SubmittedRequestSha256!=address.SubmittedRequestSha256||a.ResolvedCaseSha256!=address.ResolvedCaseSha256||a.WorkerToken!=e.WorkerToken
            ||a.StartOperationId!=e.StartOperationId||a.LegacyInventorySha256!=e.LegacyInventorySha256||a.LegacyTrustSha256!=e.LegacyTrustSha256
            ||plan.Executable!=configuration.Executable||plan.Assembly!=configuration.Assembly||plan.PackageManifest!=configuration.PackageManifest||a.WorkerAssembly!=configuration.Assembly||a.ConfigurationFiles!=configuration.ConfigurationFiles||a.RuntimePackageManifest!=configuration.PackageManifest)
            WorkerBridgeFiles.Fail("WORKER.PREPARATION.PACKAGE_OR_ATTEMPT_MISMATCH");
        foreach(var pair in new[]{(plan.InvocationPath,expected.InvocationPath),(a.MutableDirectory,e.MutableDirectory),(a.ProtocolDirectory,e.ProtocolDirectory),
            (a.CapabilityFile,e.CapabilityFile),(a.WorkerOwnershipPath,e.WorkerOwnershipPath),(a.ControlNamespace,e.ControlNamespace),(a.RuntimeStateRoot!,e.RuntimeStateRoot!)})
            if(!Path.IsPathFullyQualified(pair.Item1)||!string.Equals(Path.GetFullPath(pair.Item1),Path.GetFullPath(pair.Item2),StringComparison.OrdinalIgnoreCase))WorkerBridgeFiles.Fail("WORKER.PREPARATION.OWNED_LAYOUT_MISMATCH");
        foreach(var pin in new[]{a.NormalInvocation,a.SourceManifest,a.StrategyPreset,a.TargetManifest,a.GenerationMetadata})WorkerBridgeFiles.Owned(a.MutableDirectory,pin.Path);
        if(a.PreparedHistoryPathBindings is{} history)WorkerBridgeFiles.Owned(a.MutableDirectory,history.Path);
    }
    string PreparedPath(ControlAttemptAddress a)=>Path.Combine(configuration.PreparedPlansDirectory,a.RunId.ToString("N")+"-"+a.Generation.ToString(CultureInfo.InvariantCulture)+".json");
    string RetainedPath(ControlAttemptAddress a)=>Path.Combine(Layout(a).Invocation.ProtocolDirectory,"retained-launch-plan.json");
    async Task RequirePortableBindingAsync(ControlAttempt current,WorkerV2LaunchPlan plan,CancellationToken token)
    {
        var caseHash=current.SubmittedInputs["caseSha256"]?.GetValue<string>();
        var selected=cases.GetValueOrDefault(caseHash??"");
        if(caseHash is null||selected is null||selected.QualifiedResolved.Sha256!=current.ResolvedCaseSha256)
            WorkerBridgeFiles.Fail("WORKER.PREPARATION.QUALIFIED_CASE_BINDING_REQUIRED");
        var root=Path.Combine(plan.Invocation.MutableDirectory,"inputs");
        if(!string.Equals(Path.GetFullPath(plan.Invocation.SourceManifest.Path),Path.Combine(root,"source.json"),StringComparison.OrdinalIgnoreCase)
            ||!string.Equals(Path.GetFullPath(plan.Invocation.StrategyPreset.Path),Path.Combine(root,"preset.json"),StringComparison.OrdinalIgnoreCase))
            WorkerBridgeFiles.Fail("WORKER.PREPARATION.NORMAL_INPUT_BINDING_MISMATCH");
        var receipt=await WorkerBridgeFiles.ReadAsync<JsonObject>(Path.Combine(root,"runtime-bindings.json"),token);
        var completion=await WorkerBridgeFiles.ReadAsync<JsonObject>(Path.Combine(root,"materialization-complete.json"),token);
        if(receipt["Version"]?.GetValue<int>()!=1||receipt["PackageSha256"]?.GetValue<string>()!=caseHash
            ||receipt["ResolvedCaseSha256"]?.GetValue<string>()!=selected!.SchemaResolved.Sha256||receipt["CoverageValidated"]?.GetValue<bool>()!=true
            ||receipt["DatasetSha256"]?.GetValue<string>()!=plan.Invocation.SourceManifest.Sha256||receipt["PresetSha256"]?.GetValue<string>()!=plan.Invocation.StrategyPreset.Sha256
            ||completion["Complete"]?.GetValue<bool>()!=true)WorkerBridgeFiles.Fail("WORKER.PREPARATION.PORTABLE_BINDING_UNQUALIFIED");
        foreach(var row in new[]{receipt,completion})
            if(row["RunId"]?.GetValue<Guid>()!=current.RunId||row["Generation"]?.GetValue<long>()!=current.Generation
                ||row["RequestSha256"]?.GetValue<string>()!=current.SubmittedRequestSha256||row["InfrastructureInstance"]?.GetValue<string>()!=configuration.InfrastructureInstance
                ||row["PackageSha256"]?.GetValue<string>()!=caseHash)WorkerBridgeFiles.Fail("WORKER.PREPARATION.PORTABLE_BINDING_FOREIGN");
        var coverage=await WorkerBridgeFiles.ReadAsync(selected!.CoverageReceipt.Path,token);
        if(WorkerBridgeFiles.Hash(coverage)!=selected.CoverageReceipt.Sha256||receipt["CoverageReceipt"] is not JsonObject embedded
            ||CanonicalInput(embedded)!=CanonicalInput(StrictControlJson.Parse(coverage)))WorkerBridgeFiles.Fail("WORKER.PREPARATION.COVERAGE_RECEIPT_MISMATCH");
    }
    static string CanonicalInput(JsonObject value)=>TomasAI.IFM.Application.Backtesting.CaseContracts.CanonicalJson.Hash(value);
}
