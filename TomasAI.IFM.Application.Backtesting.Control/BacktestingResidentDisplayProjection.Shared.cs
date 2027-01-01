using System.Globalization;
namespace TomasAI.IFM.Application.Backtesting.Control;
internal static partial class BacktestingResidentDisplayProjection
{
 // Endpoint-only adapter over retained facts. Never invoked by the execution graph.
 static void Scope(BacktestingResidentOutput output)
 {
  var run=output.RuntimeView?.RunId??output.View?.RunId;
  var generation=output.RuntimeView?.Generation??output.View?.Generation;
  var epoch=output.RuntimeView?.SourceEpoch??output.View?.SourceEpoch;
  if(run is not null&&(run!=output.Run.RunId||generation!=output.Run.Generation||output.SourceEpoch is{} source&&source!=epoch))
   throw new BacktestingControlFailure(409,"BACKTEST.RESIDENT.DISPLAY_VIEW_SCOPE_MISMATCH");
 }
 static IEnumerable<BacktestingResidentStatusRow> DisplayStatuses(BacktestingResidentOutput output,IEnumerable<DisplayRow> rows)
 {
  var existing=output.StatusRows.IsDefault?[]:output.StatusRows;
  return existing.Concat(rows.Select(row=>WorkflowStatus(output,row)).OfType<BacktestingResidentStatusRow>()).Concat(FinancialStatuses(output)).DistinctBy(s=>s.Id);
 }
 static IEnumerable<BacktestingResidentStatusRow> FinancialStatuses(BacktestingResidentOutput output)
 {
  var receipts=(CurrentFinancial(output)?.Receipts??[]).ToArray();
  foreach(var opening in receipts.Where(r=>r.Effect is "OpeningOrderPending" or "OpeningOrderFilled").DistinctBy(r=>r.OperationId))
  {
   var accepted=receipts.FirstOrDefault(r=>r.DecisionId==opening.DecisionId&&r.TradeId==opening.TradeId&&
    r.OperationId==opening.OperationId&&r.BrokerOrderId==opening.BrokerOrderId&&r.Effect=="AcceptedForDispatch");
   if(accepted?.OccurredAtUtc is not{} occurred)continue;
   yield return new($"financial:{output.Run.RunId:D}:{output.Run.Generation}:{opening.OperationId:D}",new DateTimeOffset(DateTime.SpecifyKind(occurred,DateTimeKind.Utc)),"","Order Submitted: "+AcceptedExplanation(accepted,receipts));
  }
 }
 static BacktestingResidentStatusRow? WorkflowStatus(BacktestingResidentOutput output,DisplayRow row)
 {
  var receipts=row.FinancialEffects.Receipts.OfType<BacktestingResidentFinancialReceipt>().ToArray();
  var accepted=AcceptedOpening(receipts);
  if(accepted is not null)return null; // One genuine financial-operation event, independent of workflow linkage.
  string? prefix=row.TerminalState switch{"StrategyError"=>"Strategy Error","NoTrade"=>"No Trade",_=>null};
  if(prefix is null)return null; // Approval and queued handoff are not accepted submissions.
  var at=accepted?.OccurredAtUtc is{} occurred?new DateTimeOffset(DateTime.SpecifyKind(occurred,DateTimeKind.Utc)):
   DateTimeOffset.TryParse(row.TimeUtc,CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out var original)?original:(DateTimeOffset?)null;
  if(at is null)return null;
  var reason=accepted is null?row.TerminalExplanation:"Opening order accepted for dispatch.";

  var stage=VisibleOperators(row.Operators).LastOrDefault()?.Operator;
  var message=reason.StartsWith("No Trade:",StringComparison.Ordinal)||reason.StartsWith("Order Submitted:",StringComparison.Ordinal)||reason.StartsWith("Strategy Error:",StringComparison.Ordinal)||reason.StartsWith("No Trade.",StringComparison.Ordinal)||reason.StartsWith("Order Submitted.",StringComparison.Ordinal)||reason.StartsWith("Strategy Error.",StringComparison.Ordinal)?reason:prefix+": "+(stage is null?"":stage+": ")+reason;
  return new($"workflow:{output.Run.RunId:D}:{output.Run.Generation}:{row.RowId}",at.Value,"",message);
 }
 static BacktestingResidentFinancialReceipt? AcceptedOpening(BacktestingResidentFinancialReceipt[] receipts)
  =>receipts.FirstOrDefault(r=>r.Effect=="AcceptedForDispatch"&&r.OperationId!=Guid.Empty&&receipts.Any(o=>o.DecisionId==r.DecisionId&&o.TradeId==r.TradeId&&
    o.OperationId==r.OperationId&&o.BrokerOrderId==r.BrokerOrderId&&o.Effect is "OpeningOrderPending" or "OpeningOrderFilled"));
 static TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailyTrigger? Trigger(BacktestingResidentOutput output,string id)
 {
  if(output.RuntimeView is{} runtime)
   foreach(var batch in runtime.Batches)foreach(var snapshot in batch.Result.Group.Snapshots)
    if(snapshot.Identity.SnapshotId.ToString("D")==id)return snapshot.Facts.Trigger.Value;
  return output.View?.Batches.SelectMany(b=>b.Snapshots).FirstOrDefault(s=>s.Identity.SnapshotId==id)?.Trigger.Value;
 }
 static string ActorState(DisplayOperatorRow actor,DisplayRow row)=>actor.ExecutionStatus is "Pending" or "Running"?"Processing":
  actor.ExecutionStatus!="Evaluated"||actor.BusinessDecision is "InputUnavailable" or "ConfigurationUnavailable" or "NoDecision"?"Error":
  actor.BusinessDecision=="BlockedByUpstream"?"Not Run":
  actor.Operator=="RiskManagement"&&actor.BusinessDecision=="RiskApproved"&&row.WorkflowFailure is null?row.TerminalState switch{"OrderSubmitted"=>"Continued","NoTrade"=>"No Trade","StrategyError"=>"Error",_=>"Processing"}:
  actor.BusinessDecision is "Eligible" or "Selected" or "Composed"?"Continued":actor.BusinessDecision is "NotEligible" or "NotApplicable"?"No Trade":"Error";
 static object SharedSnapshot(BacktestingResidentOutput output,IEnumerable<DisplayRow> source,int total,bool hasMore,IReadOnlyDictionary<string,BacktestingResidentSavedDisplayFact>? savedFacts=null,IReadOnlyDictionary<Guid,string>? riskStrategies=null,string? savedContract=null)
 {
  var contract=savedContract??output.RuntimeView?.Batches.FirstOrDefault()?.Result.Group.Trigger.InstrumentFacts?.Value?.Contract.Value??output.View?.Batches.FirstOrDefault()?.Snapshots.FirstOrDefault()?.InstrumentSession.Value?.Contract.Value??"";
  var rows=source.ToArray();var timezone=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
  var facts=rows.Select(row=>{var trigger=savedFacts?.GetValueOrDefault(row.RowId)?.Trigger??Trigger(output,row.RowId);return new{Row=row,Price=Number(trigger?.Price),Trend=trigger?.Trend.Value??"",Mode=trigger?.Mode.Value??row.Mode??"",Kind=trigger?.PublicationKind.Value??row.PublicationKind??"",Time=DateTimeOffset.TryParse(row.TimeUtc,CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out var t)?(DateTimeOffset?)t:null};}).ToArray();
  var signals=IndependentSignals(output)??facts.Where(f=>f.Price is not null&&f.Time is not null&&f.Kind is "FuturesItiSignalGeneratedCompleteEvent" or "Prepared.ExistingAsymmetricIti.v1")
   .Where(f=>f.Mode is "TrendDirectionChanged" or "TrendOvershootExtended" or "TrendOvershootReversal").DistinctBy(f=>f.Row.OriginalTriggerId).Select(f=>new SourceSignalGraphPoint(f.Row.OriginalTriggerId.ToString("D"),(f.Time!.Value-DateTimeOffset.UnixEpoch).TotalSeconds,f.Price!.Value,f.Mode switch{"TrendOvershootExtended"=>"OvershootExtended","TrendOvershootReversal"=>"OvershootReversal",_=>f.Trend=="UpTrend"?"Up":"Down"},f.Row.Strategy+": "+f.Row.TerminalExplanation)).ToArray();
  return new{Schema=1,Epoch=(output.SourceEpoch??output.RuntimeView?.SourceEpoch??output.View?.SourceEpoch)?.ToString("D")??output.Run.RunId.ToString("D"),Generation=output.Run.Generation,Mode="Backtesting",WorkflowId="",Revision=output.Run.Revision,Roots=Array.Empty<object>(),
   Rows=facts.Select(f=>new{Id=f.Row.RowId,Action=0,TriggerIdentity=f.Row.OriginalTriggerId.ToString("D"),OccurredOn=f.Time is{} at?TimeZoneInfo.ConvertTime(at,timezone).ToString("yyyy-MM-dd HH:mm:ss.fff",CultureInfo.InvariantCulture):"",EventKind="WorkflowUpdate",PublicationKind=f.Kind,Signal=savedFacts?.GetValueOrDefault(f.Row.RowId)?.EventLabel??EventLabel(output,f.Row,f.Kind,f.Mode),Trend=f.Trend,FuturesPrice=f.Price?.ToString("G",CultureInfo.InvariantCulture)??"",Outcome=f.Row.TerminalExplanation,EndState=TerminalLabel(f.Row.TerminalState),Actors=VisibleOperators(f.Row.Operators).Select(o=>new{Name=o.Operator switch{"RegimeDiscovery"=>"RD","MarketCondition"=>"MC","TradeSelection"=>"TS","OrderComposition"=>"OC","RiskManagement"=>"RM",_=>o.Operator},Value=o.Explanation,State=ActorState(o,f.Row)}).ToArray()}).Cast<object>().Concat(FinancialEvents(output,riskStrategies).Select(e=>new{Id=e.RowId,Action=0,TriggerIdentity=e.RowId,OccurredOn=TimeZoneInfo.ConvertTime(DateTimeOffset.Parse(e.TimeUtc,CultureInfo.InvariantCulture),timezone).ToString("yyyy-MM-dd HH:mm:ss.fff",CultureInfo.InvariantCulture),EventKind=e.EventKind,PublicationKind="IndependentFinancialExit",Signal=e.EventLabel,Trend="",FuturesPrice=e.TriggerPrice?.ToString("G29",CultureInfo.InvariantCulture)??"",Outcome=e.Reason,EndState="Position Closed",Actors=Array.Empty<object>()})).ToArray(),
   Signals=signals,GraphStartUtc=signals.Length==0?0:signals.Min(s=>s.UtcSeconds),GraphEndUtc=signals.Length==0?1:signals.Max(s=>s.UtcSeconds)+.001,TotalRows=total+FinancialEvents(output,riskStrategies).Length,HasMore=hasMore,Header="Strategy Updates",ContractId=contract,StrategyContracts=string.IsNullOrEmpty(contract)?Array.Empty<object>():new object[]{new{Id=contract,Label=contract,Action=0}},StrategyTimeframes=new[]{new{Id="Daily",Label="Daily",Action=0}},TimeFrame="Daily"};
 }
}
