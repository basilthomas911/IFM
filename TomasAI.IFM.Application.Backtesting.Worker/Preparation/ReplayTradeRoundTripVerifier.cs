using MessagePack;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.TradeDb;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;

/// <summary>Final read-only evidence joins. A projected policy label alone is
/// not proof that its committed decision and workflow opened the actual trade.</summary>
public sealed class ReplayTradeRoundTripVerifier(IEventSourceActorDbContext events, ITradeDbReadContext trades)
{
    public static bool HasSingleContractChronology(IEnumerable<TomasAI.IFM.Framework.TradeBroker.Contracts.FrameworkBrokerObservation> executions)
    {
        var quantities = new Dictionary<string, int>(StringComparer.Ordinal);
        long sequence = -1; DateTime previous = DateTime.MinValue;
        foreach (var execution in executions)
        {
            if (execution.SourceSequence <= sequence || execution.OccurredAtUtc < previous
                || execution.OccurredAtUtc.Kind != DateTimeKind.Utc || execution.SignedQuantity == 0
                || string.IsNullOrWhiteSpace(execution.ContractId)) return false;
            sequence = execution.SourceSequence; previous = execution.OccurredAtUtc;
            quantities[execution.ContractId] = quantities.GetValueOrDefault(execution.ContractId) + execution.SignedQuantity;
            if (quantities.Values.Sum(value => Math.Abs(value)) > 1) return false;
        }
        return true;
    }

    public async Task<bool> VerifySourceAsync(EstablishedTradeDefinition trade, CancellationToken token)
        => await ResolveOpeningWorkflowIdAsync(trade,token).ConfigureAwait(false) is not null;

    /// <summary>Resolves immutable opening provenance from the accepted execution,
    /// never from the cleared pending-opportunity ownership fields.</summary>
    public async Task<Guid?> ResolveOpeningWorkflowIdAsync(EstablishedTradeDefinition trade,CancellationToken token)
    {
        if(trade.DailyFuturesEntry?.EsDaily is not{} entry||entry.Decision.Id==Guid.Empty
            ||entry.SessionId.Date!=trade.DailyFuturesEntry.ValueDate||trade.ExecutionAttemptId==Guid.Empty
            ||trade.SourceComponentId==Guid.Empty||trade.OriginalFills.Length==0) return null;
        var orderId=new TradeOrderId(trade.Id.PortfolioId,trade.Id.FundId,trade.Id.OrderId);
        var execution=await trades.GetOrderExecutionAsync(orderId,trade.ExecutionAttemptId,token).ConfigureAwait(false);
        if(execution is not{Status:OrderExecutionStatus.Filled,PositionType:TradeOrderPositionType.Opening}
            ||execution.TradeOrderId!=orderId||execution.ExecutionAttemptId!=trade.ExecutionAttemptId
            ||execution.Order.Id!=orderId||execution.Order.PositionType!=TradeOrderPositionType.Opening
            ||execution.Order.StrategyWorkflowId is not{} workflowId||workflowId==Guid.Empty
            ||execution.Order.DecisionEvidence is not{IsValid:true} acceptedEvidence
            ||acceptedEvidence.Source!=typeof(TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands.ExecuteOrderCompositionPipelineCommand).FullName)
            return null;
        if(execution.Components.Select(value=>value.ComponentId).Distinct().Count()!=execution.Components.Length
            ||execution.Order.Components.Select(value=>value.ComponentId).Distinct().Count()!=execution.Order.Components.Length) return null;
        var component=execution.Components.SingleOrDefault(value=>value.ComponentId==trade.SourceComponentId);
        var approvedComponent=execution.Order.Components.SingleOrDefault(value=>value.ComponentId==trade.SourceComponentId);
        if(component is null||approvedComponent is null
            ||!MessagePackSerializer.Serialize(approvedComponent).SequenceEqual(MessagePackSerializer.Serialize(component))
            ||component.ReservedTradeId!=trade.Id.TradeId||component.StrategyKind!=trade.StrategyKind
            ||!MessagePackSerializer.Serialize(component.Legs).SequenceEqual(MessagePackSerializer.Serialize(trade.Legs))
            ||trade.OriginalFills.Any(fill=>fill.ExecutionAttemptId!=execution.ExecutionAttemptId||fill.ComponentId!=component.ComponentId)
            ||!MessagePackSerializer.Serialize(execution.Fills.Where(fill=>fill.ComponentId==component.ComponentId).ToArray())
                .SequenceEqual(MessagePackSerializer.Serialize(trade.OriginalFills))) return null;
        TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands.ExecuteOrderCompositionPipelineCommand accepted;
        try { accepted=acceptedEvidence.Read<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands.ExecuteOrderCompositionPipelineCommand>(); }
        catch(Exception error) when(error is InvalidDataException or MessagePackSerializationException) { return null; }
        if(accepted.WorkflowId.Value!=workflowId||accepted.WorkflowView.WorkflowId.Value!=workflowId
            ||accepted.WorkflowView.DailyFuturesEntry?.EsDaily is not{} frozen
            ||!MessagePackSerializer.Serialize(frozen).SequenceEqual(MessagePackSerializer.Serialize(entry))
            ||!await new EsDailyDecisionSourceVerifier(events).VerifyAsync(entry,token).ConfigureAwait(false)) return null;
        var view=await trades.GetIntrinsicTimeStrategyWorkflowViewAsync(new(workflowId),token).ConfigureAwait(false);
        return view is not null&&view.WorkflowId.Value==workflowId&&view.TriggerEventId==entry.Decision.Id
            &&view.EntityId.Assignment is{} assignment&&assignment.PortfolioId==trade.Id.PortfolioId
            &&assignment.FundId==trade.Id.FundId&&assignment.Family=="Future"
            &&view.DailyFuturesEntry?.EsDaily is{} recorded
            &&MessagePackSerializer.Serialize(recorded).SequenceEqual(MessagePackSerializer.Serialize(entry)) ? workflowId : null;
    }

    public static bool HasValidFillShape(EstablishedTradeDefinition trade, decimal? commissionPerContractSideUsd)
    {
        if (trade.OriginalFills.Length == 0 || trade.Legs.Length != 1 || trade.Legs[0].CashMultiplier != 50
            || trade.DailyFuturesEntry?.EsDaily is not { } source || source.Decision.TradeDirection is not (1 or -1)) return false;
        var all = trade.OriginalFills.Concat(trade.ClosingFills).ToArray();
        if (all.Any(fill => fill.ExecutionFillId == Guid.Empty || string.IsNullOrWhiteSpace(fill.ExternalExecutionId)
            || fill.FilledAtUtc.Kind != DateTimeKind.Utc || fill.Price <= 0 || fill.SignedQuantity == 0
            || fill.ContractId != source.SessionId.Contract || fill.Commission < 0
            || commissionPerContractSideUsd is { } fee && fill.Commission != Math.Abs(fill.SignedQuantity) * fee)
            || all.Select(fill => fill.ExternalExecutionId).Distinct(StringComparer.Ordinal).Count() != all.Length) return false;
        var direction = source.Decision.TradeDirection;
        if (trade.OriginalFills.Any(fill => Math.Sign(fill.SignedQuantity) != direction)
            || trade.OriginalFills.Sum(fill => Math.Abs(fill.SignedQuantity)) != 1
            || trade.ClosingFills.Any(fill => Math.Sign(fill.SignedQuantity) != -direction)) return false;
        return trade.Status != EstablishedTradeStatus.Closed || trade.ClosedAtUtc is not null
            && trade.ClosingFills.Length > 0 && all.Sum(fill => fill.SignedQuantity) == 0
            && trade.ClosingFills.Min(fill => fill.FilledAtUtc) >= trade.OriginalFills.Max(fill => fill.FilledAtUtc);
    }
}
