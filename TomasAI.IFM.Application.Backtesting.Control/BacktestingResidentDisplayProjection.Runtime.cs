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
  var view=output.RuntimeView!;var selected=new bool[4];var width=0;
  foreach(var name in output.Strategies)if(Enum.TryParse<EsDailyStrategyCode>(name,out var code)&&(int)code is>=0 and<4&&!selected[(int)code]){selected[(int)code]=true;width++;}
  var total=checked(view.Batches.Length*width);if(afterRow>total)throw new BacktestingControlFailure(409,"BACKTEST.RESIDENT.DISPLAY_CURSOR_AHEAD");
  var take=Math.Min(limit,total-(int)afterRow);
  while(true)
  {
   var rows=new List<DisplayRow>(take);long cursor=width==0?0:afterRow/width*width;
   for(var group=width==0?view.Batches.Length:(int)(afterRow/width);group<view.Batches.Length&&rows.Count<take;group++)
   {
    var batch=view.Batches[group].Result;
    foreach(var handle in batch.Group.Snapshots)
    {
     if(!selected[(int)handle.Strategy])continue;
     if(cursor++<afterRow)continue;if(rows.Count==take)break;
     var stages=new DisplayOperatorRow[5];
     foreach(var d in batch.Decisions)if(ReferenceEquals(d.Snapshot,handle))stages[(int)d.Operator-1]=new(d.Operator.ToString(),d.ExecutionStatus.ToString(),d.BusinessDecision?.ToString(),d.ReasonCode,d.Explanation);
     var trigger=batch.Group.Trigger;
     rows.Add(Row(cursor,handle.Identity.SnapshotId.ToString("D"),batch.Group.GroupId.ToString("D"),handle.Strategy.ToString(),RuntimeUtc(trigger.OriginalCreatedOnNs??trigger.SignalCreatedNs??trigger.EventNs),stages,trigger.OriginalTriggerId));
    }
   }
   var page=new{Schema="Backtesting.ResidentDisplay.v1",output.Run.RunId,output.Run.Generation,output.Run.Revision,SourceEpoch=view.SourceEpoch,output.ExecutionOutcome,output.SaveState,output.SaveError,output.SavedArtifact,output.SessionDate,Summary=output.Result?.Data,output.Measurements,Rows=rows,
    StatusRows=(output.StatusRows.IsDefault?[]:output.StatusRows).Select(s=>new{s.Id,Time=s.CreatedAtUtc,s.Phase,s.Message}).ToArray(),
    NextAfterRow=afterRow+rows.Count<total?(long?)(afterRow+rows.Count):null,DisplayTruncated=false,HasMore=afterRow+rows.Count<total,TotalRows=total,Complete=Complete(output),RunComplete=output.Run.IsTerminal,IsPartial=Partial(output),ProjectionState=ProjectionState(output,total),
    RuntimeRepresentation="TypedImmutableReferences",RetainedReservationBytes=view.ReservedBytes,MaximumRetainedResultBytes=67108864,ExportByteLimitUnchanged=true};
   if(Fits(page))return page;if(take<=1)throw new BacktestingControlFailure(413,"BACKTEST.RESIDENT.DISPLAY_METADATA_LIMIT");take=Math.Max(1,take/2);
  }
 }
 static object RuntimeCharts(BacktestingResidentOutput output,string? selectedDate)
 {
  var view=output.RuntimeView!;var date=output.SessionDate?.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)??"";
  if(!string.IsNullOrEmpty(selectedDate)&&selectedDate!=date)throw new BacktestingControlFailure(404,"BACKTEST.RESIDENT.SESSION_NOT_IN_CURRENT_RUN");
  var samples=new SortedDictionary<long,(double Price,long? Available)>();
  foreach(var batch in view.Batches)
  {
   var first=batch.Result.Group.Snapshots[0];var t=batch.Result.Group.Trigger;
   if(t.EventNs is{} time&&Number(first.Facts.Trigger.Value?.Price) is{} price)samples[time]=(price,t.KnowledgeCutNs);
  }
  if(samples.Count>16384)throw new BacktestingControlFailure(413,"BACKTEST.RESIDENT.CHART_POINT_LIMIT");
  var points=samples.Select(p=>new[]{p.Key/1_000_000_000d,p.Value.Price}).ToArray();var start=points.Length==0?0:points[0][0];var end=points.Length==0?1:Math.Max(start+.001,points[^1][0]);
  var gaps=new Dictionary<string,string>{{"VX","No saved VX source observations were provided for this run."},{"Market Outlook","No saved Market Outlook observations were provided for this run."},{"Financial","Financial execution is disabled; no ledger observations were produced."}};
  if(points.Length==0)gaps["ES"]="Waiting for the first captured ES source observation.";
  var empty=new{Status="No coverage",Start=start,End=end,Minimum=(double?)null,Maximum=(double?)null,Series=Array.Empty<object>()};
  var charts=new Dictionary<string,object>{{"ES",new{Status=points.Length==0?"No coverage":"Available",Start=start,End=end,Minimum=points.Length==0?(double?)null:points.Min(p=>p[1]),Maximum=points.Length==0?(double?)null:points.Max(p=>p[1]),Series=points.Length==0?Array.Empty<object>():new object[]{new{Name="ES",Color="Yellow",Points=points}}}},{"VX",empty}};
  var epoch=view.SourceEpoch.ToString("D");var logical=samples.Count==0?null:RuntimeUtc(samples.Last().Value.Available);
  return Bound(new{output.Run.RunId,output.Run.Generation,output.Run.Revision,view.SourceEpoch,LogicalUtc=logical??"",WorkerGeneration=epoch,SessionEpoch=epoch,ValueDate=date,AvailableValueDates=new[]{date},Charts=charts,Financial=(object?)null,Calendar=Array.Empty<object>(),Outlook=(object?)null,NoCoverage=gaps,
   History=new{NextCursor=(string?)null,HasMore=false,CompleteThroughUtc=logical,Complete=Complete(output),IsPartial=Partial(output),Consistency="Actual captured ITI/milestone source observations; no prices or indicators synthesized."},Metrics=new{Resident=true,RetainedGroups=view.Batches.Length,PublishedPoints=points.Length},ProjectionState=ProjectionState(output,points.Length),DisplayTruncated=false},"BACKTEST.RESIDENT.CHART_RESPONSE_LIMIT");
 }
}

