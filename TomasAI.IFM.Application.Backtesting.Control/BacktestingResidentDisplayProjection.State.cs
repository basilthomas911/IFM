namespace TomasAI.IFM.Application.Backtesting.Control;
internal static partial class BacktestingResidentDisplayProjection
{
 sealed record DisplayOperatorRow(string Operator,string ExecutionStatus,string? BusinessDecision,string ReasonCode,string Explanation);
 sealed record DisplayFinancialEffects(string Status,string Explanation,string EvidenceScope,object[] Receipts);
 sealed record DisplayRow(long RowSequence,string RowId,string GroupId,string Strategy,string? TimeUtc,DisplayOperatorRow[] Operators,Guid OriginalTriggerId,string TerminalState,string TerminalExplanation,DisplayFinancialEffects FinancialEffects);
 static readonly DisplayFinancialEffects NoFinancialEffects=new("NotObserved","Workflow evaluation does not establish broker submission, fills or closure. No financial receipts are linked to this strategy evaluation.","StrategyEvaluationOnly",[]);
 static DisplayRow Row(long sequence,string rowId,string groupId,string strategy,string? time,DisplayOperatorRow[] operators,Guid trigger)
 {
  string[] stages=["RegimeDiscovery","MarketCondition","TradeSelection","OrderComposition","RiskManagement"];
  var complete=stages.Select(stage=>operators.FirstOrDefault(x=>x is not null&&x.Operator==stage)??new(stage,"NotExecuted",null,"PROJECTION.OPERATOR_UNAVAILABLE","This operator decision is not available in the retained projection.")).ToArray();
  var terminal=Terminal(complete);return new(sequence,rowId,groupId,strategy,time,complete,trigger,terminal.State,terminal.Explanation,NoFinancialEffects);
 }
 static (string State,string Explanation) Terminal(DisplayOperatorRow[] operators)
 {
  if(operators.Length!=5||operators.Any(x=>x is null||x.ReasonCode=="PROJECTION.OPERATOR_UNAVAILABLE"))return("PartialProjection","Not all five operator decisions are available in this projection.");
  var failure=operators.FirstOrDefault(x=>x.ExecutionStatus is "Failed" or "TimedOut" or "Interrupted");
  if(failure is not null)return(failure.ExecutionStatus=="Interrupted"?"Interrupted":"TechnicalFailure",failure.Operator+": "+failure.Explanation);
  var pending=operators.FirstOrDefault(x=>x.ExecutionStatus is "Pending" or "Running");
  if(pending is not null)return("Waiting",pending.Operator+": "+pending.Explanation);
  var waiting=operators.FirstOrDefault(x=>x.ReasonCode is "TS.WAITING_FIRST_EVENT" or "TS.WAITING_SUBSEQUENT_SOURCE");
  if(waiting is not null)return("Waiting",waiting.Operator+": "+waiting.Explanation);
  foreach(var d in operators)
  {
   var state=d.BusinessDecision switch{"InputUnavailable"=>"InputUnavailable","ConfigurationUnavailable"=>"ConfigurationUnavailable","NotEligible"=>"NoTrade","NotApplicable"=>"NotApplicable","NoDecision"=>d.ExecutionStatus=="NotExecuted"?"NotExecuted":"NoDecision",_=>null};
   if(state is not null)return(state,d.Operator+": "+d.Explanation);
  }
  var risk=operators.FirstOrDefault(x=>x.Operator=="RiskManagement");
  if(risk?.BusinessDecision=="RiskApproved")return("ReadyForSubmission",risk.Explanation+" Submission, fill and close require separate financial receipts.");
  var blocked=operators.FirstOrDefault(x=>x.BusinessDecision=="BlockedByUpstream");
  if(blocked is not null)return("BlockedByUpstream",blocked.Operator+": "+blocked.Explanation);
  var notExecuted=operators.FirstOrDefault(x=>x.ExecutionStatus=="NotExecuted");
  return notExecuted is null?("NoDecision","No final risk approval or explained strategy end state is present."):("NotExecuted",notExecuted.Operator+": "+notExecuted.Explanation);
 }
 static bool Partial(BacktestingResidentOutput output)=>output.RuntimeView?.IsPartial==true||output.View?.IsPartial==true||output.Result?.IsPartial==true||output.ExecutionOutcome is "Failed" or "Cancelled";
 static string ProjectionState(BacktestingResidentOutput output,int rows)=>output.SaveState=="Discarded"?"Discarded":rows>0?Partial(output)?"Partial":"Available":!output.Run.IsTerminal?"Waiting":"Unavailable";
 static bool Complete(BacktestingResidentOutput output)=>output.Run.IsTerminal&&!Partial(output)&&output.SaveState!="Discarded";
}
