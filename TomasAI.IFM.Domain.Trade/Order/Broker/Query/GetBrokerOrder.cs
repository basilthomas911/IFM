using TomasAI.IFM.Domain.Trade.Order.Broker.Query.Actor;
using TomasAI.IFM.Domain.Trade.Shared.Order.Broker;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Order.Broker.Query;
/// <summary>Handles the single broker-order detail query.</summary>
public static class GetBrokerOrder
{

    extension(GetBrokerOrderQuery query)
    {
        /// <summary>Returns the latest committed projection or an empty definition when unavailable.</summary>
        public async ValueTask<ServiceResult<BrokerOrderDefinition?>> ExecuteAsync(IBrokerOrderQueryContext context, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(context);
            ArgumentNullException.ThrowIfNull(query);
            cancellationToken.ThrowIfCancellationRequested();
            context.Store.TryGet(query.BrokerOrderId, out var value);
            var execution = value is not null && context.DbFactory is { } db
                ? await db.TradeDb.GetOrderExecutionAsync(value.Id.Execution.TradeOrder, value.Id.Execution.ExecutionAttemptId, cancellationToken).ConfigureAwait(false) : null;
            return new ServiceResult<BrokerOrderDefinition?>(value is null ? null : Command.Model.BrokerOrderActionPolicy.ForRead(value, execution));
        }
    }
}
