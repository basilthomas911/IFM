using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.Storage.PortfolioDb;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

public sealed class ReplayCapitalJournalAuditTests
{
    static FinancialChartJournalRow Opening(ReplayPortfolioFinancialInput input) => new(1, 1, 3,
        new(2026, 11, 4, 14, 0, 0, DateTimeKind.Utc), input.OpeningOperationId,
        new() { BookId = input.Baseline.Ledger.BookId, FundId = input.Baseline.Fund.FundId, Currency = "USD",
            TransactionKind = LedgerTransactionKind.OpeningBalance, Amount = input.InitialCapitalUsd,
            Source = new() { System = ReplayOpeningCapitalAuthority.SourceSystem, SourceEventId = input.OpeningSourceEventId,
                SourceContentHash = input.FrozenInputSha256 } }, input.InitialCapitalUsd, 0, 0);

    [Fact]
    public void Exactly_one_actual_grant_and_only_actual_fee_realized_cash_are_accepted()
    {
        var input = ReplayPortfolioFinancialBaselineTests.Input(); var opening = Opening(input);
        var pnl = opening with { JournalId = 2, FinancialRevision = 2, OperationId = Guid.NewGuid(), CashDeltaUsd = 10,
            Transaction = opening.Transaction with { TransactionKind = LedgerTransactionKind.RealizedPnl, Amount = 10 } };
        var fees = opening with { JournalId = 3, FinancialRevision = 3, OperationId = Guid.NewGuid(), CashDeltaUsd = -2,
            Transaction = opening.Transaction with { TransactionKind = LedgerTransactionKind.Commission, Amount = 2 } };
        var result = ReplayCapitalJournalAudit.Verify([opening, pnl, fees], input, input.InitialCapitalUsd + 8, true);
        Assert.True(result.Verified); Assert.Equal(1, result.CapitalJournalCount); Assert.Equal(3, result.JournalCount);
        Assert.Equal(input.InitialCapitalUsd, result.CapitalCashUsd);
    }

    [Fact]
    public void Extra_deposit_offset_by_withdrawal_cannot_pass_even_when_final_cash_matches()
    {
        var input = ReplayPortfolioFinancialBaselineTests.Input(); var opening = Opening(input);
        var deposit = opening with { JournalId = 2, OperationId = Guid.NewGuid(), CashDeltaUsd = 100,
            Transaction = opening.Transaction with { TransactionKind = LedgerTransactionKind.DepositConfirmed, Amount = 100 } };
        var withdrawal = opening with { JournalId = 3, OperationId = Guid.NewGuid(), CashDeltaUsd = -100,
            Transaction = opening.Transaction with { TransactionKind = LedgerTransactionKind.WithdrawalSettled, Amount = 100 } };
        var result = ReplayCapitalJournalAudit.Verify([opening, deposit, withdrawal], input, input.InitialCapitalUsd, true);
        Assert.False(result.Verified); Assert.Equal(2, result.CapitalJournalCount);
        Assert.Contains(result.Differences, error => error.Contains("exactly one"));
    }

    [Fact]
    public void Full_notional_roundtrip_or_foreign_grant_cannot_hide_behind_reconciled_ending_cash()
    {
        var input = ReplayPortfolioFinancialBaselineTests.Input(); var opening = Opening(input);
        var principal = opening with { JournalId = 2, CashDeltaUsd = -380000,
            Transaction = opening.Transaction with { TransactionKind = LedgerTransactionKind.TradeSettlement, Amount = -380000 } };
        var close = principal with { JournalId = 3, CashDeltaUsd = 380000,
            Transaction = principal.Transaction with { Amount = 380000 } };
        Assert.False(ReplayCapitalJournalAudit.Verify([opening, principal, close], input, input.InitialCapitalUsd, true).Verified);
        Assert.False(ReplayCapitalJournalAudit.Verify([opening with { OperationId = Guid.NewGuid() }], input, input.InitialCapitalUsd, true).Verified);
        Assert.False(ReplayCapitalJournalAudit.Verify([], input, input.InitialCapitalUsd, true).Verified);
    }

    [Fact]
    public async Task Unsupported_actual_history_query_never_becomes_successful_empty_mock_evidence()
    {
        var db = Substitute.For<IPortfolioDbReadContext>();
        db.ReadFinancialChartHistoryAsync(Arg.Any<FinancialChartHistoryRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IReadOnlyList<FinancialChartJournalRow>>(new NotSupportedException("History unavailable")));
        var input = ReplayPortfolioFinancialBaselineTests.Input();
        await Assert.ThrowsAsync<NotSupportedException>(() => ReplayCapitalJournalAudit.ReadAsync(db, input,
            new(2026, 11, 4, 15, 0, 0, DateTimeKind.Utc), input.InitialCapitalUsd, true, default));
    }
}
