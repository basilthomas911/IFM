using System.Globalization;
using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Backtesting.Control;

/// <summary>Read-only projections of the current immutable result. No source reads or trading calculations.</summary>
internal static partial class BacktestingResidentDisplayProjection
{
 internal const int MaximumResponseBytes=1536*1024;
 static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web){Converters={new JsonStringEnumConverter()}};
 internal static object Compact(BacktestingResidentOutput output)=>Bound(output with{View=null},"BACKTEST.RESIDENT.OUTPUT_METADATA_LIMIT");
 internal static object Display(BacktestingResidentOutput output,long afterRow=0,int limit=64)
 {
  if(output.RuntimeView is not null)return RuntimeDisplay(output,afterRow,limit);
  if(afterRow<0||afterRow>int.MaxValue||limit is<1 or>128)throw new BacktestingControlFailure(400,"BACKTEST.RESIDENT.DISPLAY_CURSOR_INVALID");
  if(output.SaveState=="Discarded")afterRow=0;
  var all=(output.View?.Batches??[]).SelectMany(batch=>batch.Snapshots.OrderBy(s=>s.Identity.StrategyCode)
   .Where(s=>output.Strategies.Contains(s.Identity.StrategyCode.ToString())).Select(s=>new{Batch=batch,Snapshot=s})).ToArray();
  if(afterRow>all.Length)throw new BacktestingControlFailure(409,"BACKTEST.RESIDENT.DISPLAY_CURSOR_AHEAD");
  var take=Math.Min(limit,all.Length-(int)afterRow);
  while(true)
  {
   var rows=all.Skip((int)afterRow).Take(take).Select((x,index)=>Row(afterRow+index+1,x.Snapshot.Identity.SnapshotId,x.Snapshot.Identity.GroupId,x.Snapshot.Identity.StrategyCode.ToString(),
    Utc(x.Snapshot.ObservationCut.Value?.OriginalCreatedOnNs)??Utc(x.Snapshot.ObservationCut.Value?.SignalCreatedNs)??Utc(x.Snapshot.ObservationCut.Value?.ExchangeEventNs),
    x.Batch.Decisions.Where(d=>d.Identity.SnapshotId==x.Snapshot.Identity.SnapshotId).OrderBy(d=>d.Operator).Select(d=>new DisplayOperatorRow(d.Operator.ToString(),d.ExecutionStatus.ToString(),d.BusinessDecision?.ToString(),d.ReasonCode,d.Explanation)).ToArray(),x.Snapshot.Identity.OriginalTriggerId)).ToArray();
   var page=new
   {
    Schema="Backtesting.ResidentDisplay.v1",output.Run.RunId,output.Run.Generation,output.Run.Revision,SourceEpoch=output.SourceEpoch??output.View?.SourceEpoch,
    output.ExecutionOutcome,output.SaveState,output.SaveError,output.SavedArtifact,output.SessionDate,
    Summary=output.Result?.Data,output.Measurements,Rows=rows,
    StatusRows=(output.StatusRows.IsDefault?[]:output.StatusRows).Select(s=>new{s.Id,Time=s.CreatedAtUtc,s.Phase,s.Message}).ToArray(),
    TotalRows=all.Length,NextAfterRow=afterRow+take<all.Length?(long?)(afterRow+take):null,DisplayTruncated=false,HasMore=afterRow+take<all.Length,Complete=Complete(output),RunComplete=output.Run.IsTerminal,IsPartial=Partial(output),ProjectionState=ProjectionState(output,all.Length)
   };
   if(Fits(page))return page;
   if(take<=1)throw new BacktestingControlFailure(413,"BACKTEST.RESIDENT.DISPLAY_METADATA_LIMIT");
   take=Math.Max(1,take/2);
  }
 }
 internal static object Charts(BacktestingResidentOutput output,string? selectedDate)
 {
  if(output.RuntimeView is not null)return RuntimeCharts(output,selectedDate);
  var date=output.SessionDate?.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)??"";
  if(!string.IsNullOrEmpty(selectedDate)&&selectedDate!=date)throw new BacktestingControlFailure(404,"BACKTEST.RESIDENT.SESSION_NOT_IN_CURRENT_RUN");
  var batches=output.View?.Batches??[];
  var samples=batches.Select(b=>b.Snapshots.FirstOrDefault()).Where(s=>s is not null).Select(s=>new
   {Time=Nanoseconds(s!.ObservationCut.Value?.ExchangeEventNs),Available=Utc(s.ObservationCut.Value?.KnowledgeCutNs),Price=Number(s.Trigger.Value?.Price)})
   .Where(p=>p.Time is not null&&p.Price is not null).GroupBy(p=>p.Time!.Value).Select(g=>g.Last()).OrderBy(p=>p.Time).ToArray();
  if(samples.Length>16384)throw new BacktestingControlFailure(413,"BACKTEST.RESIDENT.CHART_POINT_LIMIT");
  var points=samples.Select(p=>new[]{p.Time!.Value/1_000_000_000d,p.Price!.Value}).ToArray();
  var start=points.Length==0?0:points[0][0];var end=points.Length==0?1:Math.Max(start+0.001,points[^1][0]);
  var gaps=new Dictionary<string,string>{{"VX","No saved VX source observations were provided for this run."},{"Market Outlook","No saved Market Outlook observations were provided for this run."},{"Financial","Financial execution is disabled; no ledger observations were produced."}};
  if(points.Length==0)gaps["ES"]=output.SaveState=="Discarded"?"Result data was discarded; no chart observations are retained.":"Waiting for the first captured ES source observation.";
  var empty=new{Status="No coverage",Start=start,End=end,Minimum=(double?)null,Maximum=(double?)null,Series=Array.Empty<object>()};
  var charts=new Dictionary<string,object>
  {
   ["ES"]=new{Status=points.Length==0?"No coverage":"Available",Start=start,End=end,
    Minimum=points.Length==0?(double?)null:points.Min(p=>p[1]),Maximum=points.Length==0?(double?)null:points.Max(p=>p[1]),
    Series=points.Length==0?Array.Empty<object>():new object[]{new{Name="ES",Color="Yellow",Points=points}}},["VX"]=empty
  };
  var sourceEpoch=output.SourceEpoch??output.View?.SourceEpoch;var epoch=sourceEpoch?.ToString()??"";var logical=samples.LastOrDefault()?.Available;
  return Bound(new
  {
   output.Run.RunId,output.Run.Generation,output.Run.Revision,SourceEpoch=sourceEpoch,LogicalUtc=logical??"",
   // Legacy chart identity slots carry the actual resident source epoch, not a worker identity.
   WorkerGeneration=epoch,SessionEpoch=epoch,ValueDate=date,AvailableValueDates=new[]{date},Charts=charts,
   Financial=(object?)null,Calendar=Array.Empty<object>(),Outlook=(object?)null,NoCoverage=gaps,
   History=new{NextCursor=(string?)null,HasMore=false,CompleteThroughUtc=logical,Complete=Complete(output),IsPartial=Partial(output),Consistency="Actual captured ITI/milestone source observations; no prices or indicators synthesized."},
   Metrics=new{Resident=true,RetainedGroups=batches.Length,PublishedPoints=points.Length},ProjectionState=ProjectionState(output,points.Length),DisplayTruncated=false
  },"BACKTEST.RESIDENT.CHART_RESPONSE_LIMIT");
 }
 internal static object Workflow(BacktestingResidentOutput output,Guid trigger,string? strategy)
 {
  var workflowId=trigger;
  // A detail request is an explicit export boundary, not a normal status/chart poll.
  if(output.RuntimeView is{} typed)
  {
   var selected=typed.Batches.Where(b=>b.Result.Group.Trigger.OriginalTriggerId==trigger||b.Result.Group.Snapshots.Any(s=>s.Identity.SnapshotId==trigger)).ToImmutableArray();
   if(selected.IsEmpty)throw new BacktestingControlFailure(404,"BACKTEST.RESIDENT.WORKFLOW_NOT_IN_CURRENT_RUN");
   var handle=selected.SelectMany(b=>b.Result.Group.Snapshots).FirstOrDefault(s=>s.Identity.SnapshotId==workflowId);
   if(handle is not null){trigger=handle.Group.Trigger.OriginalTriggerId;strategy??=handle.Strategy.ToString();if(strategy!=handle.Strategy.ToString())throw new BacktestingControlFailure(404,"BACKTEST.RESIDENT.WORKFLOW_NOT_IN_CURRENT_RUN");}
   output=output with{RuntimeView=null,View=BacktestingResidentRuntimeExport.View(typed with{Batches=selected})};
  }
  if(output.View is not{} view||view.Batches.IsEmpty)throw new BacktestingControlFailure(503,"BACKTEST.RESIDENT.PROJECTION_UNAVAILABLE");
  if(strategy is not null&&(!Enum.TryParse<EsDailyStrategyCode>(strategy,out var code)||!Enum.IsDefined(code)))throw new BacktestingControlFailure(400,"BACKTEST.RESIDENT.STRATEGY_INVALID");
  var snapshots=view.Batches.SelectMany(b=>b.Snapshots).Where(s=>s.Identity.OriginalTriggerId==trigger&&(strategy is null||s.Identity.StrategyCode.ToString()==strategy)).ToArray();
  if(snapshots.Length==0)throw new BacktestingControlFailure(404,"BACKTEST.RESIDENT.WORKFLOW_NOT_IN_CURRENT_RUN");
  var ids=snapshots.Select(s=>s.Identity.SnapshotId).ToHashSet(StringComparer.Ordinal);
  var decisions=view.Batches.SelectMany(b=>b.Decisions).Where(d=>ids.Contains(d.Identity.SnapshotId)).ToArray();
  var rows=snapshots.Select((s,index)=>Row(index+1,s.Identity.SnapshotId,s.Identity.GroupId,s.Identity.StrategyCode.ToString(),Utc(s.ObservationCut.Value?.OriginalCreatedOnNs)??Utc(s.ObservationCut.Value?.SignalCreatedNs)??Utc(s.ObservationCut.Value?.ExchangeEventNs),decisions.Where(d=>d.Identity.SnapshotId==s.Identity.SnapshotId).OrderBy(d=>d.Operator).Select(d=>new DisplayOperatorRow(d.Operator.ToString(),d.ExecutionStatus.ToString(),d.BusinessDecision?.ToString(),d.ReasonCode,d.Explanation)).ToArray(),s.Identity.OriginalTriggerId)).ToArray();
  var one=rows.Length==1?rows[0]:null;
  return Bound(new{WorkflowId=workflowId,view.RunId,view.Generation,view.Revision,view.SourceEpoch,OriginalTriggerId=trigger,Strategy=one?.Strategy??strategy,Operators=one?.Operators??[],TerminalState=one?.TerminalState??"MultipleTargets",TerminalExplanation=one?.TerminalExplanation??"Each strategy target has its own decisions and end state.",FinancialEffects=NoFinancialEffects,ProjectionState=ProjectionState(output,rows.Length),IsPartial=Partial(output),Rows=rows,Snapshots=snapshots,Decisions=decisions},"BACKTEST.RESIDENT.WORKFLOW_LIMIT_SELECT_STRATEGY");
 }
 static long? Nanoseconds(EsDailyField<EsDailyNumber>? f)=>f is{Status:EsDailyFieldStatus.Present,Value:not null}&&long.TryParse(f.Value.ExactText,NumberStyles.Integer,CultureInfo.InvariantCulture,out var n)?n:null;
 static string? Utc(EsDailyField<EsDailyNumber>? f)
 {if(Nanoseconds(f) is not{} n)return null;try{return DateTimeOffset.UnixEpoch.AddTicks(n/100).ToString("O",CultureInfo.InvariantCulture);}catch(ArgumentOutOfRangeException){return null;}}
 static double? Number(EsDailyField<EsDailyNumber>? f)
 {
  if(f is not{Status:EsDailyFieldStatus.Present,Value:not null})return null;double value;
  if(f.Value.NumericType==EsDailyNumericType.Float64){if(!ulong.TryParse(f.Value.BitsHex,NumberStyles.HexNumber,CultureInfo.InvariantCulture,out var bits))return null;value=BitConverter.UInt64BitsToDouble(bits);}
  else if(f.Value.NumericType==EsDailyNumericType.Float32){if(!uint.TryParse(f.Value.BitsHex,NumberStyles.HexNumber,CultureInfo.InvariantCulture,out var bits))return null;value=BitConverter.UInt32BitsToSingle(bits);}
  else if(!double.TryParse(f.Value.ExactText,NumberStyles.Float,CultureInfo.InvariantCulture,out value))return null;
  return double.IsFinite(value)?value:null;
 }
 internal static object Bound(object value,string code){if(!Fits(value))throw new BacktestingControlFailure(413,code);return value;}
 static bool Fits(object value){try{using var stream=new CountStream();JsonSerializer.Serialize(stream,value,Json);return true;}catch(ResponseLimit){return false;}}
 sealed class ResponseLimit:Exception {}
 sealed class CountStream:Stream
 {
  long length;public override void Write(byte[] b,int o,int n)=>Write(b.AsSpan(o,n));public override void Write(ReadOnlySpan<byte> b){if(b.Length>MaximumResponseBytes-length)throw new ResponseLimit();length+=b.Length;}
  public override long Length=>length;public override bool CanRead=>false;public override bool CanSeek=>false;public override bool CanWrite=>true;public override long Position{get=>length;set=>throw new NotSupportedException();}
  public override void Flush(){}public override int Read(byte[] b,int o,int n)=>throw new NotSupportedException();public override long Seek(long o,SeekOrigin s)=>throw new NotSupportedException();public override void SetLength(long n)=>throw new NotSupportedException();
 }
}

