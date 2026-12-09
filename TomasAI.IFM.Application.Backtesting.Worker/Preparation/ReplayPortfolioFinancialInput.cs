using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.Shared.ViewModels;

namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;

/// <summary>Frozen normal business definitions. Mutable runtime revisions are
/// obtained from their owning aggregates; these initial values are never
/// substituted for committed financial authority.</summary>
public sealed record ReplayPortfolioFinancialBaseline(PortfolioReadModel Portfolio,
    PortfolioFinancialPolicyReadModel Policy, FundMandateReadModel Fund,
    FundAllocationReadModel Allocation, FundRiskEnvelopeReadModel Envelope,
    FundTradeTemplateAssignmentReadModel[] Assignments, LedgerConfigurationRequest Ledger);

/// <summary>One explicitly accepted run's financial input. No capital, limits,
/// account, currency, date or operation identity has a product default.</summary>
public sealed record ReplayPortfolioFinancialInput(int Version, string FrozenInputSha256,
    string BaselineSha256, ReplayPortfolioFinancialBaseline Baseline, DateOnly ValueDate,
    decimal InitialCapitalUsd, Guid OpeningOperationId, Guid OpeningSourceEventId, Guid QualificationOperationId);

public sealed record ReplayPortfolioFinancialReadiness(int PortfolioId, int FundId, int BookId,
    long FinancialRevision, decimal CashUsd, string OperatingState, long OpeningJournalId,
    Guid ReconciliationId);

public sealed record ReplayFinancialRiskLimits(decimal ProtectedReserveUsd, decimal MaximumRiskPerTradeUsd,
    decimal MaximumAggregateRiskUsd, decimal MaximumMarginUsd, decimal MaximumGrossNotionalUsd,
    decimal MaximumDrawdownUsd, int MaximumContracts, int MaximumOpenPositions);

public sealed record ReplayFinancialChartIds(int Cash, int Equity, int Expense,
    int Asset, int UnrealizedPnl, int RealizedPnl);
