using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Backtesting.Control;
internal static partial class BacktestingResidentDisplayProjection
{
 sealed record DisplayOperatorRow(string Operator,string ExecutionStatus,string? BusinessDecision,string ReasonCode,string Explanation);
 sealed record DisplayFinancialEffects(string Status,string Explanation,string EvidenceScope,object[] Receipts);
 sealed record DisplayRow(long RowSequence,string RowId,string GroupId,string Strategy,string? TimeUtc,DisplayOperatorRow[] Operators,Guid OriginalTriggerId,string TerminalState,string TerminalExplanation,DisplayFinancialEffects FinancialEffects,EsDailyWorkflowFailure? WorkflowFailure)
 {public string? PublicationKind{get;init;}public string? Mode{get;init;}public string? Trend{get;init;}}
 static readonly DisplayFinancialEffects NoFinancialEffects=new("NotObserved","Workflow evaluation does not establish broker submission, fills or closure. No financial receipts are linked to this strategy evaluation.","StrategyEvaluationOnly",[]);
 static DisplayRow Row(long sequence,string rowId,string groupId,string strategy,string? time,DisplayOperatorRow[] operators,Guid trigger,BacktestingResidentOutput? output=null,Guid riskDecisionId=default,TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime.EsDailyWaveHandoffOutcome? handoff=null,EsDailyWorkflowFailure? workflowFailure=null)
 {
  // Retain actual records only. Historical five-record results remain available in
  // detail, but neither projection nor presentation invents downstream decisions.
  var actual=operators.Where(x=>x is not null).ToArray();
  var effects=output is null?NoFinancialEffects:Effects(output,riskDecisionId,handoff);
  var terminal=Terminal(actual);
  if(workflowFailure is not null)terminal=("StrategyError",workflowFailure.Operator+" "+workflowFailure.Boundary+": "+workflowFailure.Explanation);
  if(time is null)terminal=("StrategyError","ITI generation time is unavailable; no source-event or workflow-completion timestamp was substituted.");
  else if(terminal.State=="Pending"&&actual.LastOrDefault()?.BusinessDecision=="RiskApproved")
  {
   if(AcceptedOpening(effects.Receipts.OfType<BacktestingResidentFinancialReceipt>().ToArray()) is not null)
    terminal=("OrderSubmitted",effects.Explanation);
   else if(handoff?.Phase=="Rejected")
    terminal=(handoff.Reason is "FinancialOutcomeUnknown" or "AsyncFinancialOwnerUnavailable"?"StrategyError":"NoTrade",effects.Explanation);
   else if(handoff?.Phase is "Failed" or "Unknown"||effects.Status=="Unavailable")
    terminal=("StrategyError",effects.Explanation);
   else if(handoff?.Phase=="Pending")terminal=("Pending",effects.Explanation);
  }
  var source=output is null?null:Trigger(output,rowId);
  return new(sequence,rowId,groupId,strategy,time,actual,trigger,terminal.State,terminal.Explanation,effects,workflowFailure){PublicationKind=source?.PublicationKind.Status==EsDailyFieldStatus.Present?source.PublicationKind.Value:null,Mode=source?.Mode.Status==EsDailyFieldStatus.Present?source.Mode.Value:null,Trend=source?.Trend.Status==EsDailyFieldStatus.Present?source.Trend.Value:null};
 }
 static (string State,string Explanation) Terminal(DisplayOperatorRow[] operators)
 {
  string[] stages=["RegimeDiscovery","MarketCondition","TradeSelection","OrderComposition","RiskManagement"];
  for(var i=0;i<operators.Length;i++)
  {
   var d=operators[i];
   if(i>=stages.Length||d.Operator!=stages[i])return("StrategyError","Retained operator records are not a contiguous ordered pipeline prefix.");
   if(d.ExecutionStatus is "Pending" or "Running")return("Pending",d.Explanation);
   if(d.ExecutionStatus!="Evaluated"||d.BusinessDecision is "InputUnavailable" or "ConfigurationUnavailable" or "NoDecision")return("StrategyError",d.Explanation);
   if(d.BusinessDecision is "NotEligible" or "NotApplicable")return("NoTrade",d.Explanation);
   if(d.BusinessDecision=="BlockedByUpstream")return("StrategyError",d.Operator+": A blocked record has no preceding terminal operator decision in this projection.");
   var positive=i switch{0 or 1=>"Eligible",2=>"Selected",3=>"Composed",_=>"RiskApproved"};
   if(d.BusinessDecision!=positive)return("StrategyError",d.Operator+": The retained decision is not valid for this pipeline stage.");
  }
  return("Pending",operators.LastOrDefault()?.BusinessDecision=="RiskApproved"?"RiskManagement: Approval is recorded; waiting for actual submission acceptance.":"Waiting for the next actual operator decision; no terminal outcome is inferred.");
 }
 static IEnumerable<DisplayOperatorRow> VisibleOperators(DisplayOperatorRow[] operators)
 {
  foreach(var d in operators)
  {
   // Legacy blocked tails are audit history, not further processed decisions.
   if(d.BusinessDecision=="BlockedByUpstream")yield break;
   yield return d;
   if(d.ExecutionStatus!="Evaluated"||d.BusinessDecision is not ("Eligible" or "Selected" or "Composed" or "RiskApproved"))yield break;
  }
 }
 static string TerminalLabel(string state)=>state switch{"NoTrade"=>"No Trade","OrderSubmitted"=>"Order Submitted","StrategyError"=>"Strategy Error",_=>"Pending"};
 static bool Partial(BacktestingResidentOutput output)=>output.RuntimeView?.IsPartial==true||output.View?.IsPartial==true||output.Result?.IsPartial==true||output.ExecutionOutcome is "Failed" or "Cancelled";
 static string ProjectionState(BacktestingResidentOutput output,int rows)=>output.SaveState=="Discarded"?"Discarded":rows>0?Partial(output)?"Partial":"Available":!output.Run.IsTerminal?"Waiting":"Unavailable";
 static bool Complete(BacktestingResidentOutput output)=>output.Run.IsTerminal&&!Partial(output)&&output.SaveState!="Discarded";
}
