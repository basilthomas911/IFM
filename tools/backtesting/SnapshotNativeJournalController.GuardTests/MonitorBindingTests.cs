using System.Security.Cryptography;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
public sealed class MonitorBindingTests
{
 static AttemptSupervisor Owner(){var root=new DirectoryInfo(AppContext.BaseDirectory);while(root is not null&&!Directory.Exists(Path.Combine(root.FullName,"TomasAI.IFM.Application.Backtesting.CaseSupervision")))root=root.Parent;var bytes=File.ReadAllBytes(Path.Combine(root!.FullName,".artifacts/sp16/native-mapping-owned-recipe-v9/physical-profile.json"));var profile=SupervisionProfile.Read(bytes,Convert.ToHexStringLower(SHA256.HashData(bytes)));return new(profile,AttemptBudgetIdentity.Create(Guid.NewGuid(),new('a',64),DateTimeOffset.UtcNow,profile).BindRun(Guid.NewGuid(),1),_=>{});}
 [Fact]public async Task Monitor_failure_seals_source_during_ignored_cancellation_io_and_retains_actual_task()
 {
  using var owner=Owner();var monitor=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var physical=new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
  await using var binding=new NativeJournalMonitorBinding(owner,monitor.Task);var io=owner.RunIoAsync(_=>physical.Task);monitor.SetException(new InvalidDataException("OriginalResourceFailure"));
  Assert.True(owner.AdmissionToken.WaitHandle.WaitOne(3000));await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>io);Assert.False(physical.Task.IsCompleted);Assert.True(owner.Snapshot().UnjoinedEffects>0);Assert.Contains("OriginalResourceFailure",binding.Failure);
  physical.SetResult(7);await physical.Task;await binding.DisposeAsync();Assert.True(await owner.JoinAsync(CancellationToken.None));Assert.Equal(0,owner.Snapshot().OwnedExpectedWaits);
 }
 [Fact]public async Task Stopping_binding_joins_expected_wait_without_stopping_parent_monitor_or_failing_owner()
 {
  using var owner=Owner();var monitor=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var binding=new NativeJournalMonitorBinding(owner,monitor.Task);Assert.Equal(1,owner.Snapshot().OwnedExpectedWaits);await binding.DisposeAsync();Assert.False(monitor.Task.IsCompleted);Assert.Equal(0,owner.Snapshot().OwnedExpectedWaits);Assert.Null(owner.Snapshot().Failure);monitor.SetResult();
 }
}
