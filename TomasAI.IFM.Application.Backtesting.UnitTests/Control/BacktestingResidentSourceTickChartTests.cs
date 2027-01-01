using System.Collections.Immutable;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;
public sealed class BacktestingResidentSourceTickChartTests
{
 sealed class Source(params BacktestingResidentSourceTrade?[] rows):IBacktestingResidentSourceTrades
 {public int Count;public int RowCount=>rows.Length;public int ConsumedRows=>Count;public BacktestingResidentSourceTrade? TradeAt(int i){Assert.InRange(i,0,Count-1);return rows[i];}}
 static BacktestingResidentOutput Output(Guid id,Guid epoch,BacktestingResidentSourceProgress progress)
 {var at=DateTimeOffset.UtcNow;return new(new(id,1,1,Guid.NewGuid(),"Running",new('a',64),"","","Unit",at,at,false),Guid.NewGuid(),1,["MorningBull"],"Running","NotRequested",null,null,SessionDate:new(2026,11,4),SourceEpoch:epoch)
  {RuntimeView=new(id,1,1,epoch,0,[],false){SourceProgress=progress}};}
 static JsonElement Chart(BacktestingResidentOutput output)=>JsonSerializer.SerializeToElement(BacktestingResidentDisplayProjection.Charts(output,null),new JsonSerializerOptions(JsonSerializerDefaults.Web));
 [Fact]public void Seed_no_wave_last_and_duplicate_timestamp_ticks_are_kept_without_future_rows()
 {
  var id=Guid.NewGuid();var epoch=Guid.NewGuid();var source=new Source(new BacktestingResidentSourceTrade(10,1000000000,1000000001,6000),new BacktestingResidentSourceTrade(11,1000000000,1000000002,6001),null,new BacktestingResidentSourceTrade(13,2000000000,2000000001,6002)){Count=2};
  var partial=Output(id,epoch,new(id,epoch,source,2));source.Count=4;
  var points=Chart(partial).GetProperty("charts").GetProperty("ES").GetProperty("series")[0].GetProperty("points");
  Assert.Equal(2,points.GetArrayLength());Assert.Equal(points[0][0].GetDouble(),points[1][0].GetDouble());Assert.Equal(6000,points[0][1].GetDouble());Assert.Equal(6001,points[1][1].GetDouble());
  var all=Chart(partial with{RuntimeView=partial.RuntimeView! with{SourceProgress=new(id,epoch,source,4)}});
  Assert.Equal(3,all.GetProperty("charts").GetProperty("ES").GetProperty("series")[0].GetProperty("points").GetArrayLength());
  Assert.Equal("AuthoritativeConsumedSourceOrder",all.GetProperty("metrics").GetProperty("sourceSeriesSemantics").GetString());
 }
 [Fact]public void Foreign_run_or_epoch_source_is_rejected()
 {var id=Guid.NewGuid();var epoch=Guid.NewGuid();var source=new Source(){Count=0};Assert.Throws<BacktestingControlFailure>(()=>Chart(Output(id,epoch,new(Guid.NewGuid(),epoch,source,0))));Assert.Throws<BacktestingControlFailure>(()=>Chart(Output(id,epoch,new(id,Guid.NewGuid(),source,0))));}
 [Fact]public void Source_view_exists_before_first_strategy_batch_and_freezes_consumed_cut()
 {var id=Guid.NewGuid();var epoch=Guid.NewGuid();var source=new Source(new BacktestingResidentSourceTrade(1,1,1,1)){Count=0};var run=new BacktestingResidentRunContext(id,1,Guid.NewGuid(),1,["MorningBull"],new(Guid.NewGuid(),new(2026,11,4),new(2026,11,4),1,new('a',64),new('b',64))){SourceEpoch=epoch};var buffer=new BacktestingResidentResultBuffer(run,()=>throw new InvalidOperationException("Not a workflow decision"));buffer.BindSourceTrades(id,epoch,source);var before=buffer.RuntimeView(1,false)!;Assert.Empty(before.Batches);source.Count=1;Assert.Equal(0,before.SourceProgress!.ConsumedRows);Assert.Equal(1,buffer.RuntimeView(1,false)!.SourceProgress!.ConsumedRows);}
 [Fact]public void More_than_old_display_bound_is_paged_without_decimation_or_truncation()
 {var id=Guid.NewGuid();var epoch=Guid.NewGuid();var source=new Source(Enumerable.Range(0,16385).Select(i=>(BacktestingResidentSourceTrade?)new BacktestingResidentSourceTrade(i,i,i,6000)).ToArray()){Count=16385};var page=Chart(Output(id,epoch,new(id,epoch,source,16385)));Assert.Equal(2048,page.GetProperty("sourceTicks").GetArrayLength());Assert.True(page.GetProperty("history").GetProperty("hasMore").GetBoolean());Assert.False(page.GetProperty("displayTruncated").GetBoolean());}
}
