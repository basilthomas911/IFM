using System.Collections.Immutable;
using MessagePack;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

public sealed partial class BacktestingPreparedRamNormalGraphCreator
{
    internal static BrokerRecoveredSubmission[] RetainedFinancialOrders(BrokerSubmissionRecovery broker)
        =>broker.Orders.GroupBy(o=>o.Request.OperationId).Select(g=>
        {
            var last=g.OrderBy(o=>o.Revision).Last();
            if(g.Any(o=>o.Identity!=last.Identity||
                (o.Request with{Legs=Array.Empty<BrokerOrderLeg>()})!=(last.Request with{Legs=Array.Empty<BrokerOrderLeg>()})||
                !o.Request.Legs.AsSpan().SequenceEqual(last.Request.Legs)||
                o.Revision==last.Revision&&(o.Filled!=last.Filled||o.Cancelled!=last.Cancelled||o.FilledUnits!=last.FilledUnits)))
                throw new InvalidDataException("BACKTEST.RESIDENT.FINANCIAL_ORDER_IDENTITY_CONFLICT");
            return last;
        }).ToArray();
    // Called only while rebuilding an immutable observer publication. The proposal
    // and risk envelope are already committed by the financial owner; no new read,
    // evaluation, dispatch, or strategy-path serialization is performed here.
    internal static ImmutableArray<BacktestingResidentFinancialReceipt> CorrelateFinancialReceipts(
        ImmutableArray<BacktestingResidentFinancialReceipt> receipts,EsDailySingleActorEvidence evidence,Guid runId)
    {
        var sources=evidence.Sources.Where(s=>s.OwnerGeneration==evidence.Grant.OwnerGeneration&&s.Proposal is not null)
            .GroupBy(s=>s.Proposal!.IntentId).ToDictionary(g=>g.Key,g=>
            {
                var first=g.First().Proposal!;
                if(first.PayloadHash!=EsDailyExecutionPayloadHash.Compute(first))
                    throw new InvalidDataException("BACKTEST.RESIDENT.FINANCIAL_PROPOSAL_COMMITMENT_CONFLICT");
                var committed=MessagePackSerializer.Serialize(first);
                if(g.Skip(1).Any(s=>!MessagePackSerializer.Serialize(s.Proposal!).AsSpan().SequenceEqual(committed)))
                    throw new InvalidDataException("BACKTEST.RESIDENT.FINANCIAL_CORRELATION_CONFLICT");
                return first;
            });
        var orders=RetainedFinancialOrders(evidence.Broker);
        var operations=orders.Where(o=>o.Identity is not null&&o.Identity.GrantId==evidence.Grant.GrantId)
            .ToDictionary(o=>o.Request.OperationId);
        var bindings=new Dictionary<int,(Guid Technical,Guid Workflow,string Evaluation,string Snapshot,string Hash)>();
        foreach(var order in orders.Where(o=>!o.Request.IsClosing&&o.Identity is not null&&o.Identity.GrantId==evidence.Grant.GrantId))
        {
            if(!sources.TryGetValue(order.Request.OperationId,out var proposal)||proposal.DecisionId!=order.Identity!.DecisionId||
               !EsDailySnapshotRiskInputCodec.IsSnapshot(proposal.RiskCalculationInput))continue;
            var input=EsDailySnapshotRiskInputCodec.Decode(proposal.RiskCalculationInput);
            if(input.TechnicalDecisionId!=proposal.DecisionId||input.Snapshot.Identity.EvaluationScopeId!=runId.ToString("D"))continue;
            var risk=input.ActualResults.Single(r=>r.Operator==EsDailyOperator.RiskManagement);
            if(risk.BusinessDecision!=EsDailyBusinessDecision.RiskApproved||!Guid.TryParse(risk.DecisionId,out var workflow))continue;
            var binding=(proposal.DecisionId,workflow,input.EvaluationId,input.Snapshot.Identity.SnapshotId,input.Snapshot.SnapshotHash!);
            if(bindings.TryGetValue(order.Identity.TradeId,out var prior)&&prior!=binding)
                throw new InvalidDataException("BACKTEST.RESIDENT.FINANCIAL_CORRELATION_CONFLICT");
            bindings[order.Identity.TradeId]=binding;
        }
        var closing=orders.Where(o=>o.Request.IsClosing&&o.Identity is not null&&o.Identity.GrantId==evidence.Grant.GrantId)
            .Where(o=>sources.TryGetValue(o.Request.OperationId,out var p)&&p.ExistingTradeId==o.Identity!.TradeId&&p.DecisionId==o.Identity.DecisionId)
            .ToDictionary(o=>o.Request.OperationId,o=>sources[o.Request.OperationId]);
        var unique=receipts.GroupBy(r=>(r.Effect,r.ReceiptId)).Select(g=>
        {
            var first=g.First();
            if(g.Any(r=>r!=first))throw new InvalidDataException("BACKTEST.RESIDENT.FINANCIAL_RECEIPT_IDENTITY_CONFLICT");
            return first;
        });
        return unique.Select(receipt=>
        {
            var actual=operations.TryGetValue(receipt.OperationId,out var order)&&order.Identity!.TradeId==receipt.TradeId&&
                order.Identity.DecisionId==receipt.DecisionId&&order.Request.BrokerOrderId==receipt.BrokerOrderId;
            var linked=bindings.TryGetValue(receipt.TradeId,out var binding)&&actual&&
                (receipt.DecisionId==binding.Technical||closing.TryGetValue(receipt.OperationId,out var close)&&receipt.DecisionId==close.DecisionId)&&
                order is not null;
            var result=linked?receipt with{WorkflowDecisionId=binding.Workflow,EvaluationId=binding.Evaluation,
                SnapshotId=binding.Snapshot,SnapshotHash=binding.Hash}:receipt;
            if(linked&&closing.TryGetValue(receipt.OperationId,out var proposal)&&proposal.ExistingTradeId==receipt.TradeId&&proposal.ExitEvidence is{} exit)
                result=result with{ExitReason=exit.Reason,ExitObservedNs=exit.ObservedNs,ExitSourceOrdinal=exit.SourceOrdinal,
                    ExitOrdinalCoordinate=exit.SourceOrdinal is null?null:"OwnerMonitorDeliveryOrdinal"};
            return result;
        }).ToImmutableArray();
    }
}
