using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace TomasAI.IFM.Application.Backtesting.RunHostV2.UnitTests;
public sealed class WorkerSupervisionTests_CleanupPhase
{
 public WorkerSupervisionTests_CleanupPhase()=>W10TestOwnerPins.Require();
 [Fact]public void Cleanup_phase_is_authenticated_once_preserves_cut_and_does_not_create_business_progress()
 {using var f=new WorkerKernelTests.Fixture();WorkerSupervisionTests.AddPins(f);using var worker=new WorkerPhysicalSupervision(f.Invocation,_=>{});var cut=new WorkerV2FinalCut(DateTimeOffset.UnixEpoch,1,"es",1,1,"Input",[new("es",1)]);worker.Observe(cut);var before=worker.Owner.Snapshot().ProgressRevision;worker.Owner.SealAdmission();worker.BeginCleanupPhase();var path=Path.Combine(f.Invocation.ProtocolDirectory,"supervision-progress.json");var bytes=File.ReadAllBytes(path);var proof=WorkerV2Files.ReadJson<WorkerSupervisionProgress>(path);Assert.Equal("Cleanup",proof.Phase);Assert.Equal(f.Invocation.WorkerToken,proof.WorkerToken);Assert.Equal(f.Invocation.ControllerEpoch,proof.ControllerEpoch);Assert.Equal(1,proof.Cut!.FrameSequence);Assert.Equal(before,worker.Owner.Snapshot().ProgressRevision);worker.BeginCleanupPhase();Assert.Equal(bytes,File.ReadAllBytes(path));}
}
