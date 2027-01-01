using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Backtesting.Control;
internal static partial class BacktestingResidentDisplayProjection
{
 sealed record FinancialEventRow(string RowId,string Strategy,string EventKind,string EventLabel,string TimeUtc,string Reason,long ExitObservedNs,long ExitSourceOrdinal,string ExitOrdinalCoordinate,Guid WorkflowDecisionId,BacktestingResidentFinancialReceipt Receipt)
 {public decimal? TriggerPrice{get;init;}}
 static string? RiskStrategy(BacktestingResidentOutput output,Guid decision)
 {
  if(output.RuntimeView is{} runtime){foreach(var batch in runtime.Batches)foreach(var result in batch.Result.Decisions)if(result.DecisionId==decision&&result.Operator==EsDailyOperator.RiskManagement&&result.BusinessDecision==EsDailyBusinessDecision.RiskApproved)return result.Snapshot.Strategy.ToString();}
  foreach(var batch in output.View?.Batches??[])foreach(var result in batch.Decisions)if(Guid.TryParse(result.DecisionId,out var id)&&id==decision&&result.Operator==EsDailyOperator.RiskManagement&&result.BusinessDecision==EsDailyBusinessDecision.RiskApproved)return result.Identity.StrategyCode.ToString();
  return null;
 }
 static FinancialEventRow[] FinancialEvents(BacktestingResidentOutput output,IReadOnlyDictionary<Guid,string>? riskStrategies=null)
 {
  var receipts=CurrentFinancial(output)?.Receipts??[];var rows=new List<FinancialEventRow>();
  foreach(var close in receipts.Where(r=>r.Effect=="ClosingOrderFilled"&&r.OperationId!=Guid.Empty&&r.ExitObservedNs is>0&&r.ExitSourceOrdinal is>0&&r.ExitOrdinalCoordinate=="OwnerMonitorDeliveryOrdinal"&&!string.IsNullOrWhiteSpace(r.ExitReason)&&r.WorkflowDecisionId is not null).DistinctBy(r=>r.OperationId))
  {
   if(!receipts.Any(r=>r.Effect=="OpeningOrderFilled"&&r.WorkflowDecisionId==close.WorkflowDecisionId&&r.TradeId==close.TradeId&&r.OperationId!=close.OperationId))continue;
   var receiptIndex=receipts.IndexOf(close);var fills=receipts.Take(receiptIndex+1).Where(r=>r.TradeId==close.TradeId&&r.WorkflowDecisionId==close.WorkflowDecisionId&&r.Effect is "OpeningOrderFilled" or "ClosingOrderFilled").DistinctBy(r=>r.OperationId).ToArray();
   if(fills.Any(r=>r.SignedQuantity is null or 0)||fills.Sum(r=>(long)r.SignedQuantity!.Value)!=0)continue;
   var strategy=riskStrategies?.GetValueOrDefault(close.WorkflowDecisionId!.Value)??RiskStrategy(output,close.WorkflowDecisionId!.Value);if(strategy is null||!output.Strategies.Contains(strategy))continue;
   var utc=RuntimeUtc(close.ExitObservedNs);if(utc is null)continue;
   var source=output.RuntimeView?.SourceProgress;decimal? triggerPrice=null;
   if(source is not null&&close.ExitSourceOrdinal<=source.ConsumedRows&&source.Source.TradeAt(checked((int)close.ExitSourceOrdinal!.Value-1)) is{} observed&&observed.EventNs==close.ExitObservedNs)triggerPrice=observed.Price;
   rows.Add(new(close.OperationId.ToString("D"),strategy,"StrategyExit",strategy+"-Close",utc,close.ExitReason!,close.ExitObservedNs!.Value,close.ExitSourceOrdinal!.Value,close.ExitOrdinalCoordinate!,close.WorkflowDecisionId.Value,close){TriggerPrice=triggerPrice});
  }
  return rows.ToArray();
 }
 static DetailNode[] FinancialEventRoots(FinancialEventRow row)=>[new(row.RowId+"/workflow","Workflow",[new("Event",row.EventLabel),new("Strategy",row.Strategy),new("Owner","Independent financial protection monitor"),new("Opening Workflow Decision",row.WorkflowDecisionId.ToString("D")),new("Trade Id",row.Receipt.TradeId.ToString())],[]),
  new(row.RowId+"/signal","Strategy Event",[new("Event Kind",row.EventKind),new("Exit Observed UTC",row.TimeUtc),new("Exit Reason",row.Reason),new("Source Ordinal",row.ExitSourceOrdinal.ToString()),new("Ordinal Coordinate",row.ExitOrdinalCoordinate),new("Closing Order Id",row.Receipt.BrokerOrderId),new("Closing Operation",row.RowId),new("Trigger Price",row.TriggerPrice?.ToString("G29",System.Globalization.CultureInfo.InvariantCulture)??"Not captured"),new("Fill Price",row.Receipt.Price?.ToString("G29",System.Globalization.CultureInfo.InvariantCulture)??"Not captured"),new("Fill Quantity",row.Receipt.SignedQuantity?.ToString()??"Not captured"),new("Fill Observed UTC",row.Receipt.OccurredAtUtc?.ToString("O")??"Not captured")],[]),
  new(row.RowId+"/pipeline","Workflow Pipeline",[new("Execution","Not invoked by this independent financial exit; no operator decisions fabricated.")],[])];
}
