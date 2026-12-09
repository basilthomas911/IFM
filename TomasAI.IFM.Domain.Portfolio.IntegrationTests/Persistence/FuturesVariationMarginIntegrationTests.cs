using FluentAssertions;
using NSubstitute;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Command;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Shared.EventModelActor;
using static TomasAI.IFM.Domain.Portfolio.IntegrationTests.Persistence.GeneralLedgerPostingIntegrationTests;

namespace TomasAI.IFM.Domain.Portfolio.IntegrationTests.Persistence;

/// <summary>Controlled source/execution/store integration, not a historical
/// strategy signal or the full automatic actor/workflow acceptance gate.</summary>
[Collection("PortfolioFinancialDatabase")]
[Trait("Infrastructure", "SelfContained"), Trait("Category", "PortfolioFinancial")]
public sealed class FuturesVariationMarginIntegrationTests : IClassFixture<BacktestingFinancialStoreFixture>
{
    sealed class HistoricalClock : IBacktestingEmulatorClock
    {
        public DateTime UtcNow { get; set; } = new(2026, 11, 4, 14, 30, 0, DateTimeKind.Utc);
        public Guid RunId { get; } = Guid.NewGuid();
        public long RunGeneration => 1;
        public string IsolationScope => $"backtesting/{RunId:N}/1";
    }
    sealed class BusinessTime(HistoricalClock clock) : TimeProvider
    { public override DateTimeOffset GetUtcNow() => new(clock.UtcNow); }

    [Theory]
    [InlineData(1, 7400.25, 7401.25, 48, 0)]
    [InlineData(-1, 7401.25, 7400.25, 48, 0)]
    [InlineData(1, 7400.25, 7390.25, -502, 0)]
    [InlineData(1, 7400.25, 7401.25, 23, 1)]
    [InlineData(-1, 7401.25, 7400.25, 23, 1)]
    [InlineData(1, 7400.25, 7390.25, -527, 1)]
    public async Task Actual_futures_fills_move_only_fees_then_realized_cash_and_reconcile_with_postgres(
        int direction, decimal entryPrice, decimal exitPrice, decimal expectedNet, int slippageTicks)
    {
        var clock = new HistoricalClock(); var time = new BusinessTime(clock);
        var scenario = new EmulatorScenario("CONTROLLED-BACKTEST", "USD", 50_000, 1, TimeSpan.FromSeconds(2),
            IsolationScope: clock.IsolationScope, RequirePublishedMarketQuotes: true,
            FuturesCashPolicy: EmulatorFuturesCashPolicies.IntradayEsVariationMargin, IntradayFuturesMarginPerContractUsd: 25_000,
            ReplaySlippageTicks: slippageTicks);
        var checkpointStore = new InMemoryEmulatorLedgerStore(); var engine = new EmulatorLedger(scenario, clock, checkpointStore);
        var openingRequest = BrokerOrder("controlled-open", direction, entryPrice, false);
        engine.Place(openingRequest).Outcome.Should().Be(FrameworkDispatchOutcome.AcceptedForDispatch);
        engine.PublishQuote(Quote(entryPrice, direction, 1)).Should().Be(1);
        engine.Snapshot().CashBalance.Should().Be(49_999);
        engine.Snapshot().AvailableFunds.Should().Be(24_999);
        engine.Snapshot().NewRiskAllowed.Should().BeTrue();
        engine.Snapshot().Positions.Single().AveragePrice.Should().Be(entryPrice + direction * slippageTicks * .25m);
        // Exact restart retains cash semantics, basis and the position margin.
        engine = new EmulatorLedger(scenario, clock, checkpointStore);
        engine.Snapshot().AvailableFunds.Should().Be(24_999);
        FluentActions.Invoking(() => new EmulatorLedger(scenario with { FuturesCashPolicy = EmulatorFuturesCashPolicies.LegacyPrincipal,
            IntradayFuturesMarginPerContractUsd = null }, clock, checkpointStore)).Should().Throw<InvalidDataException>();
        clock.UtcNow = clock.UtcNow.AddSeconds(1);
        var closingRequest = BrokerOrder("controlled-close", -direction, exitPrice, true);
        engine.Place(closingRequest).Outcome.Should().Be(FrameworkDispatchOutcome.AcceptedForDispatch);
        engine.PublishQuote(Quote(exitPrice, -direction, 2)).Should().Be(1);
        engine.Snapshot().Positions.Should().BeEmpty();
        engine.Snapshot().CashBalance.Should().Be(50_000 + expectedNet);
        engine.Snapshot().AvailableFunds.Should().Be(engine.Snapshot().CashBalance);

        var (book, rules) = await LedgerAccountingIntegrationTests.Book(value => value with { Environment = "Emulator", MigrationQualified = false,
            Funds = value.Funds.Select(fund => fund with { CanSpend = false }).ToArray() });
        var movementRules = rules.Values.Where(rule => rule.Kind is LedgerTransactionKind.TradeSettlement or LedgerTransactionKind.Commission or LedgerTransactionKind.RealizedPnl)
            .Select(rule => rule with { Version = 2, RequiresConfirmedMovement = true, ContentHash = "" })
            .Select(rule => rule with { ContentHash = FinancialCanonicalHash.Compute(rule) }).ToArray();
        var configure = LedgerConfigurationIntegrationTests.Command(book, 2, new() { Action = LedgerConfigurationAction.AddPostingRuleVersion,
            BookId = book.BookId, ExpectedVersion = 1, Rules = movementRules, PeriodStart = new(2020, 1, 1), Reason = "Controlled explicit futures cash rules" });
        await new LedgerConfigurationStore(Transactions()).ConfigureAsync(configure, receipt => configure.Complete(receipt), FinancialCanonicalHash.Compute);
        foreach (var rule in movementRules) rules[rule.Kind] = rule;
        var template = Request(book, LedgerTransactionKind.DepositConfirmed, 50_000, 3);
        var openingRule = rules[LedgerTransactionKind.OpeningBalance];
        var capital = template with { Body = template.Body with { TransactionKind = LedgerTransactionKind.OpeningBalance,
            PostingRule = new() { RuleId = openingRule.RuleId, Version = openingRule.Version, ContentHash = openingRule.ContentHash },
            Source = template.Body.Source with { System = "BacktestingOpeningCapital" } } };
        capital = capital with { InputSha256 = FinancialCanonicalHash.Request(capital) };
        var grant = Substitute.For<IBacktestingOpeningCapitalAuthority>();
        grant.Allows(capital, Arg.Any<FinancialBookConfiguration>(), capital.Body).Returns(true);
        await new GeneralLedgerStore(Transactions(), backtestingOpening: grant, timeProvider: time).PostAsync(capital,
            [new(Random.Shared.NextInt64(100000, long.MaxValue), Random.Shared.NextInt64(100000, long.MaxValue), capital.Body)],
            (body, rule, prior, original, remaining) => LedgerPostingModel.Calculate(body, rule, prior, original, remaining, true), receipt => capital.Complete(receipt));
        var originalFill = Fill(openingRequest); var closedFill = Fill(closingRequest);
        var configuration = new FinancialPostingConfiguration(book.BookId, book.Funds[0].FundId, new(), rules.Values.ToArray(), true, new(2026, 11, 4));
        var openOrder = TradeOrder(openingRequest, TradeOrderPositionType.Opening);
        var closeOrder = TradeOrder(closingRequest, TradeOrderPositionType.Closing);
        var openBatch = BrokerExecutionAccountingModel.Create(new(configuration, openOrder, [originalFill], "controlled original fill", clock.UtcNow,
            IntradayFuturesVariationMargin: true));
        openBatch.Items.Should().OnlyContain(item => item.TransactionKind == LedgerTransactionKind.Commission);
        await PostBatch(openBatch, 4);
        var balances = await Balance(); balances.Accounts.Single(value => value.AccountId == 101).Balance.Should().Be(49_999);
        var closeBatch = BrokerExecutionAccountingModel.Create(new(configuration, closeOrder, [closedFill], "controlled closing fill", clock.UtcNow,
            new Dictionary<Guid, decimal> { [closedFill.TradeLegId] = originalFill.Price * originalFill.SignedQuantity * 50 }, true));
        closeBatch.Items.Should().NotContain(item => item.TransactionKind == LedgerTransactionKind.TradeSettlement);
        closeBatch.Items.Single(item => item.TransactionKind == LedgerTransactionKind.RealizedPnl).Amount.Should().Be(expectedNet + 2);
        var closingCommand = await PostBatch(closeBatch, 5);
        balances = await Balance();
        balances.Accounts.Single(value => value.AccountId == 101).Balance.Should().Be(engine.Snapshot().CashBalance);
        var originalCash = engine.Snapshot().CashBalance;
        await new GeneralLedgerStore(Transactions(), timeProvider: time).PostAsync(closingCommand,
            closingCommand.Body.Items.Select(item => new PreparedLedgerPosting(Random.Shared.NextInt64(100000, long.MaxValue), Random.Shared.NextInt64(100000, long.MaxValue), item)).ToArray(),
            (body, rule, prior, original, remaining) => LedgerPostingModel.Calculate(body, rule, prior, original, remaining), receipt => closingCommand.Complete(receipt));
        (await Balance()).Accounts.Single(value => value.AccountId == 101).Balance.Should().Be(originalCash);
        var trial = await new FinancialQueryStore(Transactions()).ReadAsync(new() { PortfolioId = book.PortfolioId,
            Access = new("controlled financial verification", ["PortfolioAdministrator"]) }, new GetTrialBalanceRequest());
        trial.Value!.Balanced.Should().BeTrue();

        var chartSettings = new TomasAI.IFM.Shared.Storage.DbConnectionSettings().Add(
            TomasAI.IFM.Application.Storage.PortfolioDb.PortfolioDbContext.PortfolioDbConnection,
            Environment.GetEnvironmentVariable("IFM_POSTGRES_EVENTSOURCE_TEST_CONNECTION")!, "System.Data.Postgres");
        var chartDb = new TomasAI.IFM.Application.Storage.PortfolioDb.PortfolioDbContext(chartSettings,
            Substitute.For<Microsoft.Extensions.Logging.ILogger<TomasAI.IFM.Framework.Storage.DbProvider>>(), Transactions());
        var chartRequest = new FinancialChartHistoryRequest(book.PortfolioId, book.BookId, book.Funds[0].FundId,
            101, 106, 103, clock.UtcNow);
        var history = await chartDb.ReadFinancialChartHistoryAsync(chartRequest);
        history.Should().NotBeEmpty();
        history.Sum(row => row.CashDeltaUsd).Should().Be(engine.Snapshot().CashBalance);
        history.Sum(row => row.RealizedPnlDeltaUsd).Should().Be(expectedNet + 2);
        history.Sum(row => row.CommissionDeltaUsd).Should().Be(2);
        history.Should().OnlyContain(row => row.CommittedAtUtc <= clock.UtcNow && row.Transaction.FundId == book.Funds[0].FundId);
        (await chartDb.ReadFinancialChartHistoryAsync(chartRequest with { CutoffUtc = clock.UtcNow.AddTicks(-1) })).Should().BeEmpty();
        var firstPage = await chartDb.ReadFinancialChartHistoryAsync(chartRequest with { PageSize = 1 });
        var rest = await chartDb.ReadFinancialChartHistoryAsync(chartRequest with { AfterRevision = firstPage[0].FinancialRevision,
            AfterJournalId = firstPage[0].JournalId, SnapshotRevision = firstPage[0].SnapshotRevision });
        firstPage.Concat(rest).Select(row => row.JournalId).Should().Equal(history.Select(row => row.JournalId));

        FrameworkOrderRequest BrokerOrder(string id, int quantity, decimal price, bool closing) => new("CONTROLLED-BACKTEST", id,
            Guid.NewGuid(), Guid.NewGuid(), FrameworkOrderShape.FuturesOutright, closing,
            [new(Guid.NewGuid(), "ES20261218", quantity, null, null, null, 50)],
            quantity * price + slippageTicks * .25m, quantity * price + slippageTicks * .25m, quantity * price + slippageTicks * .25m, .25m,
            clock.UtcNow.AddHours(1), "controlled explicit approval", "controlled exact ES reference", 25_000, 1_000);
        EmulatorQuote Quote(decimal price, int quantity, long sequence) => new("ES20261218", quantity > 0 ? price - .25m : price,
            quantity > 0 ? price : price + .25m, 1, 1, clock.UtcNow, 1, sequence,
            clock.IsolationScope + "/Databento/GLBX.MDP3/1/10252/controlled-integration-fixture");
        ExecutionFillEvidence Fill(FrameworkOrderRequest request)
        {
            var fact = engine.Reconcile(request.BrokerOrderId).Single(value => value.Kind == FrameworkObservationKind.Execution);
            return new() { ExecutionFillId = fact.ObservationId, ExecutionAttemptId = request.OperationId,
                ComponentId = fact.ComponentId, TradeLegId = fact.LegId, ContractId = fact.ContractId,
                SignedQuantity = fact.SignedQuantity, Price = fact.Price, Commission = 1, FilledAtUtc = fact.OccurredAtUtc,
                ExternalExecutionId = fact.ExternalExecutionId };
        }
        TradeOrderDefinition TradeOrder(FrameworkOrderRequest request, TradeOrderPositionType type) => new() { Id = new(book.PortfolioId, book.Funds[0].FundId, Random.Shared.Next(10000, int.MaxValue)),
            BrokerEnvironment = BrokerEnvironment.Emulator, PositionType = type, ValueDate = new(2026, 11, 4),
            Components = [new() { ComponentId = request.ComponentId, ReservedTradeId = Random.Shared.Next(10000, int.MaxValue), StrategyKind = TradeStrategyKind.FuturesOutright,
                Legs = [new() { TradeLegId = request.Legs[0].LegId, ContractId = "ES20261218", AssetFamily = TradeAssetFamily.Futures,
                    SignedQuantity = request.Legs[0].SignedQuantity, CashMultiplier = 50 }] }] };
        async Task<PostFundTransactionsCommand> PostBatch(LedgerPostingBatchRequest batch, long revision)
        {
            var operation = Guid.NewGuid();
            var command = new PostFundTransactionsCommand { CommandId = operation, OperationId = operation, PortfolioId = book.PortfolioId, EntityId = new(book.PortfolioId),
                Subject = new(ActorType.Command, PostFundTransactionsCommand.Actor, PostFundTransactionsCommand.Verb, book.PortfolioId.ToString()),
                CorrelationId = operation, CausationId = operation, RequestedAtUtc = clock.UtcNow, ExpiresAtUtc = clock.UtcNow.AddHours(1),
                ExpectedFinancialRevision = revision, Access = new("controlled filled futures integration", ["PortfolioAdministrator"]), Body = batch };
            command = command with { InputSha256 = FinancialCanonicalHash.Request(command) };
            await new GeneralLedgerStore(Transactions(), timeProvider: time).PostAsync(command,
                batch.Items.Select(item => new PreparedLedgerPosting(Random.Shared.NextInt64(100000, long.MaxValue), Random.Shared.NextInt64(100000, long.MaxValue), item)).ToArray(),
                (body, rule, prior, original, remaining) => LedgerPostingModel.Calculate(body, rule, prior, original, remaining), receipt => command.Complete(receipt));
            return command;
        }
        async Task<FinancialBalanceSnapshot> Balance() => (await new FinancialQueryStore(Transactions()).ReadAsync(new()
        { PortfolioId = book.PortfolioId, FundId = book.Funds[0].FundId, Access = new("controlled verification", ["PortfolioAdministrator"]) }, new GetAccountBalancesRequest())).Value!;
    }
}
