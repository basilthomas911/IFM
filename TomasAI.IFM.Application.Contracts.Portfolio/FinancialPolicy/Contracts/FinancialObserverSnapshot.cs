namespace TomasAI.IFM.Domain.Portfolio.Shared.Financial;

/// <summary>Presentation-only values from one read-only MVCC snapshot. Not admission or spending evidence.</summary>
public sealed record FinancialObserverSnapshot(FinancialBalanceSnapshot Balances,
    FundPerformanceMetrics Metrics, FinancialCapacityUsage Capacity);
