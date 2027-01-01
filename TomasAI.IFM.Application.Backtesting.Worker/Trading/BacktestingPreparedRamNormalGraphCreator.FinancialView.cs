using System.Collections.Immutable;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.TradeBroker.Contracts;
namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;
public sealed partial class BacktestingPreparedRamNormalGraphCreator
{
    // The actor publishes an immutable evidence cut after normal accounting.
    // Projection reads this existing publication only; no broker or SQL operation.
    sealed partial class FinancialViewState
    {
        readonly object gate=new();EsDailySingleActorEvidence? prior;long? priorFinancialRevision;long priorAdmissionRevision;
        EsDailyPaperOwner? owner;
        BacktestingResidentFinancialView? cached;long sequence;
        public BacktestingResidentFinancialView? Read(Allocation state)
        {
            if(state.Graph is null)return null;
            lock(gate)
            {
                var paper=owner??=state.Get<EsDailyPaperOwner>();var evidence=paper.ReplayEvidence;
                if(evidence is null)return null;
                var wave=paper.ReadWaveFinancialInput();
                if(ReferenceEquals(evidence,prior)&&wave.FinancialRevision==priorFinancialRevision&&wave.AdmissionRevision==priorAdmissionRevision)return cached;
                var broker=evidence.Broker;
                // Do not silently truncate an apparently complete financial view.
                if(broker.Orders.Length>256||broker.Observations.Length>2048||broker.Receipts.Length>512)
                    throw new InvalidDataException("BACKTEST.RESIDENT.FINANCIAL_VIEW_BOUND_EXCEEDED");
                var ownedOrders=RetainedFinancialOrders(broker);
                var orders=ownedOrders.Where(o=>o.Identity is not null).ToDictionary(o=>o.Request.OperationId);
                var receipts=ImmutableArray.CreateBuilder<BacktestingResidentFinancialReceipt>();
                foreach(var receipt in broker.Receipts)
                    if(orders.TryGetValue(receipt.OperationId,out var order))
                        receipts.Add(new(order.Identity!.DecisionId,order.Identity.TradeId,receipt.Outcome.ToString(),receipt.OperationId.ToString("D"),
                            order.Identity.GrantId.ToString("D"),receipt.OperationId,receipt.BrokerOrderId,OccurredAtUtc:receipt.RecordedAtUtc));
                foreach(var observation in broker.Observations)
                    if(orders.TryGetValue(observation.OperationId,out var order))
                        receipts.Add(new(order.Identity!.DecisionId,order.Identity.TradeId,observation.Kind.ToString(),observation.ObservationId.ToString("D"),
                            observation.OperationId.ToString("D"),observation.OperationId,observation.BrokerOrderId,
                            observation.Kind==BrokerObservationKind.Execution?observation.SignedQuantity:null,
                            observation.Kind==BrokerObservationKind.Execution?observation.Price:null,
                            observation.Kind==BrokerObservationKind.Commission?observation.Commission:null,observation.OccurredAtUtc)
                            {ModeledExecutionCostUsd=observation.Kind==BrokerObservationKind.Commission?observation.ModeledExecutionCostUsd:null,
                             ModeledExecutionCostProfile=observation.Kind==BrokerObservationKind.Commission?observation.ModeledExecutionCostProfile:null});
                // Record actual retained order status as well as individual broker callbacks.
                foreach(var order in orders.Values)
                        receipts.Add(new(order.Identity!.DecisionId,order.Identity.TradeId,order.Filled?(order.Request.IsClosing?"ClosingOrderFilled":"OpeningOrderFilled"):
                            order.Cancelled?"OrderCancelled":order.Request.IsClosing?"ClosingOrderPending":"OpeningOrderPending",order.Request.BrokerOrderId,order.Request.OperationId.ToString("D"),
                            order.Request.OperationId,order.Request.BrokerOrderId));
                cached=BacktestingResidentFinancialReceiptProjection.Complete(new(state.RunId,state.SourceEpoch,++sequence,broker.CommitRevision,wave.FinancialRevision,broker.Account.AsOfUtc,
                    broker.AccountAlias,broker.Account.Currency,evidence.Grant.InitialAccountCash,broker.Account.CashBalance,
                    wave.PositionState.ToString(),wave.SignedQuantity,broker.Account.Complete,evidence.Retired,CorrelateFinancialReceipts(receipts.ToImmutable(),evidence,state.RunId))
                    {AdmissionRevision=wave.AdmissionRevision,PositionObservedNs=wave.ObservedNs});
                prior=evidence;priorFinancialRevision=wave.FinancialRevision;priorAdmissionRevision=wave.AdmissionRevision;return cached;
            }
        }
    }
}
