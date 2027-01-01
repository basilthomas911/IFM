using System.Collections.Immutable;
namespace TomasAI.IFM.Application.Backtesting.Control;
/// <summary>Read-model enrichment from actual recorded fill/fee receipts. It creates no financial fact or authority.</summary>
public static class BacktestingResidentFinancialReceiptProjection
{
 public static BacktestingResidentFinancialView? Complete(BacktestingResidentFinancialView? view)
 {
  if(view is null)return null;
  var facts=view.Receipts.Where(r=>r.Effect is "Execution" or "Commission").GroupBy(r=>(r.Effect,r.ReceiptId))
   .Select(g=>{var first=g.First();if(g.Any(r=>r!=first))throw new InvalidDataException("BACKTEST.RESIDENT.FINANCIAL_RECEIPT_IDENTITY_CONFLICT");return first;})
   .GroupBy(r=>(r.OperationId,r.DecisionId,r.TradeId,r.BrokerOrderId)).ToDictionary(g=>g.Key,g=>g.ToArray());
  var changed=false;var result=ImmutableArray.CreateBuilder<BacktestingResidentFinancialReceipt>(view.Receipts.Length);
  foreach(var status in view.Receipts)
  {
   if(status.Effect is not("OpeningOrderFilled"or"ClosingOrderFilled")||!facts.TryGetValue((status.OperationId,status.DecisionId,status.TradeId,status.BrokerOrderId),out var actual)){result.Add(status);continue;}
   var fills=actual.Where(r=>r.Effect=="Execution").ToArray();
   if(fills.Length==0||fills.Any(r=>r.SignedQuantity is null or 0||r.Price is null||r.OccurredAtUtc is null)){result.Add(status);continue;}
   var direction=Math.Sign(fills[0].SignedQuantity!.Value);
   if(fills.Any(r=>Math.Sign(r.SignedQuantity!.Value)!=direction||r.WorkflowDecisionId!=status.WorkflowDecisionId))throw new InvalidDataException("BACKTEST.RESIDENT.FINANCIAL_FILL_SCOPE_CONFLICT");
   var quantity=checked(fills.Sum(r=>r.SignedQuantity!.Value));var units=fills.Sum(r=>Math.Abs((decimal)r.SignedQuantity!.Value));
   var price=fills.Sum(r=>r.Price!.Value*Math.Abs((decimal)r.SignedQuantity!.Value))/units;var at=fills.Max(r=>r.OccurredAtUtc!.Value);
   var fees=actual.Where(r=>r.Effect=="Commission"&&r.Commission is not null).ToArray();decimal? fee=fees.Length==0?status.Commission:fees.Sum(r=>r.Commission!.Value);
   decimal? modeled=fees.Length==0?status.ModeledExecutionCostUsd:fees.Sum(r=>r.ModeledExecutionCostUsd??0);
   var profiles=fees.Select(r=>r.ModeledExecutionCostProfile).Where(p=>p is not null).Distinct().ToArray();
   if(profiles.Length>1||status.ModeledExecutionCostUsd is{} priorModeled&&modeled is{} observedModeled&&priorModeled!=observedModeled||status.ModeledExecutionCostProfile is{} priorProfile&&profiles.Length==1&&priorProfile!=profiles[0])throw new InvalidDataException("BACKTEST.RESIDENT.FINANCIAL_MODELED_COST_CONFLICT");
   if(status.SignedQuantity is{} priorQuantity&&priorQuantity!=quantity||status.Price is{} priorPrice&&priorPrice!=price||status.Commission is{} priorFee&&fee is{} observedFee&&priorFee!=observedFee||status.OccurredAtUtc is{} priorTime&&priorTime!=at)
    throw new InvalidDataException("BACKTEST.RESIDENT.FINANCIAL_FILLED_FACT_CONFLICT");
   var enriched=status with{SignedQuantity=quantity,Price=price,Commission=fee,OccurredAtUtc=at,ModeledExecutionCostUsd=modeled,ModeledExecutionCostProfile=profiles.FirstOrDefault()??status.ModeledExecutionCostProfile};changed|=enriched!=status;result.Add(enriched);
  }
  return changed?view with{Receipts=result.MoveToImmutable()}:view;
 }
}
