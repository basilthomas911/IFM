using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.Contracts;

namespace TomasAI.IFM.Application.TradeBroker.Mapping;

/// <summary>Explicit mapping between application and provider-neutral framework contracts.</summary>
public static class TradeBrokerMapper
{
    public static FrameworkSubmissionIdentity ToFramework(BrokerSubmissionIdentity value) => new(value.OperationId,
        value.OwnerEpoch, value.Lane, value.DecisionId, value.ConsumptionKey, value.PortfolioId, value.FundId,
        value.OrderId, value.TradeId, value.GrantId, value.GrantRevision);
    public static BrokerSubmissionIdentity ToApplication(FrameworkSubmissionIdentity value) => new(value.OperationId,
        value.OwnerEpoch, value.Lane, value.DecisionId, value.ConsumptionKey, value.PortfolioId, value.FundId,
        value.OrderId, value.TradeId, value.GrantId, value.GrantRevision);
    public static BrokerOrderRequest ToApplication(FrameworkOrderRequest value) => new(value.AccountAlias,
        BrokerEnvironment.Emulator, value.BrokerOrderId, value.OperationId, value.ComponentId, (BrokerOrderShape)value.Shape,
        value.IsClosing, [.. value.Legs.Select(leg => new BrokerOrderLeg(leg.LegId, leg.ContractId, leg.SignedQuantity,
            leg.Strike, leg.Expiry, leg.PutCall, leg.CashMultiplier))], value.SignedNetDebitLimit, value.MinimumLimit,
        value.MaximumLimit, value.TickIncrement, value.ValidUntilUtc, value.ApprovalHash, value.ContractReferenceHash,
        value.RequiredCapital, value.MaximumLoss, (BrokerOrderType)value.OrderType, (BrokerAlgorithm)value.Algorithm,
        value.TimeInForce, value.AlgorithmPace);
    public static BrokerSubmissionRecovery ToApplication(FrameworkSubmissionRecovery value) => new(value.AccountAlias,
        value.OwnerEpoch, value.BrokerGeneration, value.CommitRevision, value.ObservationSequence, ToApplication(value.Account),
        [.. value.Orders.Select(order => new BrokerRecoveredSubmission(ToApplication(order.Request),
            order.Identity is null ? null : ToApplication(order.Identity), order.Revision, order.FilledUnits, order.Filled, order.Cancelled))],
        [.. value.Observations.Select(ToApplication)], [.. value.Identities.Select(ToApplication)],
        [.. value.Receipts.Select(ToApplication)]);
    public static FrameworkMarketQuote ToFramework(BrokerMarketQuote value) => new(value.ContractId,
        value.Bid, value.Ask, value.BidSize, value.AskSize, value.MarketTimeUtc,
        value.SourceEpoch, value.SourceSequence, value.MarketDataSource);
    public static FrameworkOrderRequest ToFramework(BrokerOrderRequest x) 
    {
        ArgumentNullException.ThrowIfNull(x);
        return new(x.AccountAlias, x.BrokerOrderId, x.OperationId,
        x.ComponentId, (FrameworkOrderShape)x.Shape, x.IsClosing,
        [.. x.Legs.Select(l => new FrameworkOrderLeg(l.LegId, l.ContractId, l.SignedQuantity, l.Strike, l.Expiry, l.PutCall, l.CashMultiplier))],
        x.SignedNetDebitLimit, x.MinimumLimit, x.MaximumLimit, x.TickIncrement, x.ValidUntilUtc, x.ApprovalHash, x.ContractReferenceHash,
        x.RequiredCapital, x.MaximumLoss, (FrameworkOrderType)x.OrderType, (FrameworkOrderAlgorithm)x.Algorithm, x.TimeInForce, x.AlgorithmPace);
    }

    public static FrameworkLimitUpdate ToFramework(BrokerLimitUpdate x) 
    {
        ArgumentNullException.ThrowIfNull(x);
        return new(x.AccountAlias, x.BrokerOrderId, x.OperationId, x.NewSignedNetDebitLimit, x.ExpectedRevision);
    }
    public static FrameworkCancelRequest ToFramework(BrokerCancelRequest x) 
    {
        ArgumentNullException.ThrowIfNull(x);
        return new(x.AccountAlias, x.BrokerOrderId, x.OperationId, x.ExpectedRevision);
    }
    public static BrokerDispatchReceipt ToApplication(FrameworkDispatchReceipt x) 
    {
        ArgumentNullException.ThrowIfNull(x);
        return new((BrokerDispatchOutcome)x.Outcome, x.OperationId, x.BrokerOrderId, x.Category, x.Detail, x.RecordedAtUtc);
    }
    public static BrokerObservation ToApplication(FrameworkBrokerObservation x) 
    {
        ArgumentNullException.ThrowIfNull(x);
        return new()
    {
        Kind = (BrokerObservationKind)x.Kind,
        ObservationId = x.ObservationId,
        AccountAlias = x.AccountAlias,
        BrokerOrderId = x.BrokerOrderId,
        OperationId = x.OperationId,
        ComponentId = x.ComponentId,
        LegId = x.LegId,
        ContractId = x.ContractId,
        ExternalExecutionId = x.ExternalExecutionId,
        SignedQuantity = x.SignedQuantity,
        Price = x.Price,
        Commission = x.Commission,
        ModeledExecutionCostUsd = x.ModeledExecutionCostUsd,
        ModeledExecutionCostProfile = x.ModeledExecutionCostProfile,
        OrderRevision = x.OrderRevision,
        SourceEpoch = x.SourceEpoch,
        SourceSequence = x.SourceSequence,
        OccurredAtUtc = x.OccurredAtUtc,
        Category = x.Category,
        Detail = x.Detail,
        ExecutionFinal = x.ExecutionFinal
    };
    }
    public static BrokerAccountSnapshot ToApplication(FrameworkAccountSnapshot x) 
    {
        ArgumentNullException.ThrowIfNull(x);
        return new(x.AccountAlias, x.Currency,
        x.CashBalance, x.AvailableFunds, x.Complete, x.NewRiskAllowed, x.Generation, x.AsOfUtc,
        [.. x.Positions.Select(p => new BrokerAccountPosition(p.ContractId, p.SignedQuantity, p.AveragePrice))]) { SourceSequence = x.SourceSequence };
    }
}
