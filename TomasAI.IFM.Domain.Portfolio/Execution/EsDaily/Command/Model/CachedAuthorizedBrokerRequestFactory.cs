using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.CapacityReservation.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;

public static class CachedAuthorizedBrokerRequestFactory
{
    /// <summary>Pure mapping. The conservative standing envelope, not caller-supplied amounts, binds broker capital.</summary>
    public static BrokerOrderRequest Create(EsDailyExecutionGrant grant, EsDailyExecutionProposal proposal,
        EsDailyExecutionHold hold)
    {
        if (hold.IntentId != proposal.IntentId || hold.DecisionId != proposal.DecisionId || hold.OrderId <= 0 || hold.TradeId <= 0 ||
            proposal.RootSymbol != "ES" || proposal.Horizon != "Daily" || proposal.Contract != grant.ExactContract ||
            proposal.SignedQuantity is not (-1 or 1) ||
            proposal.LimitPrice <= 0 || proposal.LimitPrice % .25m != 0)
            throw new ArgumentException("Cached authorization/request identity mismatch.");
        var price = proposal.SignedQuantity * proposal.LimitPrice;
        return new(grant.AccountAlias, BrokerEnvironment.Emulator,
            $"ESD/{grant.PortfolioId}/{grant.FundId}/{hold.OrderId}/{hold.TradeId}", hold.IntentId,
            hold.DecisionId, BrokerOrderShape.FuturesOutright, hold.IsClosing,
            [new(hold.DecisionId, proposal.Contract, proposal.SignedQuantity, null, null, null, 50m)],
            price, price, price, .25m, proposal.ValidUntilUtc, proposal.PayloadHash, proposal.PolicyHash,
            hold.IsClosing ? 0m : CapacityAdmissionModel.Funding(grant.Envelope),
            hold.IsClosing ? 0m : grant.Envelope.LossCharge);
    }
}
