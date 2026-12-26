using System.Security.Cryptography;
using Ifm.SnapshotFinancialCausality;
using Ifm.SnapshotFinancialNormalRoot;
using Ifm.SnapshotFinancialOwnedInvocation;
using Ifm.SnapshotPreparedHistoryOwner;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed class FinancialMetadataCapabilityTests
{
 [Fact]public async Task Original_causal_startup_metadata_is_finite_and_real_business_start_closes_writes()
 {
  var dir=Path.Combine(Path.GetTempPath(),"ifm-financial-metadata-component-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);var file=Path.Combine(dir,"original.bin");var bytes=new byte[8192];File.WriteAllBytes(file,bytes);var run=Guid.NewGuid();var generation=Guid.NewGuid();
  var p=new SupervisionProfile(new('a',64),"ControlledMetadataOnly",120,30,10,20,10,10,10,10,32,1048576,4,268435456,2,104857600,10485760,10485760,10485760,100,1048576,100,new(1,1,100,1000,2,2,100,200,1048576,65536),100,100);using var owner=new AttemptSupervisor(p,AttemptBudgetIdentity.Create(Guid.NewGuid(),new('b',64),DateTimeOffset.UtcNow,p).BindRun(run,1),_=>{});
  try{
   EsDailyNumber N(string n,string unit)=>new(EsDailyNumericType.Int64,unit,"ControlledMetadataOnly",n);FinancialCausalWorkRegistry? work=null;await using var clock=new SnapshotFinancialClock(new("Identity","1","Original.UTC","Scenario.UTC","Physical.Monotonic",N("0","ns"),N("0","ns"),N("1","ratio"),N("1","ratio")),run,generation,new(16,16),ct=>work!.JoinCurrentFrameChildrenAsync(ct),1001);work=new(clock,owner,16,4,32);work.RequireFrames();
   var sourceRecipe=new PreparedReadOnlySourceRecipe(1,"NormalPreparedHistory.ReadOnlyOriginals.v1",[new(file,bytes.Length,Convert.ToHexStringLower(SHA256.HashData(bytes)))],bytes.Length,bytes.Length,1,131072,1048576,false,false,false);await using var held=await PreparedReadOnlySourceScope.OpenAsync(sourceRecipe,run,1,generation,owner,default);var subject=new FinancialOwnedSubject(run,1,generation,Guid.NewGuid(),"ControlledSource","1","2","ControlledAccount","ES20261218");var control=Substitute.For<IFinancialOwnedWorkerControl>();control.RunId.Returns(run);control.Generation.Returns(1);var established=false;control.BusinessAdmissionEstablished.Returns(_=>established);var policy=new FinancialOwnedMetadataPolicy(subject,owner,clock,work,held,control);
   Assert.Throws<UnauthorizedAccessException>(()=>policy.Demand(ParameterCapability.Read));var root=work.BeginFrame(1);using(work.EnterRoot(root)){
    foreach(var cap in new[]{ParameterCapability.Read,ParameterCapability.Author,ParameterCapability.Publish,ParameterCapability.Assign})policy.Demand(cap);Assert.Throws<UnauthorizedAccessException>(()=>policy.Demand(ParameterCapability.Retire));Assert.Throws<UnauthorizedAccessException>(()=>policy.Demand((ParameterCapability)0));
    established=true;foreach(var cap in new[]{ParameterCapability.Author,ParameterCapability.Publish,ParameterCapability.Assign})Assert.Throws<UnauthorizedAccessException>(()=>policy.Demand(cap));policy.Demand(ParameterCapability.Read);owner.SealAdmission();policy.Demand(ParameterCapability.Read);root.CompleteAfterDurableEffectsRegistered();Assert.Throws<UnauthorizedAccessException>(()=>policy.Demand(ParameterCapability.Read));
   }Assert.True(await owner.JoinAsync());
  }finally{Directory.Delete(dir,true);}
 }
}
