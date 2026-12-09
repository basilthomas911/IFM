using NSubstitute;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.Storage.PortfolioDb;
using TomasAI.IFM.Application.Storage.TradeDb;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

public sealed class ReplayFinancialReconciliationTests
{
    sealed class CountingStore : IEmulatorLedgerStore
    {
        readonly InMemoryEmulatorLedgerStore inner = new();
        internal int Writes;
        public EmulatorLedgerCheckpoint? Load() => inner.Load();
        public void Save(EmulatorLedgerCheckpoint value) { inner.Save(value); Writes++; }
    }

    [Fact]
    public async Task FinalReadOnlyCaptureWorksAfterAdmissionIsFencedAndNeverConvertsACashMismatchIntoSuccess()
    {
        var input = ReplayPortfolioFinancialBaselineTests.Input();
        var clock = new ReplayTimeProvider(new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero), new(Guid.NewGuid(), 1));
        var barrier = new ReplayCausalBarrier(clock.Identity); var brokerClock = new BacktestingEmulatorClock(clock);
        var store = new CountingStore();
        var engine = new EmulatorLedger(brokerClock.CreateScenario(input.Baseline.Ledger.Book!.ExecutionAccountReference,
            50_000, 1, TimeSpan.FromSeconds(2), futuresCashPolicy:EmulatorFuturesCashPolicies.IntradayEsVariationMargin,
            intradayFuturesMarginPerContractUsd:25000), brokerClock, store);
        engine.CommitBacktestingAccountRefresh(brokerClock);
        var queries = Substitute.For<IFinancialQueryStore>(); var portfolio = Substitute.For<IPortfolioDbReadContext>();
        var trades = Substitute.For<ITradeDbReadContext>();
        var at = clock.GetUtcNow().UtcDateTime;
        FinancialRead<T> Found<T>(T value) where T : class => new(FinancialReadStatus.Found, value, 1, at);
        var balances = new FinancialBalanceSnapshot(input.Baseline.Ledger.BookId, "Active",
            [new(301, 701, "USD", 50_000, 0, 50_000)], 0, 50_000, true);
        queries.ReadAsync(Arg.Any<FinancialReadScope>(), Arg.Any<GetAccountBalancesRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(Found(balances)));
        queries.ReadAsync(Arg.Any<FinancialReadScope>(), Arg.Any<GetTrialBalanceRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Found(new FinancialTrialBalance([], 50_000, 50_000, true))));
        queries.ReadAsync(Arg.Any<FinancialReadScope>(), Arg.Any<GetCapacityUsageRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Found(new FinancialCapacityUsage([]))));
        queries.ReadAsync(Arg.Any<FinancialReadScope>(), Arg.Any<GetFundPerformanceMetricsRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Found(new FundPerformanceMetrics { PnlAmount = 0, TradeCommission = 0 })));
        portfolio.ReadOperationAsync<LedgerPostingCompletedEvent>(input.Baseline.Portfolio.PortfolioId, input.OpeningOperationId,
            Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<LedgerPostingCompletedEvent?>(new()
            { Receipt = new() { JournalId = 1, Source = new() { System = ReplayOpeningCapitalAuthority.SourceSystem,
                SourceEventId = input.OpeningSourceEventId, SourceContentHash = input.FrozenInputSha256 } },
                ProjectionFacts = new() { Items = [new() { Request = new() { Amount = input.InitialCapitalUsd } }] } }));
        FinancialChartJournalRow[] journalRows = [new(1, 1, 1, at, input.OpeningOperationId,
            new() { BookId = input.Baseline.Ledger.BookId, FundId = input.Baseline.Fund.FundId, Currency = "USD",
                TransactionKind = LedgerTransactionKind.OpeningBalance, Amount = input.InitialCapitalUsd,
                Source = new() { System = ReplayOpeningCapitalAuthority.SourceSystem, SourceEventId = input.OpeningSourceEventId,
                    SourceContentHash = input.FrozenInputSha256 } }, input.InitialCapitalUsd, 0, 0)];
        portfolio.ReadFinancialChartHistoryAsync(Arg.Any<FinancialChartHistoryRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<IReadOnlyList<FinancialChartJournalRow>>(journalRows));
        portfolio.GetOrdersAsync(101, 701, Arg.Any<DateOnly>(), Arg.Any<DateTime>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<TomasAI.IFM.Domain.Portfolio.Shared.ViewModels.FundOrderProjectionReadModel>>([]));
        trades.GetOpenPositionsForEndOfDayAsync(Arg.Any<StrategyPositionId?>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Array.Empty<StrategyPositionSnapshot>()));
        barrier.Fence(); var writes = store.Writes; var hash = engine.LedgerHash;
        var reconciliation = new ReplayFinancialReconciliation(queries, portfolio, trades, engine, store, clock);
        var actual = await reconciliation.CaptureAndReconcileAsync(input, true, default);
        Assert.True(actual.Reconciled, string.Join(";", actual.Differences));
        Assert.Equal(0, actual.BrokerFills); Assert.Equal(0, actual.GrossPnlUsd); Assert.Equal(0, actual.NetPnlUsd);
        Assert.Equal(writes, store.Writes); Assert.Equal(hash, engine.LedgerHash); Assert.Null(clock.ReplayFrameId);
        balances = balances with { Accounts = [new(301, 701, "USD", 49_000, 0, 49_000)] };
        var mismatch = await reconciliation.CaptureAndReconcileAsync(input, true, default);
        Assert.False(mismatch.Reconciled); Assert.Contains(mismatch.Differences, reason => reason.Contains("cash differ", StringComparison.Ordinal));
        Assert.Equal(writes, store.Writes); Assert.Equal(hash, engine.LedgerHash);
        balances = balances with { Accounts = [new(301, 701, "USD", 50_000, 0, 50_000)] };
        var openingJournal = journalRows[0];
        journalRows = [openingJournal,
            openingJournal with { JournalId = 2, OperationId = Guid.NewGuid(), CashDeltaUsd = 100,
                Transaction = openingJournal.Transaction with { TransactionKind = LedgerTransactionKind.DepositConfirmed, Amount = 100 } },
            openingJournal with { JournalId = 3, OperationId = Guid.NewGuid(), CashDeltaUsd = -100,
                Transaction = openingJournal.Transaction with { TransactionKind = LedgerTransactionKind.WithdrawalSettled, Amount = 100 } }];
        var hiddenCapital = await reconciliation.CaptureAndReconcileAsync(input, true, default);
        Assert.False(hiddenCapital.Reconciled);
        Assert.Equal(2, hiddenCapital.CapitalAudit!.CapitalJournalCount);
        journalRows = [];
        var noHistory = await reconciliation.CaptureAndReconcileAsync(input, true, default);
        Assert.False(noHistory.Reconciled);
        Assert.Contains(noHistory.Differences, reason => reason.Contains("exactly one"));
        Assert.Equal(writes, store.Writes); Assert.Equal(hash, engine.LedgerHash);
        // Controlled unfilled actual emulator order. Its 25k margin must match
        // Margin capacity, while 26001 cash funding includes distinct fee/buffer.
        journalRows=[openingJournal];
        var placed=engine.Place(new FrameworkOrderRequest(input.Baseline.Ledger.Book!.ExecutionAccountReference,
            "controlled-working-funding",Guid.NewGuid(),Guid.NewGuid(),FrameworkOrderShape.FuturesOutright,false,
            [new(Guid.NewGuid(),"ES20261218",1,null,null,null,50)],6000,6000,6000,.25m,at.AddHours(1),"controlled approval","controlled reference",1000,1000));
        Assert.Equal(FrameworkDispatchOutcome.AcceptedForDispatch,placed.Outcome);
        CapacityUsed[] usage=[new(CapacityScopeKind.Fund,"controlled-fund",CapacityMeasure.GrossContracts,CapacityUnit.Contracts,0,1,0),
            new(CapacityScopeKind.Fund,"controlled-fund",CapacityMeasure.Margin,CapacityUnit.Usd,0,25000,0),
            new(CapacityScopeKind.Fund,"controlled-fund",CapacityMeasure.SettlementCash,CapacityUnit.Usd,0,26001,0)];
        queries.ReadAsync(Arg.Any<FinancialReadScope>(),Arg.Any<GetCapacityUsageRequest>(),Arg.Any<CancellationToken>())
            .Returns(_=>Task.FromResult(Found(new FinancialCapacityUsage(usage))));
        var funded=await reconciliation.CaptureAndReconcileAsync(input,false,default,expectedMarginPerContractUsd:25000,expectedCommissionPerContractSideUsd:1);
        Assert.True(funded.Reconciled,string.Join(";",funded.Differences));
        Assert.Equal(26001,funded.CashFundingReservedUsd);Assert.Equal(25000,funded.FinancialMarginReservedUsd);Assert.Equal(1001,funded.FundingAboveMarginUsd);
        usage[1]=usage[1] with{Working=5013.5m};
        var conflated=await reconciliation.CaptureAndReconcileAsync(input,false,default,expectedMarginPerContractUsd:25000,expectedCommissionPerContractSideUsd:1);
        Assert.False(conflated.Reconciled);Assert.Contains(conflated.Differences,reason=>reason.Contains("working margin",StringComparison.Ordinal));
    }
}
