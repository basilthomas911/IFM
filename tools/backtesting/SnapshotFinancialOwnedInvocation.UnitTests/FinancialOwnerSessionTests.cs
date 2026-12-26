using System.Text.Json;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public sealed partial class FinancialOwnerSequenceTests
{
 static SnapshotConsumedPackage Package(){var path=@"C:\Users\basil\.codex\worktrees\ifm-snapshot-sp02\ifm\.artifacts\sp11a\bootstrap-candidate-v13-20261220T0015387538112Z\worker\runtime-bootstrap-SnapshotDecision.json";var bytes=File.ReadAllBytes(path);return new(new(path,bytes.Length,WorkerV2Files.Hash(bytes)),"SnapshotDecision.Runtime.v1","BootstrapReady");}
 sealed class StartupOnlyControl(FinancialOwnedSubject s):IWorkerEpochProtocol
 {
  public Guid RunId=>s.RunId;public long Generation=>s.ControlGeneration;public bool AdmissionClosed=>true;public bool BusinessAdmissionEstablished=>false;public CancellationToken StopAdmission=>default;public CancellationToken StartupCancellation=>default;public WorkerV2FinalCut? LastCut=>null;public int ReadinessCalls;
  public ValueTask RequireAsync(WorkerEpochEffect effect,CancellationToken t){t.ThrowIfCancellationRequested();if(effect!=WorkerEpochEffect.Startup){ReadinessCalls++;throw new InvalidOperationException("Readiness/financial work prohibited in lower-level failure test");}return ValueTask.CompletedTask;}
  public void BeginAdmittedFrame()=>throw new Exception("No business frame permitted");public void ObserveQuiescentBoundary(WorkerV2FinalCut c)=>throw new Exception("No business observation permitted");
 }
 [Theory][InlineData(false)][InlineData(true)]public async Task StartupIsObservedBeforePrepareAndRetentionExceptionStillStopsJoinsAndReleases(bool retentionThrows)
 {
  var s=Subject();var package=Package();using var owner=Owner(s);var adapter=new ControlledFinalizer(s){ObservationAllowed=true,NullAtomicCut=true,FailRetention=retentionThrows};var control=new StartupOnlyControl(s);var session=new FinancialOwnedExecutionSession(s,adapter.ScopeRoot,owner,package,control,()=>adapter,false);
  var result=await session.ExecuteAsync(default);Assert.True(adapter.ObservedBeforePrepare);Assert.NotNull(session.Scope);Assert.True(session.Scope.Stopped);Assert.True(session.Scope.Released);Assert.Equal(0,control.ReadinessCalls);Assert.True(result.PhysicalJoined);Assert.True(result.ResourcesRetained);Assert.Contains("controlled preparation failed",result.Failure);if(retentionThrows)Assert.Contains("controlled retention failure",result.Failure);Assert.Equal(0,owner.Snapshot().OwnedExpectedWaits);var count=adapter.Observations;await Task.Delay(1100);Assert.Equal(count,adapter.Observations);
 }
 [Fact]public async Task ColdAdapterFactoryExceptionReleasesHeldPackageWithoutStartingAnObserver()
 {
  var s=Subject();var package=Package();using var owner=Owner(s);var session=new FinancialOwnedExecutionSession(s,Path.GetTempPath(),owner,package,new StartupOnlyControl(s),()=>throw new InvalidOperationException("controlled cold constructor failed"),false);var result=await session.ExecuteAsync(default);Assert.Null(session.Scope);Assert.True(result.PhysicalJoined);Assert.Contains("controlled cold constructor failed",result.Failure);Assert.Equal(0,owner.Snapshot().UnjoinedEffects);
 }
 [Fact]public async Task AtomicSealPrecedesCutAndEstablishedTaskJoinAfterCanceledAwait()
 {
  var s=Subject();using var owner=Owner(s);var adapter=new ControlledFinalizer(s);var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var established=Task.Run(async()=>{await release.Task;Assert.True(adapter.Closed);});owner.TrackEstablishedEffect(established);
  using var caller=new CancellationTokenSource();caller.Cancel();await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>established.WaitAsync(caller.Token));Assert.False(established.IsCompleted);
  var closing=FinancialAtomicSeal.SealAndJoinEstablishedAsync(s,owner,adapter,established);await Task.Delay(30);Assert.True(adapter.Closed);Assert.True(adapter.CutCapturedWhileSealed);Assert.False(closing.IsCompleted);release.TrySetResult();var result=await closing;Assert.Null(result.JoinFailure);Assert.True(established.IsCompletedSuccessfully);Assert.True(await owner.JoinAsync());Assert.Equal(0,owner.Snapshot().UnjoinedEffects);
 }
}
