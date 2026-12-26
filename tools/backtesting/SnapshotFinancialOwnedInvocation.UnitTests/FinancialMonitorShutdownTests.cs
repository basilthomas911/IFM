using System.Diagnostics;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
public sealed partial class FinancialOwnerSequenceTests
{
 [Fact]public async Task ReconciledNativeStopWaitsForActualMonitorJoin()
 {
  var s=Subject();using var owner=Owner(s);var adapters=new ControlledFinalizer(s);
  var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var joined=false;
  async ValueTask StopMonitor(){if(joined)return;Assert.False(adapters.Stopped);entered.TrySetResult();await release.Task;joined=true;}
  var run=FinancialFinalizationSequence.CloseAndJoinAsync(s,owner,adapters,Cut(),stopPhysicalMonitoring:StopMonitor);
  await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));Assert.False(adapters.Stopped);Assert.False(run.IsCompleted);release.SetResult();var result=await run;
  Assert.True(joined);Assert.True(result.NativeStopped);Assert.True(result.FinancialReconciled);Assert.Null(result.Failure);
 }
 [Fact]public async Task MonitorJoinFailureNeverAuthorizesNativeStop()
 {
  var s=Subject();using var owner=Owner(s);var adapters=new ControlledFinalizer(s);
  var result=await FinancialFinalizationSequence.CloseAndJoinAsync(s,owner,adapters,Cut(),stopPhysicalMonitoring:()=>ValueTask.FromException(new InvalidOperationException("controlled-monitor-unjoined")));
  Assert.True(result.FinancialReconciled);Assert.False(adapters.Stopped);Assert.False(result.NativeStopped);Assert.True(result.ResourcesRetained);Assert.Contains("controlled-monitor-unjoined",result.Failure);
 }
 [Fact]public async Task FailedReconciliationCannotReachAuthorizedNativeStop()
 {
  var s=Subject();using var owner=Owner(s);var adapters=new ControlledFinalizer(s){Position=1};var stopped=false;
  var result=await FinancialFinalizationSequence.CloseAndJoinAsync(s,owner,adapters,Cut(),stopPhysicalMonitoring:()=>{Assert.False(adapters.Stopped);stopped=true;return ValueTask.CompletedTask;});
  Assert.True(stopped);Assert.False(result.FinancialReconciled);Assert.False(result.NativeStopped);Assert.True(adapters.Retained);Assert.NotNull(result.Failure);
 }
 [Fact]public async Task ResourceMonitorAsyncDisposeJoinsItsAlreadyRunningSample()
 {
  var s=Subject();using var owner=Owner(s);var folder=Path.Combine(Path.GetTempPath(),"ifm-monitor-join-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
  using var release=new ManualResetEventSlim();var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var calls=0;using var self=Process.GetCurrentProcess();
  var monitor=new ResourceWatchdog(owner).BeginMonitoringResources(()=>{Interlocked.Increment(ref calls);entered.TrySetResult();if(!release.Wait(TimeSpan.FromSeconds(5)))throw new Exception("controlled sample deadline");return(new[]{new OwnedProcessIdentity(self.Id,self.StartTime.ToUniversalTime().Ticks)},new[]{new OwnedDiskScope(folder,ResourceDiskKind.Mutable)},0L);});
  try{await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));var stop=Assert.IsAssignableFrom<IAsyncDisposable>(monitor).DisposeAsync().AsTask();Assert.False(stop.IsCompleted);release.Set();await stop.WaitAsync(TimeSpan.FromSeconds(5));Assert.Equal(1,calls);Assert.Null(owner.Snapshot().Failure);}
  finally{release.Set();await Assert.IsAssignableFrom<IAsyncDisposable>(monitor).DisposeAsync();Directory.Delete(folder);}
 }
 [Fact]public async Task RequiredProcessDisappearanceBeforeAuthorizedTransitionStillFails()
 {
  var s=Subject();using var owner=Owner(s);var folder=Path.Combine(Path.GetTempPath(),"ifm-monitor-exit-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
  var monitor=new ResourceWatchdog(owner).BeginMonitoringResources(()=>(new[]{new OwnedProcessIdentity(int.MaxValue,DateTime.UtcNow.Ticks,true)},new[]{new OwnedDiskScope(folder,ResourceDiskKind.Mutable)},0L));
  try{var until=Stopwatch.StartNew();while(owner.Snapshot().Failure is null&&until.Elapsed<TimeSpan.FromSeconds(5))await Task.Delay(5);Assert.NotNull(owner.Snapshot().Failure);Assert.Contains("RESOURCE_OBSERVATION_FAILED",owner.Snapshot().Failure!.Code);}
  finally{await Assert.IsAssignableFrom<IAsyncDisposable>(monitor).DisposeAsync();Directory.Delete(folder);}
 }
}
