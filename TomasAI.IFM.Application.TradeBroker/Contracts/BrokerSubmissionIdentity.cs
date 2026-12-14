namespace TomasAI.IFM.Application.TradeBroker.Contracts;

/// <summary>Portfolio/Fund and source identities preserved by the acknowledged broker boundary for off-path recovery.</summary>
public sealed record BrokerSubmissionIdentity(Guid OperationId, long OwnerEpoch, string Lane,
    Guid DecisionId, string ConsumptionKey, int PortfolioId, int FundId, int OrderId, int TradeId,
    Guid GrantId, long GrantRevision);
