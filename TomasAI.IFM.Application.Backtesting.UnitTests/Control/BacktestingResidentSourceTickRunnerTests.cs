using System.Globalization;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Resident.Runner;
namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;
public sealed class BacktestingResidentSourceTickRunnerTests
{
 [Theory]
 [InlineData("Prepared.ExistingAsymmetricIti.v1")]
 [InlineData("ES.Daily.NativePriceMilestone.v1")]
 public void Typed_capture_retains_explicit_dispatch_kind_without_inferring_from_signal_mode(string dispatchKind)
 {
  var sourceEpoch=Guid.NewGuid().ToString("D");
  var trigger=new EsDailySnapshotCaptureTrigger("ResidentPrepared","PublicationKindAudit",Guid.NewGuid(),sourceEpoch,1,1793802600000000000,1793802600000001000,
   PublicationKind:dispatchKind,PublicationId:"producer-dispatch-identity",TriggerFacts:EsDailyField<EsDailyTrigger>.Present(new(){Mode=EsDailyField<string>.Present("Trending")}));
  var prepared=new EsDailyRuntimePreparedContext(Array.Empty<EsDailyStrategySnapshot>());
  var group=new EsDailyRuntimeCaptureOwner().Capture(trigger,null,prepared);
  Assert.Equal(dispatchKind,group.Trigger.PublicationKind);
  Assert.Equal(4,group.Snapshots.Length);
  foreach(var handle in group.Snapshots)
  {
   Assert.Equal(dispatchKind,handle.Facts.Trigger.Value!.PublicationKind.Value);
   Assert.Equal("producer-dispatch-identity",handle.Facts.Trigger.Value.PublicationId.Value);
   Assert.Equal("Trending",handle.Facts.Trigger.Value.Mode.Value);
  }
 }
 sealed class Sink:IBacktestingRuntimeResultSink
 {
  public IBacktestingResidentSourceTrades? Source;public int Groups;
  public void BindSourceTrades(Guid run,Guid epoch,IBacktestingResidentSourceTrades source){Assert.Equal(0,source.ConsumedRows);Source=source;}
  public void PublishRuntime(BacktestingResidentRuntimeBatch batch)=>Groups++;
  public void Publish(BacktestingResidentResultBatch batch)=>throw new InvalidOperationException("Typed output required");
 }
 [Fact]public async Task Actual_nonfinancial_runner_exposes_all_consumed_source_trades_including_seed_and_last_without_extra_workflows()
 {
  const string root=@"D:\IFM\Backtesting\SnapshotApplicationAcceptance\3a57351236e0\current-morning-bull-inputs-v1";
  var json=new JsonSerializerOptions{PropertyNameCaseInsensitive=true,Converters={new JsonStringEnumConverter()}};
  var payload=JsonSerializer.Deserialize<BacktestingPreparedSessionPayload>(File.ReadAllBytes(Path.Combine(root,"prepared-session.json")),json)!;
  var config=JsonSerializer.Deserialize<BacktestingPreparedSavedConfiguration>(File.ReadAllBytes(Path.Combine(root,"configuration.json")),json)!;
  var prepared=new BacktestingPreparedResidentContext(Guid.NewGuid(),config.Definition.ProfileId,config.Definition.Revision,payload.SessionDate,config.Sessions.Single().PayloadSha256,payload,1,config.Definition);
  var sink=new Sink();var run=new BacktestingResidentRunContext(Guid.NewGuid(),1,prepared.PreparedSessionId,prepared.Revision,["MorningBull"],new(Guid.NewGuid(),payload.SessionDate,payload.SessionDate,100000,new('a',64),new('b',64))){Results=sink};
  var result=await new BacktestingTypedPreparedWorkflowRunner(prepared).RunAsync(run,default);
  Assert.Equal(payload.ReplayRecords.Length,sink.Source!.ConsumedRows);
  var actual=Enumerable.Range(0,sink.Source.ConsumedRows).Select(sink.Source.TradeAt).Where(x=>x.HasValue).Select(x=>x!.Value).ToArray();
  var expected=payload.ReplayRecords.Where(r=>r.Kind==BacktestingPreparedReplayKind.Trade).ToArray();Assert.Equal(expected.Length,actual.Length);
  for(var i=0;i<expected.Length;i++){Assert.Equal(expected[i].OriginalSequence,actual[i].OriginalOrdinal);Assert.Equal(expected[i].EventNs,actual[i].EventNs);Assert.Equal(decimal.Parse(expected[i].TradePrice!.ExactText!,CultureInfo.InvariantCulture),actual[i].Price);}
  Assert.Equal(result.Data.GetProperty("Groups").GetInt32(),sink.Groups);Assert.Equal(expected[0].OriginalSequence,actual[0].OriginalOrdinal);Assert.Equal(expected[^1].OriginalSequence,actual[^1].OriginalOrdinal);
 }
}
