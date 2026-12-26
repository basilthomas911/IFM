using Ifm.SnapshotNativeMappingProbe;
using Ifm.SnapshotNativeFeedOwner.UnitTests;
public sealed class MappingFailureObservationTests
{
 [Fact]public async Task Source_fault_during_watchdog_delay_preserves_actual_source_exception()
 {
  using var cancel=new CancellationTokenSource();var source=new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);var observed=NativeMappingObservation.AwaitSourceAsync(source.Task,()=>{},cancel.Token);
  source.SetException(new IOException("actual-source-primary"));cancel.Cancel();var error=await Assert.ThrowsAsync<IOException>(()=>observed);Assert.Equal("actual-source-primary",error.Message);
 }
 [Fact]public async Task Actual_supervisor_fault_keeps_original_physical_task_error_and_failure_snapshot()
 {
  using var f=new MappingOwnerGuardsTests.Fixture();var source=new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);Task? retained=null;
  var actual=NativeMappingObservation.RunOwnedIoAsync(f.Owner,_=>source.Task,t=>retained=t,default);source.SetException(new IOException("native-create-original"));
  var error=await Assert.ThrowsAsync<IOException>(()=>actual);Assert.Equal("native-create-original",error.Message);Assert.Same(source.Task,retained);Assert.Equal("native-create-original",NativeMappingObservation.OriginalFault(retained)!.Message);
  Assert.Equal("SUPERVISION.PHYSICAL_EFFECT_FAILED",f.Owner.Snapshot().Failure!.Code);Assert.True(f.Owner.AdmissionToken.IsCancellationRequested);
 }
 [Fact]public async Task Observed_exit_waits_for_original_failure_before_any_cancellation_or_teardown()
 {
  var source=new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);var joined=false;
  var observed=NativeMappingObservation.AwaitSourceAsync(source.Task,()=>throw new InvalidOperationException("process exited observation"),default,async task=>{joined=true;return await task.WaitAsync(TimeSpan.FromSeconds(1));});
  Assert.True(joined);Assert.False(observed.IsCompleted);source.SetException(new IOException("real native RPC failure"));var error=await Assert.ThrowsAsync<IOException>(()=>observed);Assert.Equal("real native RPC failure",error.Message);
 }
 [Fact]public async Task Watchdog_cancellation_with_no_completed_source_fault_stays_cancellation()
 {
  using var cancel=new CancellationTokenSource();var source=new TaskCompletionSource<int>();var observed=NativeMappingObservation.AwaitSourceAsync(source.Task,()=>{},cancel.Token);cancel.Cancel();await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>observed);Assert.Null(NativeMappingObservation.OriginalFault(source.Task));source.SetResult(1);
 }
}
