using System.Globalization;
namespace TomasAI.IFM.Application.Backtesting.Control;
internal static partial class BacktestingResidentDisplayProjection
{
 internal const int MaximumSourceChartPage=2048;
 static object RuntimeSourceCharts(BacktestingResidentOutput output,string? selectedDate,string? after,int limit)
 {
  if(limit is<1 or>MaximumSourceChartPage)throw new BacktestingControlFailure(400,"BACKTEST.RESIDENT.CHART_PAGE_LIMIT_INVALID");
  var view=output.RuntimeView!;var progress=view.SourceProgress!;
  var date=output.SessionDate?.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)??"";
  if(!string.IsNullOrEmpty(selectedDate)&&selectedDate!=date)throw new BacktestingControlFailure(404,"BACKTEST.RESIDENT.SESSION_NOT_IN_CURRENT_RUN");
  if(progress.RunId!=output.Run.RunId||progress.SourceEpoch!=view.SourceEpoch||progress.ConsumedRows<0||
    progress.Source.RowCount>BacktestingPreparedCausalSource.MaximumTrades||progress.ConsumedRows>progress.Source.RowCount||progress.ConsumedRows>progress.Source.ConsumedRows)
   throw new BacktestingControlFailure(409,"BACKTEST.RESIDENT.SOURCE_VIEW_SCOPE_INVALID");
  var start=SourceChartCursor(output,after,progress.ConsumedRows);var end=Math.Min(progress.ConsumedRows,checked(start+limit));
  var ticks=new List<object>();var points=new List<double[]>();long? through=null;
  for(var index=start;index<end;index++)if(progress.Source.TradeAt(index) is{} row)
  {
   ticks.Add(new{SourceIndex=index,row.OriginalOrdinal,EventNs=row.EventNs.ToString(CultureInfo.InvariantCulture),
    AvailableNs=row.AvailableNs.ToString(CultureInfo.InvariantCulture),Price=row.Price.ToString("G29",CultureInfo.InvariantCulture)});
   points.Add([row.EventNs/1_000_000_000d,(double)row.Price]);through=row.AvailableNs;
  }
  var first=points.Count==0?0:points[0][0];var last=points.Count==0?1:Math.Max(first+.001,points[^1][0]);
  var gaps=new Dictionary<string,string>{{"VX","No saved VX source observations were provided for this run."},{"Market Outlook","No saved Market Outlook observations were provided for this run."},{"Financial","Financial execution is disabled; no ledger observations were produced."}};
  FinancialCoverage(output,gaps);
  var empty=new{Status="No coverage",Start=first,End=last,Minimum=(double?)null,Maximum=(double?)null,Series=Array.Empty<object>()};
  var charts=new Dictionary<string,object>{{"ES",new{Status=points.Count==0?"No new source trades":"Available",Start=first,End=last,
   Minimum=points.Count==0?(double?)null:points.Min(p=>p[1]),Maximum=points.Count==0?(double?)null:points.Max(p=>p[1]),
   Series=new object[]{new{Name="ES",Color="Yellow",Points=points}}}},{"VX",empty}};
  var preparedBars=(progress.Source as IBacktestingResidentBarHistory)?.EsBarHistory;
  var replayThrough=preparedBars is not null&&progress.ConsumedRows>0?progress.Source.TradeAt(progress.ConsumedRows-1)?.AvailableNs:through;
  var bars=ResidentEsBarHistory(preparedBars,replayThrough,date);
  if(preparedBars is not null)charts["ES"]=new{Status=bars.Length==0?"No available prepared bars":"Available",Start=replayThrough.GetValueOrDefault()/1_000_000_000d-21600,End=replayThrough.GetValueOrDefault()/1_000_000_000d,Minimum=(double?)null,Maximum=(double?)null,Series=Array.Empty<object>()};
  var epoch=view.SourceEpoch.ToString("D");var logical=RuntimeUtc(replayThrough??through);
  var presentation=PresentationAt((progress.Source as IBacktestingResidentPresentationHistory)?.PresentationHistory,replayThrough??through,output.SessionDate??default);
  if(presentation.Outlook is not null)gaps.Remove("Market Outlook");
  if(presentation.Bollinger.Length==0)gaps["ES-BB"]="No available prepared daily Bollinger observations were provided for this replay time.";
  return Bound(new{output.Run.RunId,output.Run.Generation,output.Run.Revision,view.SourceEpoch,LogicalUtc=logical??"",WorkerGeneration=epoch,SessionEpoch=epoch,ValueDate=date,
   AvailableValueDates=new[]{date},Signals=IndependentSignals(output)??[],Charts=charts,EsBarHistory=bars,SourceTicks=ticks,Financial=CurrentFinancial(output),output.FinancialViewError,
   Calendar=Array.Empty<object>(),Outlook=presentation.Outlook,BollingerHistory=presentation.Bollinger,NoCoverage=gaps,
   History=new{NextCursor=SourceChartCursor(output,end),HasMore=end<progress.ConsumedRows,SourceAfterRow=start,SourceNextRow=end,SourceTotalRows=progress.ConsumedRows,
    CompleteThroughUtc=logical,Complete=Complete(output)&&end==progress.ConsumedRows,IsPartial=Partial(output),Consistency="Every consumed source trade in original source-index order. Exact timestamps, original ordinals and decimal prices retained; equal timestamps remain distinct."},
   Metrics=new{Resident=true,RetainedGroups=view.Batches.Length,PublishedPoints=points.Count,ConsumedSourceRows=progress.ConsumedRows,SourceSeriesSemantics="AuthoritativeConsumedSourceOrder",EsSeriesSemantics=preparedBars is not null?"NormalFifteenSecondBars":"LegacyRawTrades",BollingerSeriesSemantics="NormalDailyBands"},
   ProjectionState=ProjectionState(output,progress.ConsumedRows),DisplayTruncated=false},"BACKTEST.RESIDENT.CHART_RESPONSE_LIMIT");
 }
 internal static object[] ResidentEsBarHistory(BacktestingPreparedEsBarSource? source,long? replayThrough,string date)
 {
  if(source is null||replayThrough is not{} end)return [];
  var start=end-21_600_000_000_000L;
  return source.Bars.Where(b=>b.AvailableNs<=end&&b.BarDateNs>=start&&b.BarDateNs<=end)
   .Select(b=>(object)new{Symbol="ES",ValueDate=date,BarDate=RuntimeUtc(b.BarDateNs),BarRateType="FifteenSeconds",BarValue=b.Close.ToString("G29",CultureInfo.InvariantCulture),b.UpTrendTrigger,b.DownTrendTrigger}).ToArray();
 }
 static string SourceChartCursor(BacktestingResidentOutput output,int index)=>$"rs1:{output.Run.RunId:N}:{output.Run.Generation}:{output.RuntimeView!.SourceEpoch:N}:{index}";
 static int SourceChartCursor(BacktestingResidentOutput output,string? cursor,int consumed)
 {
  if(cursor is null)return 0;
  var p=cursor.Split(':');
  if(p.Length!=5||p[0]!="rs1"||p[1]!=output.Run.RunId.ToString("N")||p[2]!=output.Run.Generation.ToString(CultureInfo.InvariantCulture)||
   p[3]!=output.RuntimeView!.SourceEpoch.ToString("N")||!int.TryParse(p[4],NumberStyles.None,CultureInfo.InvariantCulture,out var index)||index>consumed)
   throw new BacktestingControlFailure(409,"BACKTEST.CHARTS.CURSOR_FENCED");
  return index;
 }
}
