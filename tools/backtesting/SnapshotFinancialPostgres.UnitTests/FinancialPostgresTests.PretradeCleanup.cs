using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public sealed partial class FinancialPostgresTests
{
 [Fact] public async Task Pretrade_cleanup_uses_original_scope_after_seal_and_does_not_reopen_startup()
 {
  using var f=new Fixture();f.Control.BusinessAdmissionEstablished=false;f.Seal();var deadline=f.Owner.Identity.HardDeadlineUtc;
  Assert.False(f.Gate.IsOriginalPretradeCleanupScope);
  var value=await f.Gate.RunUnadmittedCleanupAsync(async ct=>
  {
   Assert.True(f.Gate.IsOriginalPretradeCleanupScope);Assert.True(f.Gate.IsOriginalAmbientPretradeCleanupScope);
   await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>f.Control.RequireAsync(WorkerEpochEffect.Startup,ct).AsTask());
   await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>f.Control.RequireAsync(WorkerEpochEffect.AdmitFrame,ct).AsTask());
   using var frame=await f.Gate.BindCurrentPretradeCleanupFrameAsync(ct);
   return await f.Gate.ExecuteAsync(_=>Task.FromResult(17),ct);
  },f.Owner.CleanupToken);
  Assert.Equal(17,value);Assert.False(f.Gate.IsOriginalPretradeCleanupScope);Assert.Equal(deadline,f.Owner.Identity.HardDeadlineUtc);
  await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>f.Gate.ExecuteAsync(_=>Task.FromResult(0),default));f.Gate.DisposeAfterJoin();
 }
 [Fact] public async Task Pretrade_cleanup_does_not_create_business_capability_or_reset_cleanup_deadline()
 {
  using var f=new Fixture();await Assert.ThrowsAsync<InvalidOperationException>(()=>f.Gate.RunUnadmittedCleanupAsync(_=>Task.FromResult(1),default));
  f.Control.BusinessAdmissionEstablished=false;f.Seal();Assert.Equal(1,await f.Gate.RunUnadmittedCleanupAsync(_=>Task.FromResult(1),default));
  f.Time.Advance(TimeSpan.FromSeconds(41));int calls=0;
  await Assert.ThrowsAsync<TomasAI.IFM.Application.Backtesting.CaseSupervision.SupervisionException>(()=>f.Gate.RunUnadmittedCleanupAsync(_=>{calls++;return Task.FromResult(2);},default));Assert.Equal(0,calls);
 }
 [Fact] public async Task Cancelled_pretrade_cleanup_never_runs_sql_and_scope_cannot_be_reused()
 {
  using var f=new Fixture();f.Control.BusinessAdmissionEstablished=false;f.Seal();using var cancelled=new CancellationTokenSource();cancelled.Cancel();int calls=0;
  await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>f.Gate.RunUnadmittedCleanupAsync(ct=>f.Gate.ExecuteAsync(_=>{calls++;return Task.FromResult(1);},ct),cancelled.Token));
  Assert.Equal(0,calls);Assert.False(f.Gate.IsOriginalPretradeCleanupScope);f.Gate.DisposeAfterJoin();
 }
 [Fact] public async Task Saturated_cleanup_owner_never_starts_unregistered_cleanup_delegate()
 {
  using var f=new Fixture(Profile() with{InFlight=1});f.Control.BusinessAdmissionEstablished=false;f.Seal();var pending=f.Lifetime();f.Owner.TrackEstablishedEffect(pending.Task);int calls=0;
  await Assert.ThrowsAsync<TomasAI.IFM.Application.Backtesting.CaseSupervision.SupervisionException>(()=>f.Gate.RunUnadmittedCleanupAsync(_=>{calls++;return Task.FromResult(1);},default));Assert.Equal(0,calls);pending.SetResult();
 }
 [Fact] public async Task Cleanup_cannot_use_changed_original_control_or_clock()
 {
  using var f=new Fixture();f.Control.BusinessAdmissionEstablished=false;f.Seal();f.Clock.Generation=Guid.NewGuid();int calls=0;
  await Assert.ThrowsAsync<InvalidDataException>(()=>f.Gate.RunUnadmittedCleanupAsync(_=>{calls++;return Task.FromResult(1);},default));Assert.Equal(0,calls);
 }
 [Fact] public async Task Actual_cleanup_frame_carries_sql_authority_without_ambient_task_scope()
 {
  using var f=new Fixture();f.Control.BusinessAdmissionEstablished=false;f.Seal();
  Assert.Equal(8,await f.Gate.RunUnadmittedCleanupAsync(async ct=>
  {
   using var frame=await f.Gate.BindCurrentPretradeCleanupFrameAsync(ct);Task<int> callback;
   using(ExecutionContext.SuppressFlow())callback=Task.Run(async()=>{Assert.True(f.Gate.IsOriginalPretradeCleanupScope);Assert.False(f.Gate.IsOriginalAmbientPretradeCleanupScope);return await f.Gate.ExecuteAsync(_=>Task.FromResult(8),ct);});
   return await callback;
  },f.Owner.CleanupToken));
  Assert.False(f.Gate.IsOriginalPretradeCleanupScope);f.Gate.DisposeAfterJoin();
 }
}

