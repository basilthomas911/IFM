


using TomasAI.IFM.Domain.Portfolio.Shared.Financial;


namespace TomasAI.IFM.Domain.Portfolio.Financial.Repository;

public interface IFinancialQueryStore
{
    /// <summary>Reads presentation values together without taking the business authority lock.</summary>
    Task<FinancialRead<FinancialObserverSnapshot>> ReadObserverSnapshotAsync(FinancialReadScope scope,
        GetFundPerformanceMetricsRequest request, CancellationToken token = default)
        => throw new NotSupportedException("Consistent financial observation is unavailable.");

    Task<FinancialRead<FinancialLedgerConfiguration>> ReadAsync(FinancialReadScope scope, GetFinancialLedgerConfigurationRequest request, CancellationToken token = default)
        => throw new NotSupportedException();
    Task<FinancialRead<FinancialPostingConfiguration>> ReadAsync(FinancialReadScope scope, GetFinancialPostingConfigurationRequest request, CancellationToken token = default)
        => throw new NotSupportedException();
    Task<FinancialRead<FundRiskAuthorizationEvidence>> ReadAsync(FinancialReadScope scope, GetFundRiskAuthorizationRequest request, CancellationToken token = default)
        => throw new NotSupportedException();
    Task<FinancialRead<FinancialAdmissionSnapshot>> ReadAsync(FinancialReadScope scope, GetFinancialAdmissionSnapshotRequest request, CancellationToken token = default);
    Task<FinancialRead<FinancialOperationOutcome>> ReadAsync(FinancialReadScope scope, GetPostingReceiptRequest request, CancellationToken token = default);
    Task<FinancialRead<FinancialJournal>> ReadAsync(FinancialReadScope scope, GetJournalRequest request, CancellationToken token = default);
    Task<FinancialRead<FinancialBalanceSnapshot>> ReadAsync(FinancialReadScope scope, GetAccountBalancesRequest request, CancellationToken token = default);
    Task<FinancialRead<FinancialTrialBalance>> ReadAsync(FinancialReadScope scope, GetTrialBalanceRequest request, CancellationToken token = default);
    Task<FinancialRead<FinancialReservationView>> ReadAsync(FinancialReadScope scope, GetCapacityReservationRequest request, CancellationToken token = default);
    Task<FinancialRead<FinancialCapacityUsage>> ReadAsync(FinancialReadScope scope, GetCapacityUsageRequest request, CancellationToken token = default);
    Task<FinancialRead<FundPerformanceMetrics>> ReadAsync(FinancialReadScope scope, GetFundPerformanceMetricsRequest request, CancellationToken token = default)
        => throw new NotSupportedException("Fund metrics queries are unavailable.");
    Task<FinancialRead<FinancialPage<FinancialTransactionRow>>> ReadAsync(FinancialReadScope scope, GetFundTransactionsPageRequest request, CancellationToken token = default);
    Task<FinancialRead<FinancialPage<FinancialReservationView>>> ReadAsync(FinancialReadScope scope, GetFundReservationsPageRequest request, CancellationToken token = default);
    Task<FinancialRead<FinancialReconciliationView>> ReadAsync(FinancialReadScope scope, GetReconciliationRequest request, CancellationToken token = default);
}
