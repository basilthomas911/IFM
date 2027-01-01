using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseContracts;

public sealed class DailyFileReplayBindingTests
{
    static RuntimeBindingRequest Request()=>new(Guid.NewGuid(),2,new('a',64),new('b',32),Path.Combine(Path.GetTempPath(),"ifm-w04-component-"+Guid.NewGuid().ToString("N")),"127.0.0.1",15432,"nats://127.0.0.1:14222","pg-private","nats-private","emulator-account");
    static (DailyFileReplayInputContract Contract,NormalReplayInvocationScalars Normal) Fixture()
    {
        var request=Request();var op=Guid.NewGuid();var identity=new AcceptedReplayBindingIdentity(op,new('c',64),new('d',64),new('e',64),request.RequestSha256);
        // Minimal contract fixture, deliberately not portable coverage or runtime ownership proof.
        var envelope=new CompiledReplayEnvelope(null!,request,request.Validate(),new(){["ValueDate"]="2026-11-04"},new(){["CaseData"]=new JsonObject{["Funding"]=new JsonObject{["InitialCapitalUsd"]=50000m}}},new(){["PackageSha256"]=identity.CaseSha256,["ResolvedCaseSha256"]=identity.SchemaResolvedSha256},null,true);
        var contract=DailyFileReplayInputContract.Create(envelope,identity);
        var normal=new NormalReplayInvocationScalars(1,request.RunId,request.Generation,op,request.InfrastructureInstance,"Reset",new('f',64),envelope.DatasetSha256,envelope.PresetSha256,new(2026,11,4),new(2026,11,4),50000,new('9',64),contract.Targets.MutableDirectory,Path.Combine(contract.Targets.InputDirectory,"source.json"),Path.Combine(contract.Targets.InputDirectory,"preset.json"),Path.Combine(request.StateRoot,"generations",contract.Targets.NamespaceKey+".json"));
        return(contract,normal);
    }
    [Fact]public void Exact_normal_profile_is_explicit_no_CQL_and_does_not_create_resources(){var r=Request();var targets=DailyFileReplayEnvironmentProfile.Require(r);Assert.Equal(r.Validate(),targets);Assert.Equal("NotSelected.FileReplay",DailyFileReplayEnvironmentProfile.ScyllaSelection);Assert.False(Directory.Exists(r.StateRoot));}
    [Theory][InlineData("localhost",15432,"nats://127.0.0.1:14222")][InlineData("127.0.0.1",17432,"nats://127.0.0.1:14222")][InlineData("127.0.0.1",15432,"nats://127.0.0.1:14223")][InlineData("127.0.0.1",15432,"nats://localhost:14222")]
    public void Unimplemented_alternate_endpoints_fail_before_files_or_resource_effects(string pg,int port,string nats){var r=Request() with{PostgresHost=pg,PostgresPort=port,NatsUrl=nats};Assert.Equal("BIND.UNIMPLEMENTED_ENDPOINT",Assert.Throws<CaseContractException>(()=>DailyFileReplayEnvironmentProfile.Require(r)).Code);Assert.False(Directory.Exists(r.StateRoot));}
    [Fact]public void Codec_derived_binary_paths_keep_hash_identity_and_required_Windows_extensions(){var hash=new string('a',64);Assert.Equal("artifacts/"+hash+".dll",ReplayArtifactRuntimePath.Relative(hash,"Binary.Dll.v1"));Assert.Equal("artifacts/"+hash+".exe",ReplayArtifactRuntimePath.Relative(hash,"Binary.Exe.v1"));Assert.Equal("artifacts/"+hash,ReplayArtifactRuntimePath.Relative(hash,"DBN.Mbp10.v3"));Assert.Throws<CaseContractException>(()=>ReplayArtifactRuntimePath.Relative("../foreign","Binary.Dll.v1"));}
    [Fact]public void Normal_and_submitted_fingerprints_remain_distinct_while_exact_normal_scalar_binding_succeeds(){var f=Fixture();Assert.NotEqual(f.Contract.Identity.SubmittedRequestSha256,f.Normal.NormalRequestSha256);f.Contract.RequireNormalInvocation(f.Normal,new('f',64),new('9',64));}
    [Theory][InlineData("run")][InlineData("generation")][InlineData("operation")][InlineData("source")][InlineData("preset")][InlineData("capital")][InlineData("date")][InlineData("stage")][InlineData("normalFingerprint")][InlineData("target")]
    public void Foreign_normal_identity_or_economics_cannot_bind_to_an_accepted_case(string field)
    {
        var f=Fixture();var changed=field switch{"run"=>f.Normal with{RunId=Guid.NewGuid()},"generation"=>f.Normal with{Generation=3},"operation"=>f.Normal with{OperationId=Guid.NewGuid()},"source"=>f.Normal with{SourceManifestSha256=new('0',64)},"preset"=>f.Normal with{StrategyPresetSha256=new('0',64)},"capital"=>f.Normal with{InitialCapitalUsd=50001},"date"=>f.Normal with{StartDate=new(2026,11,5)},"stage"=>f.Normal with{Stage="Replaying"},"normalFingerprint"=>f.Normal with{NormalRequestSha256=f.Contract.Identity.SubmittedRequestSha256},_=>f.Normal with{TargetRegistrySha256=new('0',64)}};
        Assert.Equal("BIND.NORMAL_INVOCATION_IDENTITY",Assert.Throws<CaseContractException>(()=>f.Contract.RequireNormalInvocation(changed,new('f',64),new('9',64))).Code);
    }
    [Fact]public void Exact_owned_paths_and_normal_run_key_metadata_are_required(){var f=Fixture();Assert.Throws<CaseContractException>(()=>f.Contract.RequireNormalInvocation(f.Normal with{SourceManifestPath=Path.Combine(Path.GetTempPath(),"foreign-source.json")},new('f',64),new('9',64)));Assert.Throws<CaseContractException>(()=>f.Contract.RequireNormalInvocation(f.Normal with{GenerationMetadataPath=Path.Combine(f.Contract.Targets.MutableDirectory,"generation.json")},new('f',64),new('9',64)));}
}
