using FluentAssertions;
using MessagePack;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Query.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;

namespace TomasAI.IFM.Domain.Portfolio.UnitTests;

public class FundPerformanceMetricsTests
{
    [Fact]
    public void Query_round_trips_scope_dates_and_correlation()
    {
        var query = new GetFundPerformanceMetricsQuery { Parameters=new(Day.AddDays(-5),Day),
            EntityId=new(1), Scope=new() { PortfolioId=1,FundId=2 }, CorrelationId=Guid.NewGuid(),
            RequestedAtUtc=new(2026,10,23,12,0,0,DateTimeKind.Utc) };
        MessagePackSerializer.Deserialize<GetFundPerformanceMetricsQuery>(MessagePackSerializer.Serialize(query)).Should().BeEquivalentTo(query);
    }
    static readonly DateOnly Day = new(2026, 10, 23);
    static FinancialTransactionRow Row(int ordinal, LedgerTransactionKind kind, decimal amount, int day = 0) =>
        new(ordinal, Guid.NewGuid(), ordinal, ordinal, new() { TransactionKind = kind, Amount = amount, AccountingDate = Day.AddDays(day) }, null);

    [Fact]
    public void Preserves_posting_basis_and_includes_cash_movements_in_drawdown()
    {
        var result = FundPerformanceMetricsCalculator.Calculate([
            Row(1, LedgerTransactionKind.OpeningBalance, 1000),
            Row(2, LedgerTransactionKind.RealizedPnl, 200),
            Row(3, LedgerTransactionKind.RealizedPnl, -100),
            Row(4, LedgerTransactionKind.Commission, 10),
            Row(5, LedgerTransactionKind.WithdrawalSettled, 100)], new(Day, Day));
        result.WinRate.Should().Be(.5m); result.LossRate.Should().Be(.5m);
        result.AverageProfit.Should().Be(200); result.AverageLoss.Should().Be(100);
        result.WinLossRatio.Should().Be(2); result.PnlAmount.Should().Be(100); result.PnlPercent.Should().Be(.1m);
        result.TradeCommission.Should().Be(10); result.MaximumDrawdownAmount.Should().Be(210);
        result.MaximumDrawdownPercent.Should().Be(.175m);
        // Returns .2 and -.1: sample standard deviation sqrt(.045), mean .05.
        ((double)result.ActualSharpeRatio).Should().BeApproximately(Math.Sqrt(14), 1e-10);
        result.CalculationBasis.Should().Contain("not daily returns").And.Contain("no cash-flow adjustment");
    }

    [Fact]
    public void Filters_inclusive_accounting_range_and_orders_by_revision()
    {
        var result = FundPerformanceMetricsCalculator.Calculate([
            Row(3, LedgerTransactionKind.RealizedPnl, -50),
            Row(1, LedgerTransactionKind.OpeningBalance, 1000),
            Row(2, LedgerTransactionKind.RealizedPnl, 100),
            Row(4, LedgerTransactionKind.RealizedPnl, 999, 1)], new(Day, Day));
        result.PnlAmount.Should().Be(50); result.MaximumDrawdownAmount.Should().Be(50);
    }

    [Fact]
    public void Empty_and_zero_capital_results_preserve_unavailable_drawdown()
    {
        var empty = FundPerformanceMetricsCalculator.Calculate([], new(Day, Day));
        empty.HasHistory.Should().BeFalse(); empty.MaximumDrawdownPercent.Should().BeNull();
        var loss = FundPerformanceMetricsCalculator.Calculate([Row(1, LedgerTransactionKind.RealizedPnl, -10)], new(Day, Day));
        loss.PnlPercent.Should().Be(0); loss.ActualSharpeRatio.Should().Be(0);
        loss.MaximumDrawdownPercent.Should().BeNull(); loss.MaximumDrawdownAmount.Should().Be(10);
        MessagePackSerializer.Deserialize<FundPerformanceMetrics>(MessagePackSerializer.Serialize(loss)).Should().Be(loss);
    }

    static FinancialTransactionRow Journal(int id, LedgerTransactionKind kind, decimal amount, int day = 0, long? related = null)
        => Row(id, kind, amount, day) with { JournalId = id, Transaction = Row(id, kind, amount, day).Transaction with { RelatedJournalId = related } };

    [Fact]
    public void Quarantined_futures_are_removed_from_every_metric_even_when_reversed_in_a_later_period()
    {
        FinancialTransactionRow[] baseline = [Journal(1, LedgerTransactionKind.DepositConfirmed, 1000),
            Journal(2, LedgerTransactionKind.RealizedPnl, -275), Journal(3, LedgerTransactionKind.Commission, 35.10m)];
        var rows = baseline.ToList(); var totals = baseline.ToDictionary(x => x.JournalId!.Value, x => Math.Abs(x.Transaction.Amount));
        var id = 4;
        foreach (var profit in new[] { 896.50m, 771m, 778.50m, 780.50m })
        {
            var pnl = id++; var fee = id++;
            rows.Add(Journal(pnl, LedgerTransactionKind.RealizedPnl, profit)); totals[pnl] = profit;
            rows.Add(Journal(fee, LedgerTransactionKind.Commission, 2.60m)); totals[fee] = 2.60m;
        }
        foreach (var original in rows.Skip(3).ToArray())
        {
            rows.Add(Journal(id, LedgerTransactionKind.Reversal, totals[original.JournalId!.Value], 30, original.JournalId));
            totals[id++] = totals[original.JournalId.Value];
        }
        var result = FundPerformanceMetricsCalculator.Calculate(rows, new(Day, Day), totals);
        result.Should().Be(FundPerformanceMetricsCalculator.Calculate(baseline, new(Day, Day)));
        result.PnlAmount.Should().Be(-275); result.TradeCommission.Should().Be(35.10m);
        result.WinRate.Should().Be(0); result.LossRate.Should().Be(1); result.MaximumDrawdownAmount.Should().Be(310.10m);
        rows[3].Transaction.Amount.Should().Be(896.50m);
    }

    [Fact]
    public void Partial_reversals_use_journal_magnitude_including_valuation_clearing_lines()
    {
        FinancialTransactionRow[] rows = [Journal(1, LedgerTransactionKind.DepositConfirmed, 1000),
            Journal(2, LedgerTransactionKind.RealizedPnl, -100), Journal(3, LedgerTransactionKind.Commission, 4),
            Journal(4, LedgerTransactionKind.Reversal, 150, 1, 2), Journal(5, LedgerTransactionKind.Reversal, 1, 1, 3),
            Journal(6, LedgerTransactionKind.Reversal, 200, 1, 1)];
        var result = FundPerformanceMetricsCalculator.Calculate(rows, new(Day, Day),
            new Dictionary<long, decimal> { [1]=1000,[2]=300,[3]=4,[4]=150,[5]=1,[6]=200 });
        result.PnlAmount.Should().Be(-50); result.TradeCommission.Should().Be(3); result.AverageLoss.Should().Be(50);
        result.PnlPercent.Should().Be(-.0625m); result.MaximumDrawdownAmount.Should().Be(53);
    }

    [Theory]
    [InlineData(40)] [InlineData(100)]
    public void Reversing_a_reversal_restores_only_the_original_posting(decimal restored)
    {
        FinancialTransactionRow[] rows = [Journal(4, LedgerTransactionKind.Reversal, restored, 2, 3),
            Journal(2, LedgerTransactionKind.RealizedPnl, 100), Journal(1, LedgerTransactionKind.DepositConfirmed, 1000),
            Journal(3, LedgerTransactionKind.Reversal, 100, 1, 2)];
        var result = FundPerformanceMetricsCalculator.Calculate(rows, new(Day, Day),
            new Dictionary<long, decimal> { [1]=1000,[2]=100,[3]=100,[4]=restored });
        result.PnlAmount.Should().Be(restored); result.AverageProfit.Should().Be(restored); result.WinRate.Should().Be(1);
        FundPerformanceMetricsCalculator.Calculate(rows, new(Day.AddDays(2), Day.AddDays(2)),
            new Dictionary<long, decimal> { [1]=1000,[2]=100,[3]=100,[4]=restored }).HasHistory.Should().BeFalse();
    }

    [Fact]
    public void Linked_price_corrections_are_additive_postings_and_are_not_treated_as_reversals()
    {
        var result = FundPerformanceMetricsCalculator.Calculate([Journal(1, LedgerTransactionKind.RealizedPnl, 100),
            Journal(2, LedgerTransactionKind.RealizedPnl, -25, 0, 1)], new(Day, Day));
        result.PnlAmount.Should().Be(75); result.WinRate.Should().Be(.5m); result.AverageLoss.Should().Be(25);
    }

    [Theory]
    [InlineData("missing")] [InlineData("over")] [InlineData("forward")]
    public void Unqualified_reversal_links_cannot_silently_produce_metrics(string invalid)
    {
        var rows = new[] { Journal(1, LedgerTransactionKind.RealizedPnl, 100),
            Journal(2, LedgerTransactionKind.Reversal, invalid == "over" ? 101 : 100, 1, invalid == "missing" ? 99 : invalid == "forward" ? 2 : 1) };
        FluentActions.Invoking(() => FundPerformanceMetricsCalculator.Calculate(rows, new(Day, Day),
            new Dictionary<long, decimal> { [1]=100,[2]=rows[1].Transaction.Amount })).Should().Throw<InvalidDataException>();
    }

}
