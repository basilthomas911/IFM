using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.Control;
namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;
public sealed class BacktestingResidentIndependentItiGraphTests
{
 sealed class Source:IBacktestingResidentSourceTrades,IBacktestingResidentSourceSignals
 {
  public readonly BacktestingResidentSignalBuffer Signals=new();public int RowCount=>4;public int ConsumedRows=>4;public int SignalCount=>Signals.SignalCount;public BacktestingResidentSourceSignal SignalAt(int i)=>Signals.SignalAt(i);public BacktestingResidentSourceTrade? TradeAt(int i)=>new(i+1,(i+1)*1000000000L,(i+1)*1000000000L,6000+i);
 }
 static Source Facts(){var s=new Source();s.Signals.Append(new(0,1,1000000000,1,"Bull",6000,"TrendDirectionChanged","UpTrend"));s.Signals.Append(new(1,2,2000000000,2,"Bull",6010,"TrendOvershootExtended","UpTrend"));s.Signals.Append(new(1,2,2000000000,3,"Bear",6010,"Trending","DownTrend"));s.Signals.Append(new(2,3,3000000000,4,"Bear",6005,"TrendOvershootReversal","DownTrend"));s.Signals.Append(new(3,4,4000000000,5,"Bear",6000,"TrendDirectionChanged","DownTrend"));return s;}
 static BacktestingResidentOutput Output(Source source,int rows=3,int signals=4)
 {
  var id=Guid.NewGuid();var epoch=Guid.NewGuid();var at=DateTimeOffset.UtcNow;return new(new(id,1,1,Guid.NewGuid(),"Completed",new('a',64),"","","Unit",at,at,true),Guid.NewGuid(),1,["MorningBull"],"Completed","NotRequested",null,null,SessionDate:new(2026,11,4),SourceEpoch:epoch){RuntimeView=new(id,1,1,epoch,0,[],false){SourceProgress=new(id,epoch,source,rows){ConsumedSignals=signals}}};
 }
 static JsonElement Wire(object x)=>JsonSerializer.SerializeToElement(x,new JsonSerializerOptions(JsonSerializerDefaults.Web){Converters={new JsonStringEnumConverter()}});
 [Fact]public void Filtered_None_has_no_workflow_rows_but_all_consumed_native_legend_events_remain_in_ITI_graph()
 {
  var output=Output(Facts());var page=Wire(BacktestingResidentDisplayProjection.Display(output));Assert.Empty(page.GetProperty("rows").EnumerateArray());Assert.Equal(0,page.GetProperty("totalRows").GetInt32());var graph=page.GetProperty("snapshot").GetProperty("signals");Assert.Equal(3,graph.GetArrayLength());Assert.Equal(new[]{"Up","OvershootExtended","OvershootReversal"},graph.EnumerateArray().Select(s=>s.GetProperty("direction").GetString()));Assert.Equal(new[]{6000d,6010d,6005d},graph.EnumerateArray().Select(s=>s.GetProperty("price").GetDouble()));Assert.DoesNotContain(graph.EnumerateArray(),s=>s.GetProperty("utcSeconds").GetDouble()==4);
 }
 [Fact]public void Native_signal_graph_survives_binary_metadata_reload_without_prepared_payload_or_strategy_replay()
 {
  var output=Output(Facts());var input=new BacktestingStartInput(Guid.NewGuid(),new(2026,11,4),new(2026,11,4),100000,new('a',64),new('b',64));var save=new BacktestingResidentSaveSnapshot(output.Run,output.PreparedSessionId,1,output.Strategies,"Completed",null,null,new(),input,[]){SourceEpoch=output.SourceEpoch,RuntimeView=output.RuntimeView};var captured=BacktestingResidentSavedResultCapture.Capture(save);Assert.Equal(4,captured.SourceSignals.Length);var reloaded=BacktestingResidentSavedResultCodec.Decode(BacktestingResidentSavedResultCodec.Encode(captured));Assert.Equal(captured.SourceSignals.ToArray(),reloaded.SourceSignals.ToArray());var page=Wire(BacktestingResidentSavedDisplayProjection.Display(reloaded.ToOutput(new("db",1,new('a',64))),[],0,0,new Dictionary<Guid,string>()));Assert.Empty(page.GetProperty("rows").EnumerateArray());Assert.Equal(3,page.GetProperty("snapshot").GetProperty("signals").GetArrayLength());
 }
 [Fact]public void Older_saved_metadata_without_native_signal_coverage_remains_safe_for_HTTP_result_listing()
 {
  var output=Output(Facts());var input=new BacktestingStartInput(Guid.NewGuid(),new(2026,11,4),new(2026,11,4),100000,new('a',64),new('b',64));var save=new BacktestingResidentSaveSnapshot(output.Run,output.PreparedSessionId,1,output.Strategies,"Completed",null,null,new(),input,[]){SourceEpoch=output.SourceEpoch};var record=BacktestingResidentSavedResultCapture.Capture(save);Assert.True(record.SourceSignals.IsDefault);var listed=Wire(record);Assert.False(listed.TryGetProperty("sourceSignals",out _));
 }
 [Fact]public void Only_consumed_source_cut_is_captured_and_non_ITI_price_milestones_are_never_synthesized_as_signals()
 {
  var source=Facts();var output=Output(source);Assert.Equal(4,BacktestingResidentSignalCapture.Capture(output.RuntimeView).Length);Assert.Throws<InvalidDataException>(()=>BacktestingResidentSignalCapture.Capture(Output(source,3,5).RuntimeView));var empty=Output(new Source(),3,0);var page=Wire(BacktestingResidentDisplayProjection.Display(empty));Assert.Empty(page.GetProperty("snapshot").GetProperty("signals").EnumerateArray());
 }
 sealed class RunnerSink:IBacktestingRuntimeResultSink
 {
  public IBacktestingResidentSourceTrades? Source;public int Groups;
  public void BindSourceTrades(Guid run,Guid epoch,IBacktestingResidentSourceTrades source)=>Source=source;
  public void PublishRuntime(BacktestingResidentRuntimeBatch batch)=>Groups++;
  public void Publish(BacktestingResidentResultBatch batch)=>throw new InvalidOperationException("Typed result required");
 }
 [Fact]public async Task Actual_runner_retains_native_ITIs_before_disabled_strategy_router_returns_None()
 {
  const string root=@"D:\IFM\Backtesting\SnapshotApplicationAcceptance\3a57351236e0\current-morning-bull-inputs-v1";var json=new JsonSerializerOptions{PropertyNameCaseInsensitive=true,Converters={new JsonStringEnumConverter()}};
  var payload=JsonSerializer.Deserialize<BacktestingPreparedSessionPayload>(File.ReadAllBytes(Path.Combine(root,"prepared-session.json")),json)!;var configuration=JsonSerializer.Deserialize<BacktestingPreparedSavedConfiguration>(File.ReadAllBytes(Path.Combine(root,"configuration.json")),json)!;var prepared=new BacktestingPreparedResidentContext(Guid.NewGuid(),configuration.Definition.ProfileId,configuration.Definition.Revision,payload.SessionDate,configuration.Sessions.Single().PayloadSha256,payload,1,configuration.Definition);
  var sink=new RunnerSink();var run=new BacktestingResidentRunContext(Guid.NewGuid(),1,prepared.PreparedSessionId,prepared.Revision,[],new(Guid.NewGuid(),payload.SessionDate,payload.SessionDate,100000,new('a',64),new('b',64))){Results=sink};var result=await new TomasAI.IFM.Application.Backtesting.Resident.Runner.BacktestingTypedPreparedWorkflowRunner(prepared).RunAsync(run,default);
  var signals=Assert.IsAssignableFrom<IBacktestingResidentSourceSignals>(sink.Source);Assert.True(signals.SignalCount>0);Assert.Equal(result.Data.GetProperty("ItiTriggers").GetInt32(),signals.SignalCount);Assert.Equal(0,sink.Groups);Assert.True(result.Data.GetProperty("RoutingNone").GetInt32()>0);
  var now=DateTimeOffset.UtcNow;var output=new BacktestingResidentOutput(new(run.RunId,1,1,Guid.NewGuid(),"Completed",new('a',64),"","","Unit",now,now,true),run.PreparedSessionId,1,[],"Completed","NotRequested",result,null,SessionDate:payload.SessionDate,SourceEpoch:run.SourceEpoch){RuntimeView=new(run.RunId,1,1,run.SourceEpoch,0,[],false){SourceProgress=new(run.RunId,run.SourceEpoch,sink.Source!,sink.Source!.ConsumedRows){ConsumedSignals=signals.SignalCount}}};var page=Wire(BacktestingResidentDisplayProjection.Display(output));Assert.Empty(page.GetProperty("rows").EnumerateArray());var expected=Enumerable.Range(0,signals.SignalCount).Select(signals.SignalAt).Count(s=>s.Mode is "TrendDirectionChanged" or "TrendOvershootExtended" or "TrendOvershootReversal");Assert.True(expected>0);Assert.Equal(expected,page.GetProperty("snapshot").GetProperty("signals").GetArrayLength());
 }
 [Fact]public async Task Single_producer_chunk_growth_publishes_readonly_slots_without_missing_or_rewriting_prior_native_events()
 {
  var buffer=new BacktestingResidentSignalBuffer();const int total=1000;var producer=Task.Run(()=>{for(var i=0;i<total;i++)buffer.Append(new(i,i,i,i,"Bull",6000+i,"TrendDirectionChanged","UpTrend"));});var seen=0;while(!producer.IsCompleted||seen<buffer.SignalCount){var count=buffer.SignalCount;while(seen<count){var signal=buffer.SignalAt(seen);Assert.Equal(seen,signal.NativeSequence);Assert.Equal(6000+seen,signal.Price);seen++;}await Task.Yield();}await producer;Assert.Equal(total,seen);Assert.Equal(6000,buffer.SignalAt(0).Price);Assert.Throws<ArgumentOutOfRangeException>(()=>buffer.SignalAt(total));
 }
}
