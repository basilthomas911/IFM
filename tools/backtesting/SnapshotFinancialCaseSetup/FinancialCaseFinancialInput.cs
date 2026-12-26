using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.Shared.ViewModels;

namespace Ifm.SnapshotFinancialCaseSetup;

/// <summary>Frozen normal business definitions. Mutable runtime revisions are
/// obtained from their owning aggregates; these initial values are never
/// substituted for committed financial authority.</summary>
public sealed record FinancialCaseBaseline(PortfolioReadModel Portfolio,
    PortfolioFinancialPolicyReadModel Policy, FundMandateReadModel Fund,
    FundAllocationReadModel Allocation, FundRiskEnvelopeReadModel Envelope,
    FundTradeTemplateAssignmentReadModel[] Assignments, LedgerConfigurationRequest Ledger);

/// <summary>One explicitly accepted run's financial input. No capital, limits,
/// account, currency, date or operation identity has a product default.</summary>
public sealed record FinancialCaseSetupInput(int Version, string FrozenInputSha256,
    string BaselineSha256, FinancialCaseBaseline Baseline, DateOnly ValueDate,
    decimal InitialCapitalUsd, Guid OpeningOperationId, Guid OpeningSourceEventId, Guid QualificationOperationId)
{
 public FinancialCaseSetupSubject Subject {get;init;}=default!;
 public decimal MarginPerContractUsd {get;init;}
 public decimal VariationReservePerContractUsd {get;init;}
 public decimal FeePerSideUsd {get;init;}
 public FinancialCaseParameterInput[] ParameterVersions {get;init;}=[];
 public FinancialCaseCatalogPin[] CatalogPins {get;init;}=[];
 public TomasAI.IFM.Domain.Reference.Shared.ParameterSets.ParameterAssignmentScope? AssignmentScope {get;init;}
 public TomasAI.IFM.Domain.Reference.Shared.ParameterSets.ParameterVersionRef? AssignedRoot {get;init;}
}

public sealed record FinancialCaseCommittedOpening(int PortfolioId, int FundId, int BookId,
    long FinancialRevision, decimal CashUsd, string OperatingState, long OpeningJournalId,
    Guid ReconciliationId);

public sealed record FinancialCaseRiskLimits(decimal ProtectedReserveUsd, decimal MaximumRiskPerTradeUsd,
    decimal MaximumAggregateRiskUsd, decimal MaximumMarginUsd, decimal MaximumGrossNotionalUsd,
    decimal MaximumDrawdownUsd, int MaximumContracts, int MaximumOpenPositions);

public sealed record FinancialCaseChartIds(int Cash, int Equity, int Expense,
    int Asset, int UnrealizedPnl, int RealizedPnl);
