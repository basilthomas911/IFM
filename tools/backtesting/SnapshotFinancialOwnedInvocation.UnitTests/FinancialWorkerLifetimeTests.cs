using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public sealed partial class FinancialOwnerSequenceTests
{
 sealed class LifetimeControl(FinancialOwnedSubject s):IFinancialOwnedWorkerControl,IAsyncDisposable
 {
  public Guid RunId=>s.RunId;public long Generation=>s.ControlGeneration;public bool AdmissionClosed=>true;public bool BusinessAdmissionEstablished=>false;public CancellationToken StopAdmission=>default;public CancellationToken StartupCancellation=>default;public WorkerV2FinalCut? LastCut=>null;
  public int Stops,Disposals;public bool FailStop;
  public ValueTask RequireAsync(WorkerEpochEffect e,CancellationToken t)=>throw new Exception("No execution allowed");public void BeginAdmittedFrame()=>throw new Exception("No execution allowed");public void ObserveQuiescentBoundary(WorkerV2FinalCut c)=>throw new Exception("No execution allowed");
  public void BindActualPreparedOwners(FinancialPreparedOwners p)=>throw new Exception("No readiness allowed");public Task WaitForInitialStartAsync(CancellationToken t)=>throw new Exception("No readiness allowed");
  public ValueTask StopControlObservationAsync(CancellationToken t){Stops++;if(FailStop)throw new IOException("controlled stop failure");return ValueTask.CompletedTask;}
  public ValueTask DisposeAsync(){Disposals++;return ValueTask.CompletedTask;}
 }
 [Fact]public async Task Actual_unjoined_effect_retains_owner_control_and_package_until_the_original_task_completes()
 {
  var subject=Subject();var owner=Owner(subject);var control=new LifetimeControl(subject);var lease=new FinancialWorkerLifetimeLease(subject,owner,control,Package());
  var effect=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);owner.TrackEstablishedEffect(effect.Task);
  Assert.False(await lease.ReleaseAfterActualJoinAsync());Assert.False(lease.Released);Assert.Equal(0,control.Disposals);Assert.False(lease.WaitForActualReleaseAsync().IsCompleted);
  effect.SetResult();Assert.True(await owner.JoinAsync());Assert.True(await lease.ReleaseAfterActualJoinAsync());Assert.True(lease.Released);await lease.WaitForActualReleaseAsync();Assert.Equal(1,control.Disposals);
  Assert.True(await lease.ReleaseAfterActualJoinAsync());Assert.Equal(1,control.Disposals);
 }
 [Fact]public async Task Failed_control_cleanup_never_releases_the_lease_or_claims_joined_disposition()
 {
  var subject=Subject();var owner=Owner(subject);var control=new LifetimeControl(subject){FailStop=true};var lease=new FinancialWorkerLifetimeLease(subject,owner,control,Package());
  await Assert.ThrowsAsync<IOException>(()=>lease.ReleaseAfterActualJoinAsync());Assert.False(lease.Released);Assert.False(lease.WaitForActualReleaseAsync().IsCompleted);Assert.Equal(0,control.Disposals);
  control.FailStop=false;Assert.True(await lease.ReleaseAfterActualJoinAsync());
 }
 [Fact]public void Foreign_lifetime_identity_is_rejected_before_disposal_or_control_actions()
 {
  var subject=Subject();using var owner=Owner(subject);using var package=Package();var control=new LifetimeControl(subject with{ControlGeneration=subject.ControlGeneration+1});
  Assert.Throws<InvalidDataException>(()=>new FinancialWorkerLifetimeLease(subject,owner,control,package));Assert.Equal(0,control.Stops);Assert.Equal(0,control.Disposals);
 }
}
