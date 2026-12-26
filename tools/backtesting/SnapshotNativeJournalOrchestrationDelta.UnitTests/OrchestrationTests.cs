using Ifm.SnapshotNativeJournalOwner;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
[assembly:Xunit.CollectionBehavior(DisableTestParallelization=true)]
public sealed class OrchestrationTests
{
 static AttemptSupervisor Owner(ManualPhysicalTime time)
 {
  var root=new DirectoryInfo(AppContext.BaseDirectory);while(root is not null&&!File.Exists(Path.Combine(root.FullName,".artifacts/sp16/native-mapping-owned-recipe-v9/physical-profile.json")))root=root.Parent;var bytes=File.ReadAllBytes(Path.Combine(root!.FullName,".artifacts/sp16/native-mapping-owned-recipe-v9/physical-profile.json"));var p=SupervisionProfile.Read(bytes,Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)));var owner=new AttemptSupervisor(p,AttemptBudgetIdentity.Create(Guid.NewGuid(),new('a',64),time.GetUtcNow(),p,time).BindRun(Guid.NewGuid(),1),_=>{},time);owner.EnterPhase("SourceJournalDriving");return owner;
 }
 static async Task Until(Func<bool> p){for(var n=0;n<10000&&!p();n++)await Task.Yield();Assert.True(p());}
 [Fact]public async Task Three_actual_operations_of30_seconds_complete90_second_orchestration_under_original_per_IO60()
 {
  var time=new ManualPhysicalTime();using var owner=Owner(time);var gates=Enumerable.Range(0,3).Select(_=>new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();var entered=0;Task? retained=null;
  var running=NativeJournalDriverOrchestration.RunAsync(owner,async token=>{for(var n=0;n<3;n++){Interlocked.Increment(ref entered);await owner.RunIoAsync(_=>gates[n].Task,token);owner.ObserveProgress("ActualNativeJournalAck",n+1);}return 3;},task=>retained=task,default);
  for(var n=0;n<3;n++){await Until(()=>Volatile.Read(ref entered)==n+1);time.Advance(TimeSpan.FromSeconds(30));gates[n].SetResult(n);if(n<2)await Until(()=>Volatile.Read(ref entered)==n+2);}
  Assert.Equal(3,await running);Assert.NotNull(retained);Assert.True(retained.IsCompletedSuccessfully);Assert.Null(owner.Snapshot().Failure);Assert.Equal(3,owner.Snapshot().ProgressRevision);Assert.Equal(90,owner.Snapshot().Elapsed.TotalSeconds);Assert.True(await owner.JoinAsync());
 }
 [Fact]public async Task Single_operation_still_times_out_at_original60_and_ignored_physical_task_is_owned_until_join()
 {
  var time=new ManualPhysicalTime();using var owner=Owner(time);var ignored=new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);CancellationToken seen=default;Task? retained=null;
  var running=NativeJournalDriverOrchestration.RunAsync(owner,token=>owner.RunIoAsync(t=>{seen=t;return ignored.Task;},token),task=>retained=task,default);
  time.Advance(TimeSpan.FromSeconds(60));await Assert.ThrowsAnyAsync<Exception>(()=>running);Assert.True(seen.IsCancellationRequested);Assert.Equal("SUPERVISION.IO_TIMEOUT",owner.Snapshot().Failure!.Code);Assert.False(ignored.Task.IsCompleted);Assert.True(owner.Snapshot().UnjoinedEffects>0);ignored.SetResult(1);Assert.True(await owner.JoinAsync());Assert.NotNull(retained);Assert.True(retained.IsCompleted);
 }
 [Fact]public async Task Original_phase_and_total_reserve_watchdogs_cancel_orchestration_without_renewal()
 {
  var time=new ManualPhysicalTime();using var owner=Owner(time);var ignored=new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);Task? retained=null;
  var running=NativeJournalDriverOrchestration.RunAsync(owner,_=>ignored.Task,t=>retained=t,default);time.Advance(TimeSpan.FromSeconds(120));await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>running);Assert.Equal("SUPERVISION.PHASE_TIMEOUT",owner.Snapshot().Failure!.Code);Assert.Same(ignored.Task,retained);Assert.Equal(1,owner.Snapshot().UnjoinedEffects);ignored.SetResult(1);Assert.True(await owner.JoinAsync());Assert.Equal(240,owner.Profile.TotalSeconds);Assert.Equal(60,owner.Profile.CleanupReserveSeconds);Assert.Equal(40,owner.Profile.CleanupSeconds);
 }
 sealed class Epoch:IReplayMarketEpoch
 {
  public Guid Generation=>Guid.Empty;public bool Fail;public int Acks;public void Register(uint a,ushort b,string c,long d,bool e){}public void RegisterSource(uint a,ReadOnlySpan<uint> b){}public void AdvanceClock(DateTimeOffset a){}public void CompleteWarmup(uint a){}public void StopAdmission(){}public void Dispose(){}public ReplayPublications Apply(ReplayMarketFrame f)=>default;public void Acknowledge(ulong s){if(Fail)throw new IOException("Actual ACK rejected");Acks++;}
 }
 [Fact]public void Only_actual_successful_ACK_can_advance_original_progress_and_duplicate_witness_never_renews_it()
 {
  var time=new ManualPhysicalTime();using var owner=Owner(time);var actual=new Epoch();var p=new NativeJournalProgressEpoch(actual,owner);p.Apply(default);Assert.Equal(0,owner.Snapshot().ProgressRevision);actual.Fail=true;Assert.Throws<IOException>(()=>p.Acknowledge(1));Assert.Equal(0,owner.Snapshot().ProgressRevision);actual.Fail=false;p.Acknowledge(1);Assert.Equal(1,owner.Snapshot().ProgressRevision);p.Acknowledge(1);Assert.Equal(1,owner.Snapshot().ProgressRevision);
 }
}
