using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
public sealed class LaunchAdmissionTests
{
 [Theory][InlineData("component")][InlineData("case")][InlineData("package")][InlineData("effect")][InlineData("profile")][InlineData("clock")][InlineData("source")]public async Task ChangedQualificationOrComponentPackageCannotProvisionResources(string mutation)
 {
  var changedCase=mutation=="case";using var f=new ProfileBindingTests.Fixture();var json=EsDailySnapshotJson.CreateOptions();WorkerPinnedFile Write(string name,object value,bool protocol=false){var path=Path.Combine(f.Root,name);File.WriteAllBytes(path,JsonSerializer.SerializeToUtf8Bytes(value,protocol?WorkerV2Files.Json:json));return new(path,new FileInfo(path).Length,WorkerV2Files.Hash(File.ReadAllBytes(path)));}
  EsDailyNumber N(long x,string u="ns")=>new(EsDailyNumericType.Int64,u,"Component.v1",x.ToString());var mapping=new EsDailyClockMapping("Component.Identity.v1","1","Original.UTC","Scenario.UTC","Physical.Monotonic",N(0),N(0),N(1,"ratio"),N(1,"ratio"));
  var value=new EsDailySnapshotCase{ContentHash="",Provenance=new(),FreshState=new("FreshComponent",f.Manifest.Recipe.RecipeId,"NonExecuting","NoAccount",[],[]),Clock=mapping,Completion=new(N(1000000000),N(100000000),N(100000000),[],[]),CaseId="UnqualifiedLaunch",Profile=EsDailyProfile.SnapshotDecision,EffectPolicy=f.Policy,Snapshots=EsDailySnapshotCapture.Capture(new("Component","Launch",Guid.NewGuid()),null,ProfileBindingTests.Limits)};
  var c=Write("case.json",value);var e=Write("effects.json",f.Policy);var clock=Write("clock.json",value.Clock);var executable=Write("SnapshotWorker.exe",new{NotExecutable=true});
  var package=Write("package.json",new SnapshotConsumedPackageManifest(1,"SnapshotSharedCSharp.v1",f.Manifest.ProfileId,"ComponentOnly",Environment.Version.ToString(),[executable],executable,ImmutableDictionary<string,string>.Empty,System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier),true);
  var root=Path.Combine(f.Root,"controller");var inventory=LegacyControlInventory.Incomplete("Launch component only");var store=VersionedControlStore.Open(root,inventory);using var lease=store.AcquireOwner(Guid.NewGuid(),0);var run=Guid.NewGuid();var operation=Guid.NewGuid();var h=new string('a',64);var expected=changedCase?new string('b',64):c.Sha256;var qualification=SnapshotArtifactAdmission.ValidateAndIdentify(new(c,f.Pin,e,clock,package));var now=DateTimeOffset.UtcNow;
  var state=new CaseControlState(Current:new(run,1,operation,h,expected,qualification,1,lease.Epoch,ControlPhase.Preparing,ControlOutcome.None,ControlReconciliation.NotRequired,ControlWorkerState.NotCreated,ControlEvidenceState.Pending,now,now,now.AddSeconds(10),new()),Effects:[new(Guid.NewGuid(),run,1,lease.Epoch,"Prepare","Pending",now)]);store.Commit(lease,store.Read().Revision,JsonSerializer.SerializeToNode(state,WorkerV2Files.Json)!.AsObject());
  using var budgets=new SnapshotControlSupervision(root,[new(c.Sha256,f.Manifest.Resources)],f.Manifest.Resources,()=>store.RequireCurrent(lease));var called=false;var admitted=new SnapshotPreflightArtifacts(c,f.Pin,e,clock,package);var changed=mutation switch{"package"=>admitted with{Package=Write("changed-package.json",new{Changed=true})},"effect"=>admitted with{EffectPolicy=Write("changed-effect.json",new{Changed=true})},"profile"=>admitted with{Profile=Write("changed-profile.json",new{Changed=true})},"clock"=>admitted with{Clock=Write("changed-clock.json",new{Changed=true})},"source"=>admitted with{SourceArtifacts=[Write("new-source.json",new{Changed=true})]},_=>admitted};var selected=new SnapshotFrozenCaseArtifacts(changed,executable);
  var factory=new SnapshotWorkerLaunchFactory(root,store,lease,inventory,budgets,ProfileBindingTests.Limits,_=>selected,(_,_,_)=>{called=true;throw new Exception("Unexpected resource provision");},(_,_)=>throw new Exception("Unexpected reset"));
  var error=await Assert.ThrowsAsync<InvalidDataException>(()=>factory.PrepareAsync(new(run,1,h,expected,lease.Epoch,operation),new(),default));Assert.Equal(changedCase?"SNAPSHOT.LAUNCH_FACTORY.CASE_CHANGED":mutation=="component"?"SNAPSHOT.PACKAGE.CONTRACT_OR_PROFILE":"SNAPSHOT.LAUNCH_FACTORY.QUALIFICATION_CHANGED",error.Message);Assert.False(called);
 }
}