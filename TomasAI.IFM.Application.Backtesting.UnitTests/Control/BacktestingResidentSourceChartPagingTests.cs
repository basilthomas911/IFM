using System.Globalization;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;
public sealed class BacktestingResidentSourceChartPagingTests
{
 sealed class Source(int rows):IBacktestingResidentSourceTrades
 {
  internal readonly List<int> Reads=[];public int RowCount=>rows;public int ConsumedRows=>rows;
  public BacktestingResidentSourceTrade? TradeAt(int i){Assert.InRange(i,0,rows-1);Reads.Add(i);return new(190524+i,1793716200000000000+(i+1)/2*1000000L,1793716200000001000+(i+1)/2*1000000L,7580m+i%100*.25m);}
 }
 static BacktestingResidentOutput Output(Source source)
 {
  var run=Guid.NewGuid();var epoch=Guid.NewGuid();var at=DateTimeOffset.UnixEpoch;
  return new(new(run,7,3,Guid.NewGuid(),"Completed",new('a',64),"","","Unit",at,at,true),Guid.NewGuid(),1,["MorningBull"],"Completed","NotRequested",null,null,SessionDate:new(2026,11,3),SourceEpoch:epoch)
   {RuntimeView=new(run,7,3,epoch,0,[],false){SourceProgress=new(run,epoch,source,source.ConsumedRows)}};
 }
 static JsonElement Page(BacktestingResidentOutput output,string? after=null,int limit=2048)=>JsonSerializer.SerializeToElement(BacktestingResidentDisplayProjection.Charts(output,null,after,limit),new JsonSerializerOptions(JsonSerializerDefaults.Web));
 [Fact]public void Full_114371_trade_session_is_returned_once_in_order_with_exact_fields_and_bounded_pages()
 {
  var source=new Source(114371);var output=Output(source);string? cursor=null;var count=0;var pages=0;string? previousTime=null;var duplicateBoundary=false;
  do
  {
   var page=Page(output,cursor);Assert.InRange(System.Text.Encoding.UTF8.GetByteCount(page.GetRawText()),1,BacktestingResidentDisplayProjection.MaximumResponseBytes);
   var ticks=page.GetProperty("sourceTicks");var points=page.GetProperty("charts").GetProperty("ES").GetProperty("series")[0].GetProperty("points");Assert.Equal(ticks.GetArrayLength(),points.GetArrayLength());
   Assert.InRange(ticks.GetArrayLength(),1,2048);if(previousTime==ticks[0].GetProperty("eventNs").GetString())duplicateBoundary=true;
   foreach(var tick in ticks.EnumerateArray())
   {
    Assert.Equal(count,tick.GetProperty("sourceIndex").GetInt32());Assert.Equal(190524+count,tick.GetProperty("originalOrdinal").GetInt64());
    Assert.Equal(1793716200000000000+(count+1)/2*1000000L,long.Parse(tick.GetProperty("eventNs").GetString()!,CultureInfo.InvariantCulture));
    Assert.Equal(7580m+count%100*.25m,decimal.Parse(tick.GetProperty("price").GetString()!,CultureInfo.InvariantCulture));count++;
   }
   previousTime=ticks[ticks.GetArrayLength()-1].GetProperty("eventNs").GetString();cursor=page.GetProperty("history").GetProperty("nextCursor").GetString();pages++;
   Assert.False(page.GetProperty("displayTruncated").GetBoolean());if(!page.GetProperty("history").GetProperty("hasMore").GetBoolean())break;
  }while(true);
  Assert.Equal(114371,count);Assert.Equal(56,pages);Assert.True(duplicateBoundary);Assert.Equal(Enumerable.Range(0,count),source.Reads);
  Assert.Empty(Page(output,cursor).GetProperty("sourceTicks").EnumerateArray());Assert.Equal(count,source.Reads.Count);
 }
 [Fact]public void Cursor_is_fenced_to_run_generation_epoch_and_consumed_prefix_and_page_size_is_finite()
 {
  var output=Output(new(4096));var cursor=Page(output).GetProperty("history").GetProperty("nextCursor").GetString()!;
  var parts=cursor.Split(':');foreach(var slot in new[]{1,2,3,4}){var foreign=(string[])parts.Clone();foreign[slot]=slot==2?"8":slot==4?"9999":new string('0',32);Assert.Equal(409,Assert.Throws<BacktestingControlFailure>(()=>Page(output,string.Join(':',foreign))).Status);}
  Assert.Equal(400,Assert.Throws<BacktestingControlFailure>(()=>Page(output,null,2049)).Status);
 }
}
