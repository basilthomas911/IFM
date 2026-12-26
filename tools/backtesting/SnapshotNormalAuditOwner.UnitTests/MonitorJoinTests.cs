using System.Diagnostics;
using Ifm.SnapshotNormalQualification;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
public sealed class MonitorJoinTests
{
 [Fact]public async Task StopSuppressesLateCallbacksAndActualInflightObservationJoins()
 {
  var profile=NormalTransportGuardTests.Resources();var time=TimeProvider.System;using var owner=new AttemptSupervisor(profile,AttemptBudgetIdentity.Create(Guid.NewGuid(),new string('b',64),time.GetUtcNow(),profile,time),_=>{},time);
  var root=Path.Combine(Path.GetTempPath(),"ifm-monitor-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);using var entered=new ManualResetEventSlim();using var release=new ManualResetEventSlim();var calls=0;
  using var process=Process.GetCurrentProcess();var identity=new OwnedProcessIdentity(process.Id,process.StartTime.ToUniversalTime().Ticks);
  var watchdog=new ResourceWatchdog(owner);var monitor=watchdog.BeginMonitoringResources(()=>{Interlocked.Increment(ref calls);entered.Set();if(!release.Wait(TimeSpan.FromSeconds(3)))throw new TimeoutException();return(new[]{identity},new[]{new OwnedDiskScope(root,ResourceDiskKind.Mutable)},0L);});
  Assert.True(entered.Wait(TimeSpan.FromSeconds(3)));monitor.Dispose();var joined=owner.JoinAsync();await Task.Delay(30);Assert.False(joined.IsCompleted);release.Set();Assert.True(await joined);Assert.Equal(0,owner.Snapshot().OwnedExpectedWaits);Assert.Equal(0,owner.Snapshot().UnjoinedEffects);
  var atStop=calls;await Task.Delay(1100);Assert.Equal(atStop,calls);Assert.False(owner.Snapshot().UntrackedPhysicalEffects);
 }
}
