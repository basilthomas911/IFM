using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.RunHost.Charts;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
public sealed class ChartFileEffectsTests
{
 sealed class Reader:IBacktestingChartProjectionReader
 {
  public Task<BacktestingChartProjectionBatch> ReadAsync(BacktestingChartReadContext c,CommittedMarketChartCursor? after,int limit,CancellationToken token)=>Task.FromResult(new BacktestingChartProjectionBatch(null,false,[new("original-price","price","ES","blue",c.LogicalUtc,6000)]));
 }
 [Fact]public async Task Actual_chart_cache_write_move_read_and_archive_are_guarded()
 {
  var root=Path.Combine(Path.GetTempPath(),"ifm-w10-chart-fileeffects-"+Guid.NewGuid().ToString("N"));var run=Guid.NewGuid();var worker=Guid.NewGuid();var h=new string('a',64);
  using var access=new CaseAccessSession(new(1,new(run,1,1,h,h),[new("owned-file","read",root,true),new("owned-file","write",root,true),new("owned-file","provision",root,true),new("owned-file","retire",root,true)]),()=>{});NormalEffectAccess.Install(access);
  var context=new BacktestingChartReadContext(run,1,worker,Guid.NewGuid(),"ES20261218",new(2026,11,4),DateTimeOffset.Parse("2026-11-04T14:34:00Z"));
  try
  {
   var publisher=new BacktestingChartPublisher(run,1,worker,()=>[context],new Reader(),root);
   await publisher.PollOnceAsync(default);var page=await publisher.GetAsync();Assert.NotNull(page);Assert.Single(page.Charts["price"].Series[0].Points);
   var archive=await publisher.CompleteAndArchiveAsync(default);Assert.True(File.Exists(archive.Path));Assert.True(archive.Bytes>0);
   var audit=access.Snapshot();Assert.False(audit.Faulted);Assert.Contains(audit.OriginalReceipts,r=>r.Capability=="owned-file"&&r.Mode.Equals("Write",StringComparison.OrdinalIgnoreCase)&&r.Kind=="Observed");Assert.Contains(audit.OriginalReceipts,r=>r.Capability=="owned-file"&&r.Mode.Equals("Read",StringComparison.OrdinalIgnoreCase)&&r.Kind=="Observed");
   Assert.DoesNotContain(Directory.GetFiles(root,"*",SearchOption.AllDirectories),p=>p.EndsWith(".tmp",StringComparison.Ordinal));
  }
  finally{if(Directory.Exists(root))Directory.Delete(root,true);}
 }
}
