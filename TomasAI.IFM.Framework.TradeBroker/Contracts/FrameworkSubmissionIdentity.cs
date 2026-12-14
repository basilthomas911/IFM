namespace TomasAI.IFM.Framework.TradeBroker.Contracts;

/// <summary>Recovery correlation for the opt-in acknowledged submission lane; not a fill/lifecycle command.</summary>
public sealed record FrameworkSubmissionIdentity(Guid OperationId, long OwnerEpoch, string Lane,
    Guid DecisionId, string ConsumptionKey, int PortfolioId, int FundId, int OrderId, int TradeId,
    Guid GrantId, long GrantRevision);
