using Ifm.SnapshotFinancialPostgres;
public sealed partial class FinancialPostgresTests
{
 [Fact]public async Task Routes_share_original_three_writer_and_one_observer_reservations()
 {
  var raw=new Raw();using var pool=new FinancialSharedPostgresPool(raw,Profile());var release=new TaskCompletionSource<int>();
  var tasks=Enumerable.Range(0,3).Select(_=>pool.ExecuteOnceAsync((_,_)=>release.Task)).ToList();tasks.Add(pool.ExecuteReadOnlySnapshotAsync((_,_)=>release.Task));
  var queued=pool.ExecuteAsync((_,_)=>release.Task);Assert.Equal(4,raw.Calls);Assert.Equal((3,1,1),pool.Active);
  release.SetResult(5);Assert.All(await Task.WhenAll(tasks.Append(queued)),value=>Assert.Equal(5,value));Assert.Equal(5,raw.Calls);Assert.Equal((0,0,0),pool.Active);
 }
 [Fact]public async Task Cancelled_queued_work_never_opens_an_extra_transaction()
 {
  var raw=new Raw();using var pool=new FinancialSharedPostgresPool(raw,Profile());var release=new TaskCompletionSource<int>();
  var tasks=Enumerable.Range(0,3).Select(_=>pool.ExecuteOnceAsync((_,_)=>release.Task)).ToArray();using var stop=new CancellationTokenSource();
  var queued=pool.ExecuteOnceAsync((_,_)=>Task.FromResult(9),stop.Token);stop.Cancel();await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>queued);
  Assert.Equal(3,raw.Calls);Assert.Equal((3,0,0),pool.Active);release.SetResult(1);await Task.WhenAll(tasks);
 }
 [Fact]public async Task Queue_is_finite_and_disposal_retains_busy_ownership()
 {
  var raw=new Raw();using var pool=new FinancialSharedPostgresPool(raw,Profile() with{QueueItems=1});var release=new TaskCompletionSource<int>();
  var tasks=Enumerable.Range(0,3).Select(_=>pool.ExecuteOnceAsync((_,_)=>release.Task)).ToArray();var queued=pool.ExecuteOnceAsync((_,_)=>Task.FromResult(3));
  await Assert.ThrowsAsync<InvalidOperationException>(()=>pool.ExecuteOnceAsync((_,_)=>Task.FromResult(4)));Assert.Throws<InvalidOperationException>(pool.Dispose);
  Assert.Equal(3,raw.Calls);release.SetResult(2);await Task.WhenAll(tasks.Append(queued));
 }
 [Fact]public async Task Original_modes_and_failure_are_preserved_without_owner_retry()
 {
  var raw=new Raw();using var pool=new FinancialSharedPostgresPool(raw,Profile());var failure=new IOException("controlled source fault");
  await pool.ExecuteOnceAsync((_,_)=>Task.FromResult(1));await pool.ExecuteReadOnlySnapshotAsync((_,_)=>Task.FromResult(2));
  var actual=await Assert.ThrowsAsync<IOException>(()=>pool.ExecuteAsync<int>((_,_)=>Task.FromException<int>(failure)));
  Assert.Same(failure,actual);Assert.Equal(new[]{"Once","ReadOnly","RetryOnConfirmedRollback"},raw.Modes);Assert.Equal(3,raw.Calls);
 }
 [Fact]public void Source_proof_has_no_caller_authored_public_constructor()=>Assert.Empty(typeof(FinancialPostgresSourceProof).GetConstructors());
 [Fact]public async Task Existing_admission_wrapper_cannot_masquerade_as_original_raw_source()
 {
  using var f=new Fixture();var raw=new Raw();var bound=new TomasAI.IFM.Application.Backtesting.SnapshotRuntime.SnapshotBoundPostgres(raw,f.Owner,"ifm_snapshot_run_"+f.Run.ToString("N"),"ifm_snapshot_role_"+f.Run.ToString("N"));
  var error=await Assert.ThrowsAsync<InvalidDataException>(()=>FinancialEstablishedPostgres.CreateVerifiedAsync(bound,f.Owner,null!,f.Control,f.Clock));
  Assert.Equal("FINANCIAL.DB.ORIGINAL_RAW_TRANSACTION_REQUIRED",error.Message);Assert.Equal(0,raw.Calls);
 }
}
