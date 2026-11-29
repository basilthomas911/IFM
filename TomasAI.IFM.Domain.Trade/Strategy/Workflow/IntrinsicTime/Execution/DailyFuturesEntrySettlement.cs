using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Trade.Model;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Order.Execution;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution;

public static class DailyFuturesEntrySettlement
{
    public static async Task NotifyAsync(IActorService actors,OrderExecutionDefinition execution,CancellationToken token=default)
    {
        if(execution.PositionType!=TradeOrderPositionType.Opening || execution.Order.StrategyWorkflowId is null
            || !execution.Components.Any(c=>c.StrategyKind==TradeStrategyKind.FuturesOutright)) return;
        var fills=execution.Fills.Any(fill=>fill.SignedQuantity!=0);
        var terminal=execution.Status is OrderExecutionStatus.Filled or OrderExecutionStatus.Cancelled or OrderExecutionStatus.Rejected;
        if(!fills&&!terminal) return;
        var id=TradeHandoffIdentity.Create("daily-entry-settlement",execution.Id.Format()+"|"+FinancialCanonicalHash.Compute(execution));
        await NotifyCoreAsync(actors,execution.Order,execution.TradeOrderId,id,fills,terminal,
            !fills && execution.Status is OrderExecutionStatus.Cancelled or OrderExecutionStatus.Rejected,token).ConfigureAwait(false);
    }

    public static async Task NotifyExpiredAsync(IActorService actors,Shared.Strategy.Workflow.IntrinsicTime.Execution.StrategyExecutionHandoffDefinition expired,CancellationToken token=default)
    {
        // Only the confirmed unsubmitted-expiry path has both financial release and Fund cancellation evidence.
        if(expired.Phase!=Shared.Strategy.Workflow.IntrinsicTime.Execution.StrategyExecutionHandoffPhase.Expired
            || expired.Execution is not null || expired.FinancialReceipt is null || expired.FundEvidence?.Status!="Cancelled"
            || expired.Order.PositionType!=TradeOrderPositionType.Opening
            || !expired.Order.Components.Any(c=>c.StrategyKind==TradeStrategyKind.FuturesOutright)) return;
        var id=TradeHandoffIdentity.Create("daily-entry-expiry",expired.Id.Format()+"|"+expired.IntentHash);
        await NotifyCoreAsync(actors,expired.Order,expired.Order.Id,id,false,true,true,token).ConfigureAwait(false);
    }

    static async Task NotifyCoreAsync(IActorService actors,TradeOrderDefinition order,TradeOrderId orderId,Guid id,bool fills,bool terminal,bool cancelled,CancellationToken token)
    {
        if(order.DecisionEvidence is not { IsValid:true } evidence
            || evidence.Source!=typeof(ExecuteOrderCompositionPipelineCommand).FullName) return;
        var accepted=evidence.Read<ExecuteOrderCompositionPipelineCommand>();
        if(accepted.WorkflowView.DailyFuturesEntry is not { DcTriggerId: var dc } || dc==Guid.Empty
            || accepted.WorkflowEntityId.Assignment is not { Family:"Future",Timeframe:TimeFrameType.Daily } assignment
            || assignment.PortfolioId!=orderId.PortfolioId || assignment.FundId!=orderId.FundId
            || order.StrategyWorkflowId!=accepted.WorkflowId.Value) return;
        var command=new SettleDailyFuturesEntryCommand { CommandId=id,SourceEventId=id,EntityId=accepted.WorkflowEntityId,
            OpeningWorkflowId=accepted.WorkflowId,DcTriggerId=dc,HasFills=fills,Terminal=terminal,
            ConfirmedZeroFillCancellation=cancelled,
            Subject=new(ActorType.Command,SettleDailyFuturesEntryCommand.Actor,SettleDailyFuturesEntryCommand.Verb,accepted.WorkflowEntityId.Format()) };
        var result=await actors.RequestAsync<SettleDailyFuturesEntryCommand,IntrinsicTimeStrategyWorkflowEntityId>(command,token).ConfigureAwait(false);
        if(!result.Success || result.Value!=id) throw new InvalidOperationException("Daily entry settlement remains pending: "+result.ErrorMessage);
    }
}
