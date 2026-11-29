using TomasAI.IFM.Domain.Portfolio.Query;
using TomasAI.IFM.Domain.Portfolio.Shared.Queries;
using TomasAI.IFM.Domain.Portfolio.Shared.ViewModels;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Portfolio.Fund.Query;

public static class GetFundOrderTradeActions
{
    extension(GetFundOrderTradeActionsQuery query)
    {
        public Task<ServiceResult<FundOrderTradeActionsReadModel>> ExecuteAsync(PortfolioQueryParameters parameters, CancellationToken token) =>
            parameters.Service.GetOrderTradeActionsAsync(query.PortfolioId, query.FundId, query.OrderId, query.TradeId, query.Access, token);
    }
}
