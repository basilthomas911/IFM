using System.Globalization;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
namespace TomasAI.IFM.Application.Backtesting.Control;
internal static partial class BacktestingResidentDisplayProjection
{
 static string? RuntimeUtc(long? ns){if(ns is not{} value)return null;try{return DateTimeOffset.UnixEpoch.AddTicks(value/100).ToString("O",CultureInfo.InvariantCulture);}catch(ArgumentOutOfRangeException){return null;}}
 static object RuntimeDisplay(BacktestingResidentOutput output,long afterRow,int limit)
 {
  if(afterRow<0||afterRow>int.MaxValue||limit is<1 or>128)throw new BacktestingControlFailure(400,"BACKTEST.RESIDENT.DISPLAY_CURSOR_INVALID");
  var view=output.RuntimeView!;
  var total=view.Batches.Sum(b=>b.Result.Group.Routing is{IsSelected:false} route?(route.Kind is TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing.EsDailyRouteKind.Error or TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing.EsDailyRouteKind.BlockedNoTrade?1:0):b.Result.Group.Snapshots.Count(h=>b.Result.Group.Routing is not null||output.Strategies.Contains(h.Strategy.ToString())));
  if(afterRow>total)throw new BacktestingControlFailure(409,"BACKTEST.RESIDENT.DISPLAY_CURSOR_AHEAD");
  var take=Math.Min(limit,total-(int)afterRow);
  while(true)
  {
   var rows=RuntimeRows(output).Skip((int)afterRow).Take(take).ToList();
   var page=new{Schema="Backtesting.ResidentDisplay.v1",output.Run.RunId,output.Run.Generation,output.Run.Revision,SourceEpoch=view.SourceEpoch,output.ExecutionOutcome,output.SaveState,output.SaveError,output.SavedArtifact,output.ExportState,output.ExportError,output.ExportArtifact,output.SessionDate,Summary=output.Result?.Data,output.Measurements,Rows=rows,
    FinancialEvents=FinancialEvents(output),FinancialView=CurrentFinancial(output),output.FinancialViewError,output.FinancialStatus,output.AuditStatus,Snapshot=SharedSnapshot(output,rows,total,afterRow+rows.Count<total),StatusRows=DisplayStatuses(output,rows).Select(s=>new{s.Id,Time=s.CreatedAtUtc,s.Phase,s.Message}).ToArray(),
    NextAfterRow=afterRow+rows.Count<total?(long?)(afterRow+rows.Count):null,DisplayTruncated=false,HasMore=afterRow+rows.Count<total,TotalRows=total,Complete=Complete(output),RunComplete=output.Run.IsTerminal,IsPartial=Partial(output),ProjectionState=ProjectionState(output,total),
    RuntimeRepresentation="TypedImmutableReferences",RetainedReservationBytes=view.ReservedBytes,MaximumRetainedResultBytes=67108864,ExportByteLimitUnchanged=true};
   if(Fits(page))return page;if(take<=1)throw new BacktestingControlFailure(413,"BACKTEST.RESIDENT.DISPLAY_METADATA_LIMIT");take=Math.Max(1,take/2);
  }
 }
 static object RuntimeCharts(BacktestingResidentOutput output,string? selectedDate,string? after,int limit)
 {
  if(output.RuntimeView!.SourceProgress is not null)return RuntimeSourceCharts(output,selectedDate,after,limit);
  var view=output.RuntimeView!;var date=output.SessionDate?.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)??"";
  if(!string.IsNullOrEmpty(selectedDate)&&selectedDate!=date)throw new BacktestingControlFailure(404,"BACKTEST.RESIDENT.SESSION_NOT_IN_CURRENT_RUN");
  var samples=new List<(long Time,double Price,long? Available)>();
  var progress=view.SourceProgress;
  {
   var fallback=new SortedDictionary<long,(double Price,long? Available)>();
   foreach(var batch in view.Batches){var first=batch.Result.Group.Snapshots.FirstOrDefault();if(first is null)continue;var t=batch.Result.Group.Trigger;
    if(t.EventNs is{} time&&Number(first.Facts.Trigger.Value?.Price) is{} price)fallback[time]=(price,t.KnowledgeCutNs);}
   samples.AddRange(fallback.Select(p=>(p.Key,p.Value.Price,p.Value.Available)));
  }
  if(samples.Count>16384)throw new BacktestingControlFailure(413,"BACKTEST.RESIDENT.CHART_POINT_LIMIT");
  var points=samples.Select(p=>new[]{p.Time/1_000_000_000d,p.Price}).ToArray();var start=points.Length==0?0:points[0][0];var end=points.Length==0?1:Math.Max(start+.001,points[^1][0]);
  var gaps=new Dictionary<string,string>{{"VX","No saved VX source observations were provided for this run."},{"Market Outlook","No saved Market Outlook observations were provided for this run."},{"Financial","Financial execution is disabled; no ledger observations were produced."}};
  FinancialCoverage(output,gaps);
  if(points.Length==0)gaps["ES"]="Waiting for the first captured ES source observation.";
  var empty=new{Status="No coverage",Start=start,End=end,Minimum=(double?)null,Maximum=(double?)null,Series=Array.Empty<object>()};
  var charts=new Dictionary<string,object>{{"ES",new{Status=points.Length==0?"No coverage":"Available",Start=start,End=end,Minimum=points.Length==0?(double?)null:points.Min(p=>p[1]),Maximum=points.Length==0?(double?)null:points.Max(p=>p[1]),Series=points.Length==0?Array.Empty<object>():new object[]{new{Name="ES",Color="Yellow",Points=points}}}},{"VX",empty}};
  var epoch=view.SourceEpoch.ToString("D");var logical=samples.Count==0?null:RuntimeUtc(samples[^1].Available);
  return Bound(new{output.Run.RunId,output.Run.Generation,output.Run.Revision,view.SourceEpoch,LogicalUtc=logical??"",WorkerGeneration=epoch,SessionEpoch=epoch,ValueDate=date,AvailableValueDates=new[]{date},Charts=charts,Financial=CurrentFinancial(output),Calendar=Array.Empty<object>(),Outlook=(object?)null,NoCoverage=gaps,
   History=new{NextCursor=(string?)null,HasMore=false,CompleteThroughUtc=logical,Complete=Complete(output),IsPartial=Partial(output),Consistency=progress is null?"Actual captured ITI/milestone source observations; no prices or indicators synthesized.":"All consumed source trades in original row order, including seed and no-ITI rows; duplicate timestamps preserved."},Metrics=new{Resident=true,RetainedGroups=view.Batches.Length,PublishedPoints=points.Length,ConsumedSourceRows=progress?.ConsumedRows,SourceSeriesSemantics=progress is null?"CapturedTriggerObservations":"AuthoritativeConsumedSourceOrder"},ProjectionState=ProjectionState(output,points.Length),DisplayTruncated=false},"BACKTEST.RESIDENT.CHART_RESPONSE_LIMIT");
 }
}

