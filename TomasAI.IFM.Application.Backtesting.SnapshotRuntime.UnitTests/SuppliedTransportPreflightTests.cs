using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
public sealed class SuppliedTransportPreflightTests
{
 static string Repo(){var p=new DirectoryInfo(AppContext.BaseDirectory);while(p is not null&&!Directory.Exists(Path.Combine(p.FullName,"tools","backtesting")))p=p.Parent;return p?.FullName??throw new IOException("Repository required");}
 [Fact]public async Task ActualPreflightRejectsOversizedSnapshotBeforeAnyResourceCallback()
 {
  var repo=Repo();var packageRoot=Path.Combine(repo,".artifacts/sp11a/bootstrap-candidate-v8-20261219T2116064814246Z/worker");var json=EsDailySnapshotJson.CreateOptions();var original=JsonSerializer.Deserialize<EsDailySnapshotCase>(File.ReadAllBytes(Path.Combine(repo,".artifacts/sp10/cases/morning-bull-profit-opening-v3-20261219T201651579930Z/case.json")),json)!;
  using var f=new ProfileBindingTests.Fixture();WorkerPinnedFile Write(string name,object value){var p=Path.Combine(f.Root,name);File.WriteAllBytes(p,JsonSerializer.SerializeToUtf8Bytes(value,json));return Pin(p);}WorkerPinnedFile Pin(string p)=>new(p,new FileInfo(p).Length,WorkerV2Files.Hash(File.ReadAllBytes(p)));
  var profile=JsonSerializer.Deserialize<SnapshotRuntimeProfileManifest>(File.ReadAllBytes(Path.Combine(packageRoot,"profiles/SnapshotDecision/profile.json")),json)!;File.Copy(profile.Resources.Path,Path.Combine(f.Root,"actual-resources.json"));profile=profile with{Resources=Pin(Path.Combine(f.Root,"actual-resources.json")),Projection=new(1024,268435456,1048576,30000),TransportLimits=profile.TransportLimits! with{MaximumSnapshotBytes=1048576}};
  var value=original with{Snapshots=original.Snapshots.SetItem(3,original.Snapshots[3] with{Extensions=original.Snapshots[3].Extensions.SetItem("OversizedTechnicalFixture",new EsDailyCanonicalValue.String(new string('x',1048576)))})};
  var artifacts=new SnapshotPreflightArtifacts(Write("case.json",value),Write("profile.json",profile),Write("effect.json",value.EffectPolicy),Write("clock.json",value.Clock),Pin(Path.Combine(packageRoot,"runtime-bootstrap-SnapshotDecision.json")));
  var preflight=new SnapshotCasePreflight((_,_)=>Task.FromResult(artifacts),new(128,1048576,100000));var resourceCalls=0;
  var error=await Assert.ThrowsAnyAsync<Exception>(async()=>{await preflight.VerifyAsync(new JsonObject(),default);resourceCalls++;});Assert.Contains("BYTE_BOUND",error.Message);Assert.Equal(0,resourceCalls);
 }
 [Fact]public void MissingBusinessFactsRemainLegalTechnicalCaptureInputs()
 {
  var limits=new EsDailyCanonicalLimits(128,1048576,100000);var snapshots=EsDailySnapshotCapture.Capture(new("TechnicalBounds","NoBusinessAdmission",Guid.NewGuid()),null,limits);
  foreach(var snapshot in snapshots){var actual=SnapshotSuppliedCommandEncoding.Encode(snapshot,ProfileBindingTests.Mapping(),"MissingFacts",limits);Assert.InRange(actual.CanonicalBytes.Length,1,1048576);Assert.Same(snapshot,actual.Command.Snapshot);}
 }
 [Fact]public void SharedCommandContextAndInvocationOverheadAreAlsoBounded()
 {
  var limits=new EsDailyCanonicalLimits(128,1048576,100000);var snapshot=EsDailySnapshotCapture.Capture(new("TechnicalBounds","OversizedInvocation",Guid.NewGuid()),null,limits)[0];
  Assert.ThrowsAny<Exception>(()=>SnapshotSuppliedCommandEncoding.Encode(snapshot,ProfileBindingTests.Mapping(),new string('x',1048576),limits));
 }
 sealed class Protocol(Guid run):IWorkerEpochProtocol
 {
  public int FrameAdmissions;public Guid RunId=>run;public long Generation=>1;public bool AdmissionClosed=>false;public bool BusinessAdmissionEstablished=>true;public CancellationToken StopAdmission=>default;public CancellationToken StartupCancellation=>default;public WorkerV2FinalCut? LastCut=>null;
  public ValueTask RequireAsync(WorkerEpochEffect effect,CancellationToken token){if(effect==WorkerEpochEffect.AdmitFrame)FrameAdmissions++;return ValueTask.CompletedTask;}public void ObserveQuiescentBoundary(WorkerV2FinalCut cut){}public void BeginAdmittedFrame(){}
 }
 sealed class Consumer:TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry.IEsDailySnapshotCommandConsumer{public int Calls;public ValueTask EvaluateAsync(EvaluateEsDailyStrategySnapshotCommand command,CancellationToken token=default){Calls++;return ValueTask.CompletedTask;}}
 [Fact]public async Task FourthOversizedCommandCannotPartiallyAdmitOrDispatchFirstThreePeers()
 {
  using var f=new ProfileBindingTests.Fixture();var limits=new EsDailyCanonicalLimits(128,1048576,100000);f.Manifest=f.Manifest with{Projection=f.Manifest.Projection! with{MaximumEventBytes=1048576},TransportLimits=f.Manifest.TransportLimits! with{MaximumSnapshotBytes=1048576}};f.Write();var binding=SnapshotRuntimeProfiles.Resolve(f.Pin,f.Manifest.Profile,f.Policy,limits);
  var run=Guid.NewGuid();using var owner=SnapshotRuntimeProfiles.CreateOwner(binding,TomasAI.IFM.Application.Backtesting.CaseSupervision.AttemptBudgetIdentity.Create(Guid.NewGuid(),new string('a',64),DateTimeOffset.UtcNow,binding.Resources).BindRun(run,1),_=>{});var protocol=new Protocol(run);var consumer=new Consumer();await using var session=new SnapshotSuppliedGroupSession(binding,owner,protocol,_=>consumer,limits);
  var snapshots=EsDailySnapshotCapture.Capture(new("TechnicalBounds","FourTargets",Guid.NewGuid()),null,limits);snapshots=snapshots.SetItem(3,snapshots[3] with{Extensions=snapshots[3].Extensions.SetItem("Oversized",new EsDailyCanonicalValue.String(new string('x',1048576)))});
  await Assert.ThrowsAnyAsync<Exception>(()=>session.EvaluateGroupAsync(snapshots,ProfileBindingTests.Mapping(),"BeforeAdmission"));Assert.Equal(0,protocol.FrameAdmissions);Assert.Equal(0,consumer.Calls);
 }

}
