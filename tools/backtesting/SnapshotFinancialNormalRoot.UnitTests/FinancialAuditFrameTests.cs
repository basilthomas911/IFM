using System.Text.Json;
using Ifm.SnapshotFinancialNormalRoot;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Shared.EventModelActor;
public sealed class FinancialAuditFrameTests
{
 static EsDailyStrategySnapshot[] OriginalSnapshots()
 {
  var d=new DirectoryInfo(AppContext.BaseDirectory);while(d is not null&&!Directory.Exists(Path.Combine(d.FullName,"tools/backtesting/SnapshotPreparationController")))d=d.Parent;
  using var document=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(d!.FullName,".artifacts/sp10/provenance-rebound-sp11c-v1/20261220T050720383308Z/matrix12/MorningBull.StatefulOneShot/case.json")));
  return document.RootElement.GetProperty("snapshots").EnumerateArray().Select(x=>x.Deserialize<EsDailyStrategySnapshot>(EsDailySnapshotJson.CreateOptions())!).GroupBy(s=>s.Identity.GroupId).Select(g=>g.First()).ToArray();
 }
 static EsDailyAuditSinkOptions Options()=>new(32,67108864,16,8388608,16,TimeSpan.FromSeconds(2),TimeSpan.FromSeconds(1),TimeSpan.FromSeconds(4));
 [Fact] public async Task Slow_audit_does_not_hold_financial_frame_and_retains_writer_until_completion()
 {
  await using var f=new FinancialFrameLeaseTests.Fixture();var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
  Func<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events.EsDailyAuditEvent,CancellationToken,Task<EsDailyAuditAppendReceipt>> append=async(e,ct)=>{entered.TrySetResult();await release.Task.WaitAsync(ct);return new(null,"ControlledUnknown","No actual SQL");};
  await using var sink=new FinancialCausalAuditSink(f.Work,f.Clock,f.Owner,Options(),new(64,1048576,32768),4,16,append);
  await sink.StartAsync(default);sink.BindIndependentAppend(append);
  var root=f.Work.BeginFrame(1);using(f.Work.EnterRoot(root)){await sink.RecordSnapshotAsync(OriginalSnapshots()[0],default);await entered.Task.WaitAsync(TimeSpan.FromSeconds(1));Assert.Equal(0,f.Work.CaptureUsage().PendingReceipts);await f.Work.CompleteCurrentFrameAsync(default).AsTask().WaitAsync(TimeSpan.FromSeconds(1));Assert.False(sink.WriterCompletion.IsCompleted);}
  release.SetResult();await sink.DrainCurrentFrameAsync(default);await sink.StopAsync(default);Assert.True(sink.WriterCompletion.IsCompletedSuccessfully);
 }
 [Fact] public async Task Audit_failure_is_visible_without_a_financial_deferred_receipt()
 {
  await using var f=new FinancialFrameLeaseTests.Fixture();Func<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events.EsDailyAuditEvent,CancellationToken,Task<EsDailyAuditAppendReceipt>> append=(e,ct)=>Task.FromResult(new EsDailyAuditAppendReceipt(null,"ControlledFailure","No actual SQL"));
  await using var sink=new FinancialCausalAuditSink(f.Work,f.Clock,f.Owner,Options(),new(64,1048576,32768),4,16,append);await sink.StartAsync(default);sink.BindIndependentAppend(append);
  var root=f.Work.BeginFrame(1);using(f.Work.EnterRoot(root)){await sink.RecordSnapshotAsync(OriginalSnapshots()[0],default);await f.Work.CompleteCurrentFrameAsync(default).AsTask().WaitAsync(TimeSpan.FromSeconds(1));}
  await sink.DrainCurrentFrameAsync(default);Assert.Equal(1,sink.Status.AppendUnconfirmed);await sink.StopAsync(default);
 }
}

