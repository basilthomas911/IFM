using FluentAssertions;
using NSubstitute;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Command;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using static TomasAI.IFM.Domain.Portfolio.IntegrationTests.Persistence.GeneralLedgerPostingIntegrationTests;

namespace TomasAI.IFM.Domain.Portfolio.IntegrationTests.Persistence;

[Collection("PortfolioFinancialDatabase"), Trait("Category", "PortfolioFinancial"), Trait("Gate", "PF-FIN-06")]
[Trait("Infrastructure", "SelfContained")]
public sealed class DevelopmentOpeningCapitalIntegrationTests : IClassFixture<BacktestingFinancialStoreFixture>
{
    [Fact]
    public async Task Posting_choices_expose_development_capital_only_from_the_trusted_host_policy_and_unqualified_book()
    {
        var (book, _) = await LedgerAccountingIntegrationTests.Book(b => b with { Environment = "Emulator", MigrationQualified = false });
        var scope = new FinancialReadScope { PortfolioId = book.PortfolioId, FundId = book.Funds[0].FundId, Access = new("test", ["PortfolioAdministrator"]) };
        var request = new GetFinancialPostingConfigurationRequest(new(2026, 9, 8));
        (await new FinancialQueryStore(Transactions()).ReadAsync(scope, request)).Value!.AllowDevelopmentOpeningCapital.Should().BeFalse();
        (await new FinancialQueryStore(Transactions(), new(true)).ReadAsync(scope, request)).Value!.AllowDevelopmentOpeningCapital.Should().BeTrue();
        var (qualified, _) = await LedgerAccountingIntegrationTests.Book(b => b with { Environment = "Emulator" });
        (await new FinancialQueryStore(Transactions(), new(true)).ReadAsync(scope with { PortfolioId = qualified.PortfolioId, FundId = qualified.Funds[0].FundId }, request))
            .Value!.AllowDevelopmentOpeningCapital.Should().BeFalse();
    }
    [Theory]
    [InlineData(null, "Emulator", false, "DevelopmentOpeningCapital")]
    [InlineData(false, "Emulator", false, "DevelopmentOpeningCapital")]
    [InlineData(true, "Live", false, "DevelopmentOpeningCapital")]
    [InlineData(true, "Development", false, "DevelopmentOpeningCapital")]
    [InlineData(true, "Emulator", true, "DevelopmentOpeningCapital")]
    [InlineData(true, "Emulator", false, "BankDeposit")]
    [InlineData(null, "Emulator", false, "BacktestingOpeningCapital")]
    [InlineData(true, "Emulator", false, "BacktestingOpeningCapital")]
    public async Task Disallowed_opening_capital_commits_no_money_receipt_source_or_event(
        bool? developmentHost, string bookEnvironment, bool qualified, string sourceSystem)
    {
        var (book, rules) = await LedgerAccountingIntegrationTests.Book(b => b with
        { Environment = bookEnvironment, MigrationQualified = qualified });
        var command = Opening(book, rules, sourceSystem);
        var policy = developmentHost is { } enabled ? new FinancialDevelopmentPolicy(enabled) : null;

        var failure = await FluentActions.Awaiting(() => PostOpening(command, policy)).Should().ThrowAsync<FinancialOperationException>();
        failure.Which.Code.Should().Be(FinancialReasons.AuthorityDenied);
        await AssertBook(book, expectedCash: 0, expectedRevision: 2);
        (await new PortfolioFinancialStore(Transactions()).ReadOperationAsync<LedgerPostingCompletedEvent>(book.PortfolioId, command.OperationId))
            .Should().BeNull();
        var counts = await Transactions().ExecuteAsync(async (db, ct) =>
        {
            var postings = await db.ScalarAsync("SELECT count(*) FROM portfolio_financial.ledger_transaction WHERE operation_id=$1;", [command.OperationId], ct);
            var sources = await db.ScalarAsync("SELECT count(*) FROM portfolio_financial.financial_source_receipt WHERE operation_id=$1;", [command.OperationId], ct);
            return (Postings: Convert.ToInt64(postings), Sources: Convert.ToInt64(sources));
        });
        counts.Should().Be((0L, 0L));
    }

    [Fact]
    public async Task Denied_opening_item_rolls_back_an_earlier_valid_deposit_in_the_same_batch()
    {
        var (book, rules) = await LedgerAccountingIntegrationTests.Book(b => b with { Environment = "Emulator", MigrationQualified = false });
        var opening = Opening(book, rules, "DevelopmentOpeningCapital");
        var rule = rules[LedgerTransactionKind.DepositConfirmed];
        var deposit = opening.Body with
        {
            TransactionKind = LedgerTransactionKind.DepositConfirmed,
            PostingRule = new() { RuleId = rule.RuleId, Version = rule.Version, ContentHash = rule.ContentHash },
            Source = opening.Body.Source with { System = "Integration", SourceEventId = Guid.NewGuid() }
        };
        LedgerPostingRequest[] items = [deposit, opening.Body];
        var command = new PostFundTransactionsCommand
        {
            CommandId = opening.CommandId,
            OperationId = opening.OperationId,
            PortfolioId = book.PortfolioId,
            EntityId = opening.EntityId,
            CorrelationId = opening.CorrelationId,
            CausationId = opening.CausationId,
            RequestedAtUtc = opening.RequestedAtUtc,
            ExpiresAtUtc = opening.ExpiresAtUtc,
            ExpectedFinancialRevision = 2,
            Access = opening.Access,
            Body = new() { BookId = book.BookId, Items = items, ManifestHash = FinancialCanonicalHash.Compute(items) }
        };
        command = command with { InputSha256 = FinancialCanonicalHash.Request(command) };
        var failure = await FluentActions.Awaiting(() => new GeneralLedgerStore(Transactions(), new(false)).PostAsync(command,
            items.Select(x => new PreparedLedgerPosting(Random.Shared.NextInt64(100000, long.MaxValue), Random.Shared.NextInt64(100000, long.MaxValue), x)).ToArray(),
            (body, selected, prior, original, remaining) => LedgerPostingModel.Calculate(body, selected, prior, original, remaining, true),
            info => command.Complete(info))).Should().ThrowAsync<FinancialOperationException>();
        failure.Which.Code.Should().Be(FinancialReasons.AuthorityDenied);
        await AssertBook(book, expectedCash: 0, expectedRevision: 2);
        (await new PortfolioFinancialStore(Transactions()).ReadOperationAsync<LedgerPostingBatchCompletedEvent>(book.PortfolioId, command.OperationId))
            .Should().BeNull();
        var sources = await Transactions().ExecuteAsync((db, ct) => db.ScalarAsync(
            "SELECT count(*) FROM portfolio_financial.financial_source_receipt WHERE operation_id=$1;", [command.OperationId], ct));
        Convert.ToInt64(sources).Should().Be(0);
    }

    [Fact]
    public async Task Explicit_development_opening_is_audited_and_replay_does_not_add_capital_or_enable_spending()
    {
        var (book, rules) = await LedgerAccountingIntegrationTests.Book(b => b with { Environment = "Emulator", MigrationQualified = false });
        var command = Opening(book, rules, "DevelopmentOpeningCapital");
        var original = await PostOpening(command, new(true));
        original.Receipt.Source.System.Should().Be("DevelopmentOpeningCapital");
        original.Receipt.JournalId.Should().NotBeNull();
        // Recovery may read/replay committed truth after a restart with development funding disabled.
        // This must never create another journal or silently relabel the source as an external deposit.
        var replay = await PostOpening(command, new(false));
        replay.Id.Should().Be(original.Id);
        await AssertBook(book, expectedCash: 100, expectedRevision: 3);
        var saved = await new PortfolioFinancialStore(Transactions()).ReadBookAsync(book.PortfolioId);
        saved!.MigrationQualified.Should().BeFalse();
    }

    [Fact]
    public async Task Exact_backtesting_authority_preserves_the_simulated_source_and_retry_never_posts_twice()
    {
        var (book, rules) = await LedgerAccountingIntegrationTests.Book(b => b with { Environment = "Emulator", MigrationQualified = false });
        var command = Opening(book, rules, "BacktestingOpeningCapital");
        var authority = NSubstitute.Substitute.For<IBacktestingOpeningCapitalAuthority>();
        authority.Allows(command, NSubstitute.Arg.Any<FinancialBookConfiguration>(), command.Body).Returns(true);
        var original = await PostOpening(command, null, authority);
        original.Receipt.Source.System.Should().Be("BacktestingOpeningCapital");
        original.Receipt.JournalId.Should().NotBeNull();
        // A committed operation is immutable truth even after the run grant is
        // gone. Reconciliation reads it; it cannot add capital a second time.
        (await PostOpening(command, null)).Id.Should().Be(original.Id);
        await AssertBook(book, expectedCash: 100, expectedRevision: 3);
        var saved = await new PortfolioFinancialStore(Transactions()).ReadBookAsync(book.PortfolioId);
        saved!.MigrationQualified.Should().BeFalse();
    }

    [Fact]
    public async Task Backtesting_qualification_requires_the_committed_opening_and_matching_reconciliation_and_grants_no_spending()
    {
        var (book, rules) = await LedgerAccountingIntegrationTests.Book(b => b with { Environment = "Emulator", MigrationQualified = false,
            Funds = b.Funds.Select(fund => fund with { CanSpend = false }).ToArray() });
        var opening = Opening(book, rules, "BacktestingOpeningCapital");
        var authority = Substitute.For<IBacktestingOpeningCapitalAuthority>();
        authority.OpeningOperationId.Returns(opening.OperationId);
        authority.Allows(opening, Arg.Any<FinancialBookConfiguration>(), opening.Body).Returns(true);
        var posted = await PostOpening(opening, null, authority);
        var reconciliation = LedgerConfigurationIntegrationTests.Command(book, 3, new()
        { Action = LedgerConfigurationAction.Reconcile, BookId = book.BookId, SourceCut = "synthetic-backtest-opening", Reason = "Reconcile exact simulated capital" });
        var ordinary = new LedgerConfigurationStore(Transactions());
        var reconciled = await ordinary.ConfigureAsync(reconciliation, x => reconciliation.Complete(x), FinancialCanonicalHash.Compute);
        var qualify = LedgerConfigurationIntegrationTests.Command(book, 4, new()
        { Action = LedgerConfigurationAction.QualifyBacktestingBook, BookId = book.BookId, Book = book,
            ReconciliationId = reconciled.Receipt.ReconciliationId, SourceCut = "synthetic-backtest-opening", Reason = "Qualify exact reconciled simulated capital" });
        await FluentActions.Awaiting(() => ordinary.ConfigureAsync(qualify, x => qualify.Complete(x), FinancialCanonicalHash.Compute))
            .Should().ThrowAsync<FinancialOperationException>();
        authority.AllowsQualification(qualify, Arg.Any<FinancialBookConfiguration>(), Arg.Is<LedgerPostingCompletedEvent>(fact => fact.Id == posted.Id)).Returns(true);
        var qualified = await new LedgerConfigurationStore(Transactions(), backtestingOpening: authority)
            .ConfigureAsync(qualify, x => qualify.Complete(x), FinancialCanonicalHash.Compute);
        qualified.Receipt.OperatingState.Should().Be("NeedsRefresh");
        var saved = await new PortfolioFinancialStore(Transactions()).ReadBookAsync(book.PortfolioId);
        saved!.MigrationQualified.Should().BeTrue();
        saved.Funds.Should().OnlyContain(fund => !fund.CanSpend);
        // Receipt reconstruction remains available after the ephemeral run grant
        // is gone; there is no second qualification, cash movement or journal.
        (await ordinary.ConfigureAsync(qualify, x => qualify.Complete(x), FinancialCanonicalHash.Compute)).Id.Should().Be(qualified.Id);
        await AssertBook(saved, expectedCash: 100, expectedRevision: 5);
    }

    static PostFundTransactionCommand Opening(FinancialBookConfiguration book,
        Dictionary<LedgerTransactionKind, LedgerPostingRule> rules, string sourceSystem)
    {
        var template = Request(book, LedgerTransactionKind.DepositConfirmed, 100, 2);
        var rule = rules[LedgerTransactionKind.OpeningBalance];
        var command = template with
        {
            Body = template.Body with
            {
                TransactionKind = LedgerTransactionKind.OpeningBalance,
                PostingRule = new() { RuleId = rule.RuleId, Version = rule.Version, ContentHash = rule.ContentHash },
                Source = template.Body.Source with { System = sourceSystem }
            }
        };
        return command with { InputSha256 = FinancialCanonicalHash.Request(command) };
    }

    static Task<LedgerPostingCompletedEvent> PostOpening(PostFundTransactionCommand command, FinancialDevelopmentPolicy? policy,
        IBacktestingOpeningCapitalAuthority? backtesting = null)
        => new GeneralLedgerStore(Transactions(), policy, backtestingOpening: backtesting).PostAsync(command,
            [new(Random.Shared.NextInt64(100000, long.MaxValue), Random.Shared.NextInt64(100000, long.MaxValue), command.Body)],
            (body, rule, prior, original, remaining) => LedgerPostingModel.Calculate(body, rule, prior, original, remaining, true),
            info => command.Complete(info));

    static async Task AssertBook(FinancialBookConfiguration book, decimal expectedCash, long expectedRevision)
    {
        var snapshot = await new FinancialQueryStore(Transactions()).ReadAsync(new()
        { PortfolioId = book.PortfolioId, FundId = book.Funds[0].FundId, Access = new("integration", ["PortfolioAdministrator"]) }, new GetAccountBalancesRequest());
        snapshot.Value!.Accounts.Where(x => x.AccountId == 101).Sum(x => x.Balance).Should().Be(expectedCash);
        snapshot.FinancialRevision.Should().Be(expectedRevision);
        if (!book.MigrationQualified) snapshot.Value.OperatingState.Should().Be("Importing");
    }
}
