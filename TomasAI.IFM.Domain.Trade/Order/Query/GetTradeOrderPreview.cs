using TomasAI.IFM.Domain.Trade.Order.Query.Actor;
using TomasAI.IFM.Domain.Trade.Order.Query.Model;
using TomasAI.IFM.Domain.Trade.Shared.Order;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Order.Query;

/// <summary>Read-only draft calculation handler; never applies events or authorizes an order.</summary>
public static class GetTradeOrderPreview
{

    /// <param name="query">
    /// The draft and exact quote inputs to compute.
    /// The provisional strategy preview request.
    /// </param>
    extension(GetTradeOrderPreviewQuery query)
    {
        /// <summary>Returns calculated strategy economics or a structured invalid-draft failure.</summary>
        ///
        /// <param name="context">The resolved reference-data context.</param>
        /// <param name="cancellationToken">Cancellation of the read-only request.</param>
        /// <returns>The typed success or invalid-input result.</returns>
        public async ValueTask<ServiceResult<TradeOrderPreview>> ExecuteAsync(ITradeOrderQueryContext context, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(query);
            ArgumentNullException.ThrowIfNull(context);
            cancellationToken.ThrowIfCancellationRequested();
            ServiceResult<TradeOrderPreview> result;
            try
            {
                var request = query.TradeOrderPreviewRequest;
                if (request.SelectedLegs is { Length: > 0 and <= 4 } legs)
                {
                    var first = legs[0];
                    var underlyingId = first.IsFuture ? first.ContractId
                        : (await context.DbFactory.SecuritiesDb.GetFuturesOptionContractAsync(first.ContractId, cancellationToken).ConfigureAwait(false))?.UnderlyingContractId;
                    var underlying = string.IsNullOrWhiteSpace(underlyingId) ? null
                        : await context.DbFactory.SecuritiesDb.GetFuturesContractAsync(underlyingId, cancellationToken).ConfigureAwait(false);
                    if (underlying is null) throw new InvalidOperationException("Preview underlying reference is unavailable.");
                    request = request with
                    {
                        TickIncrement = ManualOrderEntryPolicy.Tick(underlying.Symbol, first.IsFuture,
                        underlying.TickSize, context.PreparationConfiguration)
                    };
                }
                var preview = TradeOrderPreviewCompute.Create(request);
                if (request.PortfolioId > 0 && request.FundId > 0 && request.OrderId > 0 && request.TradeId > 0)
                {
                    var order = await context.DbFactory.PortfolioDb.GetOrderAsync(request.OrderId, cancellationToken).ConfigureAwait(false);
                    var trades = await context.DbFactory.PortfolioDb.GetOrderTradesAsync(request.OrderId, 3, cancellationToken).ConfigureAwait(false);
                    var trade = trades.SingleOrDefault(t => t.TradeId == request.TradeId);
                    var execution = trade is { ExecutionOrderId: > 0 } && trade.ExecutionAttemptId != Guid.Empty
                        ? await context.DbFactory.TradeDb.GetOrderExecutionAsync(new(request.PortfolioId, request.FundId, trade.ExecutionOrderId),
                            trade.ExecutionAttemptId, cancellationToken).ConfigureAwait(false) : null;
                    var after = await context.DbFactory.PortfolioDb.GetOrderAsync(request.OrderId, cancellationToken).ConfigureAwait(false);
                    preview = TradeOrderSubmitPolicy.Apply(request, preview, after?.AggregateVersion == order?.AggregateVersion ? order : null,
                        trade, execution, context.MarketSessionAuthority?.Current,
                        request.BrokerEnvironment == "Emulator" && string.Equals(Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT"), "Development", StringComparison.Ordinal));
                }
                else preview = preview with { CanEdit = false, CanSubmit = false, SubmitDisabledReason = "Select a scoped trade before submitting." };
                result = new ServiceOk<TradeOrderPreview>(preview);
            }
            catch (ArgumentException exception) { result = new ServiceFailed<TradeOrderPreview>(400, exception.Message); }
            catch (InvalidOperationException exception) { result = new ServiceFailed<TradeOrderPreview>(503, exception.Message); }
            catch (OverflowException) { result = new ServiceFailed<TradeOrderPreview>(400, "TradeOrder.Preview.NUMERIC_OVERFLOW: draft values exceed supported numeric limits."); }
            return result;
        }

        /// <summary>Computes the preview without changing actor or persisted state.</summary>
        ///
        /// <returns>Backend-calculated strategy totals.</returns>
        internal TradeOrderPreview Compute() => TradeOrderPreviewCompute.Create(query.TradeOrderPreviewRequest);
    }
}
