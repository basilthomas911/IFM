using System.Text.Json;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed class AuditReservationTests
{
 [Theory][InlineData(1048576,true)][InlineData(4194304,false)]public async Task Declared_payload_working_set_fits_unchanged_64MiB_budget_or_drops_visibly(int payload,bool accepted)
 {
  var repo=new DirectoryInfo(AppContext.BaseDirectory);while(repo is not null&&!Directory.Exists(Path.Combine(repo.FullName,"tools/backtesting/fixtures")))repo=repo.Parent;
  using var doc=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(repo!.FullName,"tools/backtesting/fixtures/es-daily-snapshot/v1/morning-bull-profit.opening-group.json")));var snapshot=doc.RootElement.GetProperty("snapshots")[0].Deserialize<EsDailyStrategySnapshot>(EsDailySnapshotJson.CreateOptions())!;int calls=0;
  await using var sink=new EsDailyBoundedAuditSink((e,t)=>{calls++;return Task.FromResult(new EsDailyAuditAppendReceipt(true,null,null,true,true));},new(32,67108864,16,8388608,16,TimeSpan.FromSeconds(5),TimeSpan.FromSeconds(2),TimeSpan.FromSeconds(8)),new(128,payload,100000),TimeProvider.System);
  await sink.StartAsync(default);await sink.RecordSnapshotAsync(snapshot,default);await sink.DrainAsync(default);await sink.StopAsync(default);Assert.Equal(accepted?1:0,calls);Assert.Equal(accepted?0:1,sink.Status.Dropped);Assert.Equal(accepted?1:0,sink.Status.Committed);if(!accepted)Assert.Contains(sink.Status.Diagnostics,d=>d.Category=="QueueOverflow");
 }
 [Fact]public void Probe_preflight_rejects_inconsistent_declared_memory_before_work(){AuditProbeReservation.RequireSingleFactCapacity(1048576,67108864);Assert.Throws<InvalidDataException>(()=>AuditProbeReservation.RequireSingleFactCapacity(4194304,67108864));}
 [Fact]public void Failure_text_is_bounded_and_removes_password_literals(){var text=AuditProbeDiagnostics.SafeMessage("failure password=controlled; "+new string('x',5000))!;Assert.DoesNotContain("controlled",text);Assert.True(text.Length<=4096);}
}
