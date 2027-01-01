using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace TomasAI.IFM.Application.Backtesting.RunHostV2.UnitTests;
public sealed class WorkerSupervisionTests
{
 internal static void AddPins(WorkerKernelTests.Fixture f,TimeProvider? time=null,DateTimeOffset? entered=null)
 {
  time??=TimeProvider.System;var path=Path.Combine(f.Control,"supervision");Directory.CreateDirectory(path);
  var profilePin=WorkerKernelTests.Fixture.Pin(Path.Combine(path,"resources.json"),File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"resources.json")));
  var profile=SupervisionProfile.Read(File.ReadAllBytes(profilePin.Path),profilePin.Sha256);
  var identity=AttemptBudgetIdentity.Create(f.Attempt.StartOperationId,f.Attempt.SubmittedRequestSha256,entered??time.GetUtcNow(),profile,time).BindRun(f.Attempt.RunId,f.Attempt.Generation);
  var origin=WorkerKernelTests.Fixture.Pin(Path.Combine(path,"identity.json"),JsonSerializer.SerializeToUtf8Bytes(identity,WorkerV2Files.Json));
  var ordering=WorkerKernelTests.Fixture.Pin(Path.Combine(path,"ordering.json"),"{}"u8.ToArray());
  f.Invocation=f.Invocation with{SupervisionProfile=profilePin,SupervisionIdentity=origin,Ordering=new(ordering,new('a',64),new('b',64))};
 }
 [Fact]public void WorkerRejectsAnOriginFromAnotherGenerationBeforeMonitoring()
 {using var f=new WorkerKernelTests.Fixture();AddPins(f);Assert.Throws<InvalidDataException>(()=>new WorkerPhysicalSupervision(f.Invocation with{Generation=2},_=>{}));}
 [Fact]public void WorkerCannotResetExpiredValidationBudgetAtProcessStartup()
 {using var f=new WorkerKernelTests.Fixture();AddPins(f,entered:DateTimeOffset.UtcNow.AddSeconds(-1741));string? reason=null;using var worker=new WorkerPhysicalSupervision(f.Invocation,x=>reason=x.Code);Assert.Equal("SUPERVISION.OVERALL_TIMEOUT_CLEANUP_RESERVED",reason);Assert.True(worker.Owner.AdmissionToken.IsCancellationRequested);Assert.True(worker.Owner.Snapshot().Elapsed.TotalSeconds>=1741);}
 [Fact]public void AuthenticatedProgressContainsActualCutAndDoesNotCountDuplicateCut()
 {using var f=new WorkerKernelTests.Fixture();AddPins(f);using var worker=new WorkerPhysicalSupervision(f.Invocation,_=>{});var cut=new WorkerV2FinalCut(DateTimeOffset.UnixEpoch,1,"es-events",8,9,"Input",[new("es-events",8)]);worker.Observe(cut);var revision=worker.Owner.Snapshot().ProgressRevision;worker.Observe(cut);Assert.Equal(revision,worker.Owner.Snapshot().ProgressRevision);var observed=WorkerV2Files.ReadJson<WorkerSupervisionProgress>(Path.Combine(f.Invocation.ProtocolDirectory,"supervision-progress.json"));Assert.Equal(f.Invocation.WorkerToken,observed.WorkerToken);Assert.Equal(f.Invocation.ControllerEpoch,observed.ControllerEpoch);Assert.Equal(8,observed.Cut!.LastSourceOrdinal);Assert.Throws<InvalidDataException>(()=>worker.Observe(cut with{FrameSequence=0}));worker.Owner.SealAdmission();worker.Observe(cut with{FrameSequence=2,LastFrameKind="Final"});worker.Retain();Assert.True(File.Exists(Path.Combine(f.Invocation.ProtocolDirectory,"supervision-final.json")));}
 [Fact]public void WorkerRejectsChangedPinnedResourceBytes()
 {using var f=new WorkerKernelTests.Fixture();AddPins(f);File.AppendAllText(f.Invocation.SupervisionProfile!.Path," ");Assert.Throws<InvalidDataException>(()=>new WorkerPhysicalSupervision(f.Invocation,_=>{}));}
}
