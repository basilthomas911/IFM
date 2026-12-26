using TomasAI.IFM.Domain.Reference.ParameterSets.Preparation.Query;
using TomasAI.IFM.Domain.Reference.ParameterSets.Preparation.Query.Actor;
using NSubstitute;
using TomasAI.IFM.Domain.Reference.ParameterSets.Query;
using TomasAI.IFM.Domain.Reference.ParameterSets.Query.Actor;
using Microsoft.Extensions.Logging.Abstractions;
using System.Security.Cryptography;
using Ifm.SnapshotPreparedHistoryNormalRoot;
using Ifm.SnapshotPreparedHistoryOwner;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.ParameterSets.Model;
public sealed class MetadataPolicyTests
{
 [Fact] public void Actual_default_policy_reproduces_first_read_denial_in_Backtesting_even_when_enabled()
 { var p=new SingleUserDevelopmentParameterAccessPolicy("Backtesting",true);var e=Assert.Throws<UnauthorizedAccessException>(()=>p.Demand(ParameterCapability.Read));Assert.Contains("PARAM.DEVELOPMENT_ACCESS_DISABLED",e.Message); }
 [Fact] public async Task Normal_typed_first_read_reproduces_original_Backtesting_rejection_before_database(){var context=Substitute.For<IParameterSetQueryContext>();context.AccessPolicy.Returns(new SingleUserDevelopmentParameterAccessPolicy("Backtesting",true));var e=await Assert.ThrowsAsync<UnauthorizedAccessException>(async()=>await new GetParameterSetStateQuery{SetId=Guid.NewGuid()}.ExecuteAsync(context,NullLogger<ParameterSetQueryActor>.Instance,default));Assert.Equal("PARAM.DEVELOPMENT_ACCESS_DISABLED",e.Message);_ = context.DidNotReceive().ConfigurationDb;}
 [Fact] public void Development_policy_remains_unchanged(){var p=new SingleUserDevelopmentParameterAccessPolicy("Development",true);p.Demand(ParameterCapability.Read);p.Demand(ParameterCapability.Retire);}
 [Fact] public async Task Owned_metadata_requires_actual_current_frame_and_original_source_owner()
 {
  var dir=Path.Combine(Path.GetTempPath(),"ifm-metadata-policy-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);var file=Path.Combine(dir,"original.bin");var data=new byte[8192];File.WriteAllBytes(file,data);var run=Guid.NewGuid();
  var p=new SupervisionProfile(new('a',64),"ReadonlySource.Component",120,30,10,30,5,10,10,10,32,1048576,4,4294967296,2,104857600,10485760,10485760,10485760,100,1048576,100,new(1,1,100,1000,2,2,100,200,1048576,65536),100,100);
  using var owner=new AttemptSupervisor(p,AttemptBudgetIdentity.Create(Guid.NewGuid(),new('b',64),DateTimeOffset.UtcNow,p).BindRun(run,1),_=>{});
  try{
   var clock=new ReplayTimeProvider(DateTimeOffset.UtcNow,new(run,1));var barrier=new ReplayCausalBarrier(clock.Identity);var causal=new ReplayCausalWorkRegistry(clock,barrier,100,8);causal.RequireFrames();
   var recipe=new PreparedReadOnlySourceRecipe(1,"NormalPreparedHistory.ReadOnlyOriginals.v1",[new(file,data.Length,Convert.ToHexStringLower(SHA256.HashData(data)))],data.Length,data.Length,1,131072,1048576,false,false,false);
   await using var held=await PreparedReadOnlySourceScope.OpenAsync(recipe,run,1,clock.WorkerGenerationId,owner,default);
   var request=new RuntimeBindingRequest(run,1,new('c',64),new('d',32),dir,"127.0.0.1",15432,"nats://127.0.0.1:14222","pg","nats","Backtesting");
   var policy=new OwnedPreparationParameterAccessPolicy(owner,clock,causal,held,request);var context=Substitute.For<IParameterSetQueryContext>();context.AccessPolicy.Returns(policy);var query=new GetParameterSetStateQuery{SetId=Guid.Empty};
   Assert.Throws<UnauthorizedAccessException>(()=>policy.Demand(ParameterCapability.Read));
   var root=barrier.BeginFrame(clock.Identity,1);using(causal.EnterRoot(root)){
    var normalError=await Assert.ThrowsAsync<ArgumentException>(async()=>await query.ExecuteAsync(context,NullLogger<ParameterSetQueryActor>.Instance,default));Assert.Equal("PARAM.IDENTITY_INVALID",normalError.Message);
    var preparationContext=Substitute.For<IParameterPreparationQueryContext>();preparationContext.AccessPolicy.Returns(policy);var prepError=await Assert.ThrowsAsync<InvalidOperationException>(async()=>await new GetParameterCommandEvidenceQuery().ExecuteAsync(preparationContext,NullLogger<ParameterPreparationQueryActor>.Instance,default));Assert.Equal("PARAM.PREPARATION_INVALID",prepError.Message);_ = preparationContext.DidNotReceive().ConfigurationDb;
    foreach(var cap in new[]{ParameterCapability.Read,ParameterCapability.Author,ParameterCapability.Publish,ParameterCapability.Assign})policy.Demand(cap);
    Assert.Throws<UnauthorizedAccessException>(()=>policy.Demand(ParameterCapability.Retire));Assert.Throws<UnauthorizedAccessException>(()=>policy.Demand((ParameterCapability)0));
    Assert.Throws<InvalidDataException>(()=>new OwnedPreparationParameterAccessPolicy(owner,clock,causal,held,request with{RunId=Guid.NewGuid()}));
    var foreign=new ReplayTimeProvider(DateTimeOffset.UtcNow,clock.Identity);Assert.Throws<InvalidDataException>(()=>new OwnedPreparationParameterAccessPolicy(owner,foreign,causal,held,request));
    root.CompleteAfterDurableEffectsRegistered();Assert.Throws<UnauthorizedAccessException>(()=>policy.Demand(ParameterCapability.Read));
   }
   Assert.Throws<UnauthorizedAccessException>(()=>policy.Demand(ParameterCapability.Read));owner.SealAdmission();Assert.Throws<SupervisionException>(()=>policy.Demand(ParameterCapability.Read));Assert.True(await owner.JoinAsync());
  }finally{Directory.Delete(dir,true);}
 }
}


