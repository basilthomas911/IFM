using Ifm.SnapshotFinancialPostgres;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public sealed partial class FinancialPostgresTests
{
 [Fact]public async Task Established_io_already_running_is_not_cancelled_by_new_entry_seal()
 {
  using var f=new Fixture();var permit=await f.Permit();var pending=new TaskCompletionSource<int>();CancellationToken actual=default;
  var before=f.Owner.Identity.HardDeadlineUtc;
  var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
  var operation=f.Gate.RunRegisteredAsync(permit,_=>f.Gate.ExecuteAsync(ct=>{actual=ct;started.SetResult();return pending.Task;},default),default);await started.Task;
  f.Seal();Assert.True(f.Owner.AdmissionToken.IsCancellationRequested);Assert.False(actual.IsCancellationRequested);
  pending.SetResult(17);Assert.Equal(17,await operation);Assert.Equal(before,f.Owner.Identity.HardDeadlineUtc);
 }
 [Fact]public async Task Active_original_work_can_persist_after_seal_but_unscoped_or_new_entry_work_cannot()
 {
  using var f=new Fixture();var permit=await f.Permit();f.Seal();int calls=0;
  await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>f.Gate.ExecuteAsync(_=>{calls++;return Task.FromResult(1);},default));
  Assert.Equal(0,calls);
  Assert.Equal(2,await f.Gate.RunRegisteredAsync(permit,_=>f.Gate.ExecuteAsync(_=>{calls++;return Task.FromResult(2);},default),default));
  Assert.Equal(1,calls);
  await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>f.Gate.RunRegisteredAsync(permit,async _=>{await f.Control.RequireAsync(WorkerEpochEffect.AdmitFrame,default);return 3;},default));
  await Assert.ThrowsAsync<SupervisionException>(()=>f.Gate.RegisterAsync(Guid.NewGuid(),f.Lifetime().Task,WorkerEpochEffect.DispatchEstablished,default).AsTask());
 }
 [Theory][InlineData(WorkerEpochEffect.Startup)][InlineData(WorkerEpochEffect.AdmitFrame)][InlineData(WorkerEpochEffect.PrepareHistory)][InlineData(WorkerEpochEffect.PublishReadiness)]
 public async Task New_entry_and_startup_effects_cannot_be_registered_as_established(WorkerEpochEffect effect)
 {using var f=new Fixture();await Assert.ThrowsAsync<InvalidDataException>(()=>f.Gate.RegisterAsync(Guid.NewGuid(),f.Lifetime().Task,effect,default).AsTask());}
 [Fact]public async Task Completed_or_changed_original_work_identity_is_rejected()
 {
  using var f=new Fixture();var id=Guid.NewGuid();var lifetime=f.Lifetime();var permit=await f.Gate.RegisterAsync(id,lifetime.Task,WorkerEpochEffect.DispatchEstablished,default);
  Assert.Same(permit,await f.Gate.RegisterAsync(id,lifetime.Task,WorkerEpochEffect.DispatchEstablished,default));
  await Assert.ThrowsAsync<InvalidDataException>(()=>f.Gate.RegisterAsync(id,f.Lifetime().Task,WorkerEpochEffect.DispatchEstablished,default).AsTask());
  lifetime.SetResult();await Assert.ThrowsAsync<InvalidOperationException>(()=>f.Gate.RunRegisteredAsync(permit,_=>Task.FromResult(1),default));
 }
 [Fact]public async Task Foreign_permit_or_changed_clock_cannot_open_a_transaction()
 {
  using var f=new Fixture();var permit=await f.Permit();var foreign=new FinancialPostgresWorkGate(f.Owner,f.Control,f.Clock);
  await Assert.ThrowsAsync<InvalidOperationException>(()=>foreign.RunRegisteredAsync(permit,_=>Task.FromResult(1),default));
  f.Clock.Generation=Guid.NewGuid();await Assert.ThrowsAsync<InvalidDataException>(()=>f.Gate.ExecuteAsync(_=>Task.FromResult(1),default));
 }
 [Fact]public async Task Only_registered_current_frame_survives_an_async_transport_boundary()
 {
  using var f=new Fixture();var permit=await f.Permit();var original=f.Clock.ReplayFrameId;
  using(var frame=await f.Gate.BindCurrentFrameAsync(permit,default))
  {
   f.Seal();Assert.Equal(7,await Task.Run(()=>f.Gate.ExecuteAsync(_=>Task.FromResult(7),default)));
   f.Clock.ReplayFrameId=Guid.NewGuid();await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>f.Gate.ExecuteAsync(_=>Task.FromResult(1),default));
   f.Clock.ReplayFrameId=original;
  }
  await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>f.Gate.ExecuteAsync(_=>Task.FromResult(1),default));
 }
 [Fact]public async Task Live_lifetimes_and_frames_prevent_disposal()
 {
  using var f=new Fixture();var lifetime=f.Lifetime();var permit=await f.Gate.RegisterAsync(Guid.NewGuid(),lifetime.Task,WorkerEpochEffect.DispatchEstablished,default);
  var frame=await f.Gate.BindCurrentFrameAsync(permit,default);Assert.Throws<InvalidOperationException>(f.Gate.DisposeAfterJoin);
  lifetime.SetResult();Assert.Throws<InvalidOperationException>(f.Gate.DisposeAfterJoin);frame.Dispose();f.Gate.DisposeAfterJoin();
 }
 [Fact]public async Task Timeout_retains_actual_unjoined_io_and_does_not_reset_original_deadline()
 {
  using var f=new Fixture();var permit=await f.Permit();var actual=new TaskCompletionSource<int>();var deadline=f.Owner.Identity.HardDeadlineUtc;
  var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
  var operation=f.Gate.RunRegisteredAsync(permit,_=>f.Gate.ExecuteAsync(_=>{started.SetResult();return actual.Task;},default),default);await started.Task;
  f.Time.Advance(TimeSpan.FromSeconds(6));var error=await Assert.ThrowsAsync<SupervisionException>(()=>operation);
  Assert.Equal("FINANCIAL.DB.ESTABLISHED_IO_TIMEOUT",error.Code);Assert.False(actual.Task.IsCompleted);Assert.True(f.Owner.Snapshot().UnjoinedEffects>=1);
  Assert.Equal(deadline,f.Owner.Identity.HardDeadlineUtc);Assert.Throws<InvalidOperationException>(f.Gate.DisposeAfterJoin);actual.SetResult(1);
 }
 [Fact]public async Task Failed_original_io_is_not_retried_or_replaced_by_cancellation()
 {
  using var f=new Fixture();var permit=await f.Permit();var original=new IOException("controlled transaction failure");int calls=0;
  var error=await Assert.ThrowsAsync<IOException>(()=>f.Gate.RunRegisteredAsync(permit,_=>f.Gate.ExecuteAsync<int>(_=>{calls++;return Task.FromException<int>(original);},default),default));
  Assert.Same(original,error);Assert.Equal(1,calls);
 }
 [Fact]public async Task Original_cleanup_deadline_cannot_be_reset_by_more_established_work()
 {
  using var f=new Fixture();var permit=await f.Permit();f.Seal();var deadline=f.Owner.Identity.HardDeadlineUtc;
  Assert.Equal(1,await f.Gate.RunRegisteredAsync(permit,_=>f.Gate.ExecuteAsync(_=>Task.FromResult(1),default),default));
  f.Time.Advance(TimeSpan.FromSeconds(41));int calls=0;
  await Assert.ThrowsAsync<SupervisionException>(()=>f.Gate.RunRegisteredAsync(permit,_=>f.Gate.ExecuteAsync(_=>{calls++;return Task.FromResult(2);},default),default));
  Assert.Equal(0,calls);Assert.Equal("SUPERVISION.CLEANUP_TIMEOUT",f.Owner.Snapshot().Failure!.Code);Assert.Equal(deadline,f.Owner.Identity.HardDeadlineUtc);
 }
 [Fact]public async Task Completing_original_lifetime_does_not_abandon_its_already_running_io()
 {
  using var f=new Fixture();var lifetime=f.Lifetime();var permit=await f.Gate.RegisterAsync(Guid.NewGuid(),lifetime.Task,WorkerEpochEffect.DispatchEstablished,default);
  var actual=new TaskCompletionSource<int>();var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
  var operation=f.Gate.RunRegisteredAsync(permit,_=>f.Gate.ExecuteAsync(_=>{started.SetResult();return actual.Task;},default),default);await started.Task;
  lifetime.SetResult();Assert.Throws<InvalidOperationException>(f.Gate.DisposeAfterJoin);
  await Assert.ThrowsAsync<InvalidOperationException>(()=>f.Gate.RunRegisteredAsync(permit,_=>Task.FromResult(2),default));
  actual.SetResult(3);Assert.Equal(3,await operation);f.Gate.DisposeAfterJoin();
 }
 [Theory][InlineData(false)][InlineData(true)]public async Task Saturated_original_supervisor_never_starts_an_extra_delegate(bool afterSeal)
 {
  using var f=new Fixture(Profile() with{InFlight=2});var lifetime=f.Lifetime();
  var permit=await f.Gate.RegisterAsync(Guid.NewGuid(),lifetime.Task,WorkerEpochEffect.DispatchEstablished,default);if(afterSeal)f.Seal();
  var actual=new TaskCompletionSource<int>();var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);int calls=0;
  var first=f.Gate.RunRegisteredAsync(permit,_=>f.Gate.ExecuteAsync(_=>{Interlocked.Increment(ref calls);started.SetResult();return actual.Task;},default),default);await started.Task;
  var error=await Assert.ThrowsAsync<SupervisionException>(()=>f.Gate.RunRegisteredAsync(permit,_=>f.Gate.ExecuteAsync(_=>{Interlocked.Increment(ref calls);return Task.FromResult(2);},default),default));
  Assert.Equal("SUPERVISION.INFLIGHT_BOUND",error.Code);Assert.Equal(1,calls);Assert.False(actual.Task.IsCompleted);
  Assert.Throws<InvalidOperationException>(f.Gate.DisposeAfterJoin);actual.SetResult(7);Assert.Equal(7,await first);lifetime.SetResult();
  Assert.True(f.Owner.Snapshot().UntrackedPhysicalEffects);Assert.False(await f.Owner.JoinAsync());
 }
}
