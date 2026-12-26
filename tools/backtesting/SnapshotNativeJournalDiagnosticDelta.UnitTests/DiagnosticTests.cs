using System.Text.Json;
using NSubstitute;
using Ifm.SnapshotNativeFeedOwner;
using Ifm.SnapshotNativeJournalOwner;
using Ifm.SnapshotNativeJournalRoot;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
public sealed class DiagnosticTests
{
 static AttemptSupervisor Owner(ManualPhysicalTime time)
 {
  var root=new DirectoryInfo(AppContext.BaseDirectory);while(root is not null&&!File.Exists(Path.Combine(root.FullName,".artifacts/sp16/native-mapping-owned-recipe-v9/physical-profile.json")))root=root.Parent;var bytes=File.ReadAllBytes(Path.Combine(root!.FullName,".artifacts/sp16/native-mapping-owned-recipe-v9/physical-profile.json"));var p=SupervisionProfile.Read(bytes,Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)));return new(p,AttemptBudgetIdentity.Create(Guid.NewGuid(),new('a',64),time.GetUtcNow(),p,time).BindRun(Guid.NewGuid(),1),_=>{},time);
 }
 [Fact]public async Task One_actual_cleanup_task_is_reserved_before_delegate_and_reused_with_three_existing_lifetimes()
 {
  var time=new ManualPhysicalTime();using var owner=Owner(time);var existing=Enumerable.Range(0,3).Select(_=>new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();foreach(var task in existing)owner.TrackEstablishedEffect(task.Task);
  var end=new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
  var cleanup=NativeJournalSingleCleanup.RunAsync(owner,ct=>{Assert.Equal(4,owner.Snapshot().UnjoinedEffects);Assert.Equal("Cleanup",owner.Snapshot().Phase);Assert.False(owner.Snapshot().UntrackedPhysicalEffects);entered.SetResult();return end.Task;});await entered.Task;
  end.SetResult(7);Assert.Equal(7,await cleanup);foreach(var task in existing)task.SetResult();Assert.True(await owner.JoinAsync());Assert.Equal(0,owner.Snapshot().UnjoinedEffects);
 }
 [Fact]public async Task Saturated_four_actual_effects_start_zero_extra_cleanup_delegates_and_keep_every_task_owned()
 {
  var time=new ManualPhysicalTime();using var owner=Owner(time);var existing=Enumerable.Range(0,4).Select(_=>new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();foreach(var task in existing)owner.TrackEstablishedEffect(task.Task);var invoked=0;
  await Assert.ThrowsAsync<SupervisionException>(()=>NativeJournalSingleCleanup.RunAsync(owner,_=>{invoked++;return Task.FromResult(true);}));Assert.Equal(0,invoked);Assert.Equal(4,owner.Snapshot().UnjoinedEffects);Assert.False(owner.Snapshot().UntrackedPhysicalEffects);foreach(var task in existing)task.SetResult();Assert.True(await owner.JoinAsync());
 }
 [Fact]public async Task Original_cleanup40_deadline_still_retains_ignored_actual_work_until_join()
 {
  var time=new ManualPhysicalTime();using var owner=Owner(time);var end=new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);CancellationToken observed=default;
  var cleanup=NativeJournalSingleCleanup.RunAsync(owner,ct=>{observed=ct;started.SetResult();return end.Task;});await started.Task;time.Advance(TimeSpan.FromSeconds(40));await Assert.ThrowsAsync<SupervisionException>(()=>cleanup);Assert.True(observed.IsCancellationRequested);Assert.Equal(1,owner.Snapshot().UnjoinedEffects);Assert.False(owner.Snapshot().UntrackedPhysicalEffects);end.SetResult(1);Assert.True(await owner.JoinAsync());
 }
 [Fact]public void Diagnostic_accepts_only_original_first20_window_and_rejects_full_case_before_native_or_SQL()
 {
  using var doc=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"native-source-shape.json")));var original=doc.RootElement.GetProperty("Request").Deserialize<NativeFeedOwnedRequest>()!;Assert.Throws<InvalidDataException>(()=>NativeJournalDiagnosticWindow.Require(original));var diagnostic=original with{BusinessStartUtc=original.InitialUtc.AddMinutes(5),EndExclusiveUtc=original.InitialUtc.AddMinutes(20)};NativeJournalDiagnosticWindow.Require(diagnostic);Assert.Same(original.Source,diagnostic.Source);Assert.Equal(original.Archive,diagnostic.Archive);Assert.Equal(original.OriginalDefinitions,diagnostic.OriginalDefinitions);Assert.Equal(original.PreparedDefinitions,diagnostic.PreparedDefinitions);Assert.Throws<InvalidDataException>(()=>NativeJournalDiagnosticWindow.Require(diagnostic with{EndExclusiveUtc=diagnostic.EndExclusiveUtc.AddTicks(1)}));
 }
 [Fact]public async Task Timing_wrapper_preserves_actual_head_and_page_calls_exactly_and_records_both_separately()
 {
  var actual=Substitute.For<IEsDailyBoundedOriginalJournalReader>();actual.Limits.Returns(new EsDailyJournalReadLimits(4096,64,64,4096,1048576,2097152,4194304,16777216,64,100000));actual.HeadAsync("exact",default).Returns(3L);var page=new EsDailyBoundedSourcePage(3,[]);actual.ReadAsync("exact",0,3,default).Returns(page);var timings=new ReplayStageTimings();timings.Enable();var reader=new NativeJournalTimedOriginalReader(actual,timings);
  Assert.Equal(3,await reader.HeadAsync("exact",default));Assert.Same(page,await reader.ReadAsync("exact",0,3,default));Assert.Equal(actual.Limits,reader.Limits);Assert.Equal(1,Assert.Single(timings.Snapshot().Owners.Where(x=>x.Name=="ActualSqlOriginalHead")).Succeeded);Assert.Equal(1,Assert.Single(timings.Snapshot().Owners.Where(x=>x.Name=="ActualSqlOriginalPage")).Succeeded);Assert.True(timings.Snapshot().Complete);
 }
}
