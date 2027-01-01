using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Backtesting.Control;
internal static partial class BacktestingResidentDisplayProjection
{
    static Guid RiskDecision(IEnumerable<EsDailyOperatorResult> decisions,string snapshot)
        => Guid.TryParse(decisions.FirstOrDefault(d=>d.Identity.SnapshotId==snapshot&&d.Operator==EsDailyOperator.RiskManagement&&d.BusinessDecision==EsDailyBusinessDecision.RiskApproved)?.DecisionId,out var id)?id:Guid.Empty;
    static BacktestingResidentFinancialView? CurrentFinancial(BacktestingResidentOutput output)
    {
        var view=output.FinancialView;
        if(view is not null&&(view.RunId!=output.Run.RunId||view.SourceEpoch!=(output.SourceEpoch??output.RuntimeView?.SourceEpoch??output.View?.SourceEpoch)))
            throw new BacktestingControlFailure(409,"BACKTEST.RESIDENT.FINANCIAL_VIEW_SCOPE_MISMATCH");
        return view;
    }
    static DisplayFinancialEffects Effects(BacktestingResidentOutput output,Guid decision,EsDailyWaveHandoffOutcome? handoff)
    {
        if(output.FinancialViewError is{} error)return new("Unavailable",error,"CurrentRunFinancialOwner",[]);
        var view=CurrentFinancial(output);
        var linked=(view?.Receipts??[]).Where(r=>decision!=Guid.Empty&&(r.WorkflowDecisionId==decision||r.WorkflowDecisionId is null&&r.DecisionId==decision)).ToArray();
        if(linked.Length>64)throw new BacktestingControlFailure(413,"BACKTEST.RESIDENT.FINANCIAL_RECEIPTS_SELECT_DETAIL");
        if(linked.Length>0)
        {
            var closing=linked.Any(r=>r.Effect=="ClosingOrderFilled");
            var state=view!.Retired&&closing?"Closed":linked.Any(r=>r.Effect=="ClosingOrderPending")?"ClosingPending":
                linked.Any(r=>r.Effect=="Execution")?"FillObserved":AcceptedOpening(linked) is not null?"Submitted":linked.Any(r=>r.Effect=="OpeningOrderPending")?"PendingAcceptance":"BrokerReceiptObserved";
            var accepted=AcceptedOpening(linked);
            var explanation=accepted is null?"Observed linked financial receipt(s): "+string.Join(", ",linked.Select(r=>r.Effect).Distinct())+"; no matching opening acceptance receipt is available.":AcceptedExplanation(accepted,linked);
            return new(state,explanation,
                "CurrentRunBrokerReceipts",linked.Cast<object>().ToArray());
        }
        if(decision!=Guid.Empty&&handoff is not null)
            return new(handoff.Phase,HandoffExplanation(handoff.Phase,handoff.Reason),"CurrentRunProtectedHandoff",[handoff]);
        return output.FinancialStatus is not null?
            new("NotObserved","No broker receipt is linked to this evaluation. Financial execution is owned separately; approval alone is not submission.","CurrentRunFinancialOwner",[]):NoFinancialEffects;
    }
    static void FinancialCoverage(BacktestingResidentOutput output,Dictionary<string,string> gaps)
    {
        if(output.FinancialViewError is{} error)gaps["Financial"]=error;
        else if(CurrentFinancial(output) is not null)gaps.Remove("Financial");
        else if(output.FinancialStatus is not null)gaps["Financial"]="Waiting for this run's reconciled financial-owner publication; no financial values are synthesized.";
    }
}
