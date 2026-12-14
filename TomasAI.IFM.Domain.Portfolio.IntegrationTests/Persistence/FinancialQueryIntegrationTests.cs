using FluentAssertions;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Command;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Query.Actor;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Serializers;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using NATS.Net;
using NSubstitute;
using static TomasAI.IFM.Domain.Portfolio.IntegrationTests.Persistence.GeneralLedgerPostingIntegrationTests;

namespace TomasAI.IFM.Domain.Portfolio.IntegrationTests.Persistence;

[Collection("PortfolioFinancialDatabase"), Trait("Category", "PortfolioFinancial"), Trait("Gate", "PF-FIN-03")]
public sealed class FinancialQueryIntegrationTests(PortfolioEventStoreFixture fixture) : IClassFixture<PortfolioEventStoreFixture>
{
    static FinancialQueryStore Store() => new(Transactions());
    static FinancialReadScope Scope(FinancialBookConfiguration book) => new() { PortfolioId = book.PortfolioId, FundId = book.Funds[0].FundId, Access = new("integration", ["PortfolioAdministrator"]) };

    static Task SeedAdmissionProjection(FinancialBookConfiguration book) => Transactions().ExecuteAsync(async (db, ct) =>
    {
        var fund = book.Funds[0];
        await db.ExecuteAsync("""
            INSERT INTO portfolio.portfolio_by_id(portfolio_id,portfolio_version,operating_state,schema_version,aggregate_version,source_event_id,updated_on_utc,payload_json,payload_hash)
            VALUES($1,1,'Active',1,$2,1,now(),'{}','test');
            """, [book.PortfolioId, fund.PortfolioStreamVersion], ct);
        await db.ExecuteAsync("""
            INSERT INTO portfolio.fund_by_portfolio(portfolio_id,fund_id,fund_mandate_version,operating_state,schema_version,aggregate_version,source_event_id,updated_on_utc,payload_json,payload_hash)
            VALUES($1,$2,1,'Active',1,$3,1,now(),'{}','test');
            """, [book.PortfolioId, fund.FundId, fund.FundStreamVersion], ct);
        await db.ExecuteAsync("""
            INSERT INTO portfolio.portfolio_policy(portfolio_id,policy_id,policy_version,operating_state,schema_version,aggregate_version,source_event_id,updated_on_utc,payload_json,payload_hash)
            VALUES($1,$2,1,'Active',1,$3,1,now(),'{}','test');
            """, [book.PortfolioId, fund.Reference.PolicyId, fund.PolicyStreamVersion], ct);
        return true;
    });

    [Fact]
    public async Task Observer_transaction_keeps_explicit_physical_query_budget_and_forbids_writes()
    {
        var settings = new TomasAI.IFM.Shared.Storage.DbConnectionSettings().Add(
            TomasAI.IFM.Application.Storage.EventSourceDb.EventSourceActorDbContext.EventSourceActorDbConnection,
            Environment.GetEnvironmentVariable("IFM_POSTGRES_EVENTSOURCE_TEST_CONNECTION")!, "System.Data.Postgres");
        var transactions = new TomasAI.IFM.Application.Storage.EventSourceDb.PostgresEventTransaction(settings,
            defaultQueryTimeout: new(TimeSpan.FromMilliseconds(1500), TimeSpan.FromMilliseconds(1500)));
        await transactions.ExecuteReadOnlySnapshotAsync(async (db, ct) =>
        {
            (await db.ScalarAsync("SHOW transaction_isolation;", [], ct)).Should().Be("repeatable read");
            (await db.ScalarAsync("SHOW transaction_read_only;", [], ct)).Should().Be("on");
            (await db.ScalarAsync("SHOW statement_timeout;", [], ct)).Should().Be("1500ms");
            (await db.ScalarAsync("SHOW lock_timeout;", [], ct)).Should().Be("1500ms");
            return true;
        });
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        var timeout = await FluentActions.Awaiting(() => transactions.ExecuteReadOnlySnapshotAsync(
            (db, ct) => db.ScalarAsync("SELECT pg_sleep(10);", [], ct))).Should().ThrowAsync<Npgsql.PostgresException>();
        timeout.Which.SqlState.Should().Be("57014");
        elapsed.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(8));
        var write = await FluentActions.Awaiting(() => transactions.ExecuteReadOnlySnapshotAsync(
            (db, ct) => db.ExecuteAsync("CREATE TEMP TABLE observer_must_not_write(id int);", [], ct))).Should().ThrowAsync<Npgsql.PostgresException>();
        write.Which.SqlState.Should().Be("25006");
    }

    [Fact]
    public async Task Observer_snapshot_runs_read_only_while_business_authority_lock_is_preserved()
    {
        var book = await CreateBook(); var date = DateOnly.FromDateTime(DateTime.UtcNow);
        await Post(Request(book, LedgerTransactionKind.DepositConfirmed, 1000, 0));
        var connection = new Npgsql.NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("IFM_POSTGRES_EVENTSOURCE_TEST_CONNECTION"))
            { Options = "-c default_transaction_read_only=on" };
        var settings = new TomasAI.IFM.Shared.Storage.DbConnectionSettings().Add(
            TomasAI.IFM.Application.Storage.EventSourceDb.EventSourceActorDbContext.EventSourceActorDbConnection,
            connection.ConnectionString, "System.Data.Postgres");
        var store = new FinancialQueryStore(new TomasAI.IFM.Application.Storage.EventSourceDb.PostgresEventTransaction(settings));
        var observed = await store.ReadObserverSnapshotAsync(Scope(book), new(date, date));
        observed.Status.Should().Be(FinancialReadStatus.Found); observed.FinancialRevision.Should().Be(1);
        observed.Value!.Balances.Accounts.Single(x => x.AccountId == 101).Balance.Should().Be(1000);
        observed.Value.Metrics.PnlAmount.Should().Be(0); observed.Value.Metrics.TradeCommission.Should().Be(0);
        observed.Value.Capacity.Scopes.Should().BeEmpty();
        var failure = await FluentActions.Awaiting(() => store.ReadAsync(Scope(book), new GetAccountBalancesRequest()))
            .Should().ThrowAsync<Npgsql.PostgresException>();
        failure.Which.SqlState.Should().Be("25006", "business reads must retain FOR SHARE, not inherit observer semantics");
        var denied = Scope(book) with { Access = new("outsider", ["LedgerRead"], [book.PortfolioId + 1]) };
        await FluentActions.Awaiting(() => store.ReadObserverSnapshotAsync(denied, new(date, date)))
            .Should().ThrowAsync<FinancialOperationException>();
    }

    [Fact]
    public async Task Observer_snapshot_does_not_block_writer_and_keeps_one_revision_then_refreshes()
    {
        var book = await CreateBook(); var date = DateOnly.FromDateTime(DateTime.UtcNow);
        await Post(Request(book, LedgerTransactionKind.DepositConfirmed, 1000, 0));
        var transaction = new ConcurrentObserverTransactions(Transactions(), async () =>
            await Post(Request(book, LedgerTransactionKind.Commission, 25, 1)).WaitAsync(TimeSpan.FromSeconds(10)));
        var observed = await new FinancialQueryStore(transaction).ReadObserverSnapshotAsync(Scope(book), new(date, date));
        observed.FinancialRevision.Should().Be(1);
        observed.Value!.Balances.Accounts.Single(x => x.AccountId == 101).Balance.Should().Be(1000);
        observed.Value.Metrics.TradeCommission.Should().Be(0);
        var fresh = await Store().ReadObserverSnapshotAsync(Scope(book), new(date, date));
        fresh.FinancialRevision.Should().Be(2);
        fresh.Value!.Balances.Accounts.Single(x => x.AccountId == 101).Balance.Should().Be(975);
        fresh.Value.Metrics.TradeCommission.Should().Be(25);
    }

    sealed class ConcurrentObserverTransactions(TomasAI.IFM.Application.Storage.EventSourceDb.IPostgresEventTransaction inner,
        Func<Task> concurrentWrite) : TomasAI.IFM.Application.Storage.EventSourceDb.IPostgresEventTransaction
    {
        public Task<T> ExecuteAsync<T>(Func<TomasAI.IFM.Application.Storage.EventSourceDb.EnlistedEventTransaction, CancellationToken, Task<T>> operation,
            CancellationToken token = default) => inner.ExecuteAsync(operation, token);
        public Task<T> ExecuteOnceAsync<T>(Func<TomasAI.IFM.Application.Storage.EventSourceDb.EnlistedEventTransaction, CancellationToken, Task<T>> operation,
            CancellationToken token = default) => inner.ExecuteOnceAsync(operation, token);
        public Task<T> ExecuteReadOnlySnapshotAsync<T>(Func<TomasAI.IFM.Application.Storage.EventSourceDb.EnlistedEventTransaction, CancellationToken, Task<T>> operation,
            CancellationToken token = default) => inner.ExecuteReadOnlySnapshotAsync(async (db, ct) =>
        {
            // Pin the real PostgreSQL MVCC snapshot, then let a real normal writer
            // commit while this observer transaction stays open. No wall-clock race.
            await db.ScalarAsync("SELECT count(*) FROM portfolio_financial.financial_authority;", [], ct);
            await concurrentWrite();
            return await operation(db, ct);
        }, token);
    }

    [Fact]
    public async Task Metrics_query_uses_scoped_accounting_range_and_committed_revision()
    {
        var book = await CreateBook(); var date = DateOnly.FromDateTime(DateTime.UtcNow);
        await Post(Request(book, LedgerTransactionKind.DepositConfirmed, 1000, 0));
        var read = await Store().ReadAsync(Scope(book), new GetFundPerformanceMetricsRequest(date, date));
        read.Status.Should().Be(FinancialReadStatus.Found);
        read.FinancialRevision.Should().Be(1);
        read.Value!.HasHistory.Should().BeTrue(); read.Value.Currency.Should().Be("USD");
        read.Value.PnlAmount.Should().Be(0); read.Value.MaximumDrawdownAmount.Should().Be(0);
        read.Value.CalculationBasis.Should().Contain("NetLedgerPostings/v2");
        var outside = await Store().ReadAsync(Scope(book), new GetFundPerformanceMetricsRequest(date.AddDays(1), date.AddDays(2)));
        outside.Value!.HasHistory.Should().BeFalse();
        var invalid = () => Store().ReadAsync(Scope(book), new GetFundPerformanceMetricsRequest(date.AddDays(1), date));
        await FluentActions.Awaiting(invalid).Should().ThrowAsync<FinancialOperationException>();
        var denied = Scope(book) with { Access = new("outsider", ["LedgerRead"], [book.PortfolioId + 1]) };
        await FluentActions.Awaiting(() => Store().ReadAsync(denied, new GetFundPerformanceMetricsRequest(date, date)))
            .Should().ThrowAsync<FinancialOperationException>();
    }

    [Fact]
    [Trait("Infrastructure", "SelfContained")]
    public async Task Current_UI_metrics_model_reads_report_over_real_NATS_from_running_ledger_actor()
    {
        var (book, date, revision) = await SeedQuarantinedMetricsAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        // This read/transport test owns its query actor. It does not activate an otherwise unprepared
        // application's trading workers merely to bypass the coordinated business-startup barrier.
        await using var transport = new NatsClient(DomainActorIntegrationInfrastructureFixture.NatsUrl);
        await transport.ConnectAsync();
        await using var subscription = await transport.Connection.SubscribeCoreAsync<byte[]>(
            $"Query.{GeneralLedgerQueryActor.ActorName}.*.{book.PortfolioId}", serializer: new NatsByteArrayMessageSerializer());
        await transport.Connection.PingAsync(deadline.Token);
        var context = new GeneralLedgerQueryContext(Substitute.For<IActorSupervisor>());
        var actor = new GeneralLedgerQueryActor(context, Store(), Microsoft.Extensions.Logging.Abstractions.NullLogger<GeneralLedgerQueryActor>.Instance);
        using var receiverStop = new CancellationTokenSource();
        var receiver = Task.Run(async () =>
        {
            await foreach (var received in subscription.Msgs.ReadAllAsync(receiverStop.Token))
            {
                using var message = new NatsActorMessage(received);
                await actor.HandleMessageAsync(message, message.Subject.ThreadId, receiverStop.Token);
            }
        });
        var producer = new TomasAI.IFM.Framework.Messaging.NatsJetStream.NatsActorProducer(
            new TomasAI.IFM.Framework.Messaging.NatsJetStream.NatsProducerOptions { Url = DomainActorIntegrationInfrastructureFixture.NatsUrl }, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
        await producer.StartAsync(new(TomasAI.IFM.Shared.EventModelActor.ActorType.Query, "MetricsClient" + Guid.NewGuid().ToString("N")), deadline.Token);
        try
        {
            var api = new TomasAI.IFM.Application.Api.Nats.Client.PortfolioFinancialApi(producer);
            var report = await api.GetFundPerformanceMetricsAsync(Scope(book), new(date,date), deadline.Token);
            report.Success.Should().BeTrue(report.ErrorMessage);
            report.Value!.FinancialRevision.Should().Be(revision);
            report.Value.Value!.PnlAmount.Should().Be(-275);
            report.Value.Value.TradeCommission.Should().Be(35.10m);
            report.Value.Value.WinRate.Should().Be(0);
            report.Value.Value.LossRate.Should().Be(1);
            report.Value.Value.MaximumDrawdownAmount.Should().Be(310.10m);
            using var model = new TomasAI.IFM.UI.Net.ViewModels.Portfolio.FundMetricsViewModel(api);
            await model.LoadAsync(book.PortfolioId, book.Funds[0].FundId, date, date).WaitAsync(deadline.Token);
            model.Report.Should().Be(report.Value.Value);
            model.Message.Should().Contain("not daily returns");
            var invalid = await api.GetFundPerformanceMetricsAsync(Scope(book), new(date.AddDays(1),date), deadline.Token);
            invalid.Success.Should().BeFalse();
        }
        finally
        {
            receiverStop.Cancel();
            try { await receiver; } catch (OperationCanceledException) when (receiverStop.IsCancellationRequested) { }
            // Cleanup must not replace the original query failure with an already-expired token.
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await producer.StopAsync(cleanup.Token);
        }
    }

    [Fact]
    public async Task Posting_choices_are_effective_configured_rules_and_period_state_from_one_financial_cut()
    {
        var book = await CreateBook(); var scope = Scope(book); var date = DateOnly.FromDateTime(DateTime.UtcNow);
        var choices = await Store().ReadAsync(scope, new GetFinancialPostingConfigurationRequest(date));
        choices.Status.Should().Be(FinancialReadStatus.Found);
        choices.Value!.BookId.Should().Be(book.BookId); choices.Value.FundId.Should().Be(scope.FundId);
        choices.Value.PeriodOpen.Should().BeTrue(); choices.Value.Rules.Should().NotBeEmpty();
        choices.Value.Rules.Should().Contain(x => x.Kind == LedgerTransactionKind.DepositConfirmed);
        await Transactions().ExecuteAsync(async (db, ct) =>
        {
            await db.ExecuteAsync("UPDATE portfolio_financial.ledger_period SET state='Closed' WHERE book_id=$1;", [book.BookId], ct);
            return true;
        });
        (await Store().ReadAsync(scope, new GetFinancialPostingConfigurationRequest(date))).Value!.PeriodOpen.Should().BeFalse();
        var outside = await Store().ReadAsync(scope, new GetFinancialPostingConfigurationRequest(new(1900, 1, 1)));
        outside.Value!.PeriodOpen.Should().BeFalse(); outside.Value.Rules.Should().BeEmpty();
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public async Task Financial_history_enforces_the_documented_hundred_row_boundary(int size, bool allowed)
    {
        var book = await CreateBook();
        var transactions = () => Store().ReadAsync(Scope(book), new GetFundTransactionsPageRequest(size));
        var reservations = () => Store().ReadAsync(Scope(book), new GetFundReservationsPageRequest(size));
        if (allowed)
        {
            (await transactions()).Value!.Items.Should().BeEmpty();
            (await reservations()).Value!.Items.Should().BeEmpty();
        }
        else
        {
            (await FluentActions.Awaiting(transactions).Should().ThrowAsync<FinancialOperationException>()).Which.Code.Should().Be(FinancialReasons.InvalidContract);
            (await FluentActions.Awaiting(reservations).Should().ThrowAsync<FinancialOperationException>()).Which.Code.Should().Be(FinancialReasons.InvalidContract);
        }
    }

    [Fact]
    public async Task Admission_snapshot_has_one_revision_and_only_exact_deployment_and_underlying_usage()
    {
        var key = new CatalogKey(StrategyCatalogKind.Deployment, Guid.NewGuid(), 1);
        var book = await CreateBook(b =>
        {
            var fund = b.Funds[0]; var reference = fund.Reference with { DeploymentKey = key };
            return b with
            {
                Funds = [fund with { Reference=reference,Deployments=[new(reference,[],100)],
                Limits=[new(CapacityScopeKind.Portfolio,FinancialScopeKeys.Portfolio(b.PortfolioId),CapacityMeasure.LossCharge,CapacityUnit.Usd,500)] }]
            };
        });
        await Post(Request(book, LedgerTransactionKind.DepositConfirmed, 1000, 0));
        await Transactions().ExecuteAsync(async (db, ct) =>
        {
            foreach (var underlying in new[] { "ES", "NQ" })
                await db.ExecuteAsync("""
                    INSERT INTO portfolio_financial.capacity_usage(portfolio_id,scope_kind,scope_key,measure,unit,held,working,position,revision)
                    VALUES($1,4,$2,7,4,10,0,0,1);
                    """, [book.PortfolioId, underlying], ct);
            return true;
        });
        await SeedAdmissionProjection(book);
        var read = await Store().ReadAsync(Scope(book), new GetFinancialAdmissionSnapshotRequest(key, "ES"));
        read.FinancialRevision.Should().Be(1); read.Value!.CanPrepareAdmission.Should().BeTrue(); read.Value.AvailableCash.Should().Be(1000);
        read.Value.Authority.DeploymentKey.Should().Be(key); read.Value.Usage.Should().ContainSingle(x => x.ScopeKey == "ES");
        read.Value.Usage.Should().NotContain(x => x.ScopeKey == "NQ");
        await Post(Request(book, LedgerTransactionKind.WithdrawalRequested, 200, 1));
        var after = await Store().ReadAsync(Scope(book), new GetFinancialAdmissionSnapshotRequest(key, "ES"));
        after.FinancialRevision.Should().Be(2); after.Value!.AvailableCash.Should().Be(800);
        (await FluentActions.Awaiting(() => Store().ReadAsync(Scope(book), new GetFinancialAdmissionSnapshotRequest(key with { Version = 2 }, "ES")))
            .Should().ThrowAsync<FinancialOperationException>()).Which.Code.Should().Be(FinancialReasons.AuthorityDenied);
    }

    [Fact]
    public async Task Admission_snapshot_refuses_stale_projected_source_versions()
    {
        var key = new CatalogKey(StrategyCatalogKind.Deployment, Guid.NewGuid(), 1);
        var book = await CreateBook(b => b with { Funds = [b.Funds[0] with { Deployments = [new(b.Funds[0].Reference with { DeploymentKey = key }, [], 100)] }] });
        await SeedAdmissionProjection(book);
        await Transactions().ExecuteAsync(async (db, ct) =>
        {
            await db.ExecuteAsync("UPDATE portfolio.fund_by_portfolio SET aggregate_version=aggregate_version+1 WHERE portfolio_id=$1 AND fund_id=$2;",
                [book.PortfolioId, book.Funds[0].FundId], ct);
            return true;
        });
        (await FluentActions.Awaiting(() => Store().ReadAsync(Scope(book), new GetFinancialAdmissionSnapshotRequest(key, "ES")))
            .Should().ThrowAsync<FinancialOperationException>()).Which.Code.Should().Be(FinancialReasons.AuthorityRevoked);
    }

    [Fact]
    public async Task Missing_book_returns_not_found_without_inventing_a_zero_balance()
    {
        var result = await Store().ReadAsync(new FinancialReadScope { PortfolioId = int.MaxValue, Access = new("integration", ["PortfolioAdministrator"]) }, new GetAccountBalancesRequest());
        result.Status.Should().Be(FinancialReadStatus.NotFound); result.Value.Should().BeNull();
    }

    [Fact]
    public async Task Balances_trial_balance_receipt_and_journal_reconcile_at_current_revision()
    {
        var book = await CreateBook(); var deposit = Request(book, LedgerTransactionKind.DepositConfirmed, 1000, 0); var posted = await Post(deposit);
        await Post(Request(book, LedgerTransactionKind.WithdrawalRequested, 700, 1)); var scope = Scope(book);
        var balances = await Store().ReadAsync(scope, new GetAccountBalancesRequest());
        balances.FinancialRevision.Should().Be(2); balances.Value!.AvailableCash.Should().Be(300); balances.Value.PendingWithdrawals.Should().Be(700);
        var trial = await Store().ReadAsync(scope, new GetTrialBalanceRequest());
        trial.Value!.TotalDebits.Should().Be(1000); trial.Value.TotalCredits.Should().Be(1000); trial.Value.Balanced.Should().BeTrue();
        var receipt = await Store().ReadAsync(scope, new GetPostingReceiptRequest(deposit.OperationId));
        receipt.FinancialRevision.Should().Be(2); receipt.Value!.Posting!.Receipt.FinancialRevision.Should().Be(1);
        var journal = await Store().ReadAsync(scope, new GetJournalRequest(posted.Receipt.JournalId!.Value));
        journal.Value!.Entries.Sum(x => x.Debit).Should().Be(1000); journal.Value.Entries.Sum(x => x.Credit).Should().Be(1000);
    }

    [Fact]
    public async Task Paged_transactions_preserve_scope_and_original_cut_when_new_postings_arrive()
    {
        var book = await CreateBook(); var scope = Scope(book);
        await Post(Request(book, LedgerTransactionKind.DepositConfirmed, 10, 0));
        await Post(Request(book, LedgerTransactionKind.DepositConfirmed, 20, 1));
        var first = await Store().ReadAsync(scope, new GetFundTransactionsPageRequest(1));
        first.Value!.Items.Single().Transaction.Amount.Should().Be(10); first.Value.NextCursor.Should().NotBeNull();
        await Post(Request(book, LedgerTransactionKind.DepositConfirmed, 30, 2));
        var second = await Store().ReadAsync(scope, new GetFundTransactionsPageRequest(1, first.Value.NextCursor));
        second.Value!.Items.Single().Transaction.Amount.Should().Be(20); second.Value.NextCursor.Should().BeNull(); second.Value.AsOfRevision.Should().Be(2);
        var tampered = first.Value.NextCursor! with { FundId = book.Funds[0].FundId + 1 };
        (await FluentActions.Awaiting(() => Store().ReadAsync(scope, new GetFundTransactionsPageRequest(1, tampered))).Should().ThrowAsync<FinancialOperationException>())
            .Which.Code.Should().Be(FinancialReasons.InvalidContract);
    }

    [Fact]
    public async Task Read_permission_does_not_grant_access_to_other_portfolios_or_foreign_funds()
    {
        var book = await CreateBook(); var scope = Scope(book);
        var other = scope with { Access = new("reader", ["LedgerRead"], [book.PortfolioId + 1]) };
        (await FluentActions.Awaiting(() => Store().ReadAsync(other, new GetAccountBalancesRequest())).Should().ThrowAsync<FinancialOperationException>())
            .Which.Code.Should().Be(FinancialReasons.AuthorityDenied);
        (await FluentActions.Awaiting(() => Store().ReadAsync(scope with { FundId = book.Funds[0].FundId + 1 }, new GetAccountBalancesRequest())).Should().ThrowAsync<FinancialOperationException>())
            .Which.Code.Should().Be(FinancialReasons.AuthorityDenied);
    }

    [Theory]
    [InlineData("entry")]
    [InlineData("account")]
    [InlineData("period")]
    public async Task Database_rejects_posted_journal_extension_configuration_rewrite_and_period_overlap(string mutation)
    {
        var book = await CreateBook(); var result = await Post(Request(book, LedgerTransactionKind.DepositConfirmed, 100, 0));
        var failure = await FluentActions.Awaiting(() => Transactions().ExecuteAsync(async (db, ct) =>
        {
            if (mutation == "entry") await db.ExecuteAsync("""
                INSERT INTO portfolio_financial.ledger_entry(journal_id,ordinal,book_id,account_id,account_version,fund_id,debit,credit,currency,source_line_reference)
                VALUES($1,3,$2,101,1,$3,1,0,'USD','late');
                """, [result.Receipt.JournalId, book.BookId, book.Funds[0].FundId], ct);
            else if (mutation == "account") await db.ExecuteAsync("UPDATE portfolio_financial.ledger_account SET category='Expense' WHERE book_id=$1 AND account_id=101;", [book.BookId], ct);
            else await db.ExecuteAsync("""
                INSERT INTO portfolio_financial.ledger_period(book_id,period_id,start_date,end_date,state,revision,source_cut,evidence)
                VALUES($1,$2,'2026-01-01','2026-12-31','Open',1,'test','{}');
                """, [book.BookId, Guid.NewGuid()], ct);
            return true;
        })).Should().ThrowAsync<Npgsql.PostgresException>();
        failure.Which.SqlState.Should().Be("23514");
        failure.Which.MessageText.Should().Be(mutation switch { "entry" => "Posted journal cannot receive new entries", "account" => "Financial configuration versions are immutable", _ => "Ledger accounting periods cannot overlap" });
        (await Store().ReadAsync(Scope(book), new GetTrialBalanceRequest())).Value!.TotalDebits.Should().Be(100);
    }

    static LedgerPostingRule PerformanceRule(LedgerTransactionKind kind)
    {
        var rule = Rule(kind) with { ContentHash = "", RequiresConfirmedMovement = kind != LedgerTransactionKind.Reversal };
        return rule with { ContentHash = FinancialCanonicalHash.Compute(rule) };
    }

    static async Task<FinancialBookConfiguration> PerformanceBookAsync()
    {
        var book = await CreateBook();
        var command = LedgerConfigurationIntegrationTests.Command(book, 0, new() {
            Action = LedgerConfigurationAction.AddPostingRuleVersion, BookId = book.BookId,
            Rules = [PerformanceRule(LedgerTransactionKind.RealizedPnl), PerformanceRule(LedgerTransactionKind.Reversal)],
            PeriodStart = new(2020,1,1), Reason = "Isolated reversal-aware performance regression" });
        await new LedgerConfigurationStore(Transactions()).ConfigureAsync(command, info => command.Complete(info), FinancialCanonicalHash.Compute);
        return book;
    }

    static Task<LedgerPostingCompletedEvent> PostMetricAsync(FinancialBookConfiguration book, LedgerTransactionKind kind,
        decimal amount, long revision, DateOnly date, long? original = null)
    {
        var command = Request(book, kind, amount, revision);
        var rule = kind is LedgerTransactionKind.RealizedPnl or LedgerTransactionKind.Reversal ? PerformanceRule(kind) : Rule(kind);
        command = command with { Body = command.Body with { AccountingDate = date, ValueDate = date, RelatedJournalId = original,
            Source = command.Body.Source with { SourceSequence = revision + 1 },
            PostingRule = new() { RuleId = rule.RuleId, Version = rule.Version, ContentHash = rule.ContentHash } } };
        return Post(command with { InputSha256 = FinancialCanonicalHash.Request(command) });
    }

    static async Task<(FinancialBookConfiguration Book, DateOnly Date, long Revision)> SeedQuarantinedMetricsAsync()
    {
        var book = await PerformanceBookAsync(); var day = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1); long revision = 1;
        await PostMetricAsync(book, LedgerTransactionKind.DepositConfirmed, 1000, revision++, day);
        await PostMetricAsync(book, LedgerTransactionKind.RealizedPnl, -275, revision++, day);
        await PostMetricAsync(book, LedgerTransactionKind.Commission, 35.10m, revision++, day);
        var originals = new List<(long Journal, decimal Amount)>();
        foreach (var profit in new[] {896.50m,771m,778.50m,780.50m})
            foreach (var (kind, amount) in new[] {(LedgerTransactionKind.RealizedPnl,profit),(LedgerTransactionKind.Commission,2.60m)})
            {
                var result = await PostMetricAsync(book, kind, amount, revision++, day);
                originals.Add((result.Receipt.JournalId!.Value, amount));
            }
        var before = await Store().ReadAsync(Scope(book), new GetFundPerformanceMetricsRequest(day, day));
        before.Value!.PnlAmount.Should().Be(2951.50m); before.Value.TradeCommission.Should().Be(45.50m);
        foreach (var original in originals)
            await PostMetricAsync(book, LedgerTransactionKind.Reversal, original.Amount, revision++, day.AddDays(1), original.Journal);
        return (book, day, revision);
    }

    [Fact]
    public async Task Metrics_restate_partial_full_and_reversed_reversals_at_each_committed_revision()
    {
        var book = await PerformanceBookAsync(); var day = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1);
        await PostMetricAsync(book, LedgerTransactionKind.DepositConfirmed, 1000, 1, day);
        var original = await PostMetricAsync(book, LedgerTransactionKind.RealizedPnl, 100, 2, day);
        var fee = await PostMetricAsync(book, LedgerTransactionKind.Commission, 10, 3, day);
        var partial = await PostMetricAsync(book, LedgerTransactionKind.Reversal, 50, 4, day.AddDays(1), original.Receipt.JournalId);
        var report = await Store().ReadAsync(Scope(book), new GetFundPerformanceMetricsRequest(day, day));
        report.FinancialRevision.Should().Be(5); report.Value!.PnlAmount.Should().Be(50); report.Value.TradeCommission.Should().Be(10);
        await PostMetricAsync(book, LedgerTransactionKind.Reversal, 10, 5, day.AddDays(1), fee.Receipt.JournalId);
        await PostMetricAsync(book, LedgerTransactionKind.Reversal, 50, 6, day.AddDays(1), original.Receipt.JournalId);
        report = await Store().ReadAsync(Scope(book), new GetFundPerformanceMetricsRequest(day, day));
        report.FinancialRevision.Should().Be(7); report.Value!.PnlAmount.Should().Be(0); report.Value.TradeCommission.Should().Be(0);
        report.Value.WinRate.Should().Be(0); report.Value.LossRate.Should().Be(0); report.Value.MaximumDrawdownAmount.Should().Be(0);
        (await Store().ReadAsync(Scope(book), new GetFundPerformanceMetricsRequest(day.AddDays(1), day.AddDays(1)))).Value!.HasHistory.Should().BeFalse();
        await PostMetricAsync(book, LedgerTransactionKind.Reversal, 20, 7, day.AddDays(1), partial.Receipt.JournalId);
        report = await Store().ReadAsync(Scope(book), new GetFundPerformanceMetricsRequest(day, day));
        report.FinancialRevision.Should().Be(8); report.Value!.PnlAmount.Should().Be(20); report.Value.WinRate.Should().Be(1);
        var unchanged = await Transactions().ExecuteOnceAsync((db, token) => db.ScalarAsync(
            "SELECT journal_hash FROM portfolio_financial.ledger_journal WHERE journal_id=$1;", [original.Receipt.JournalId], token));
        unchanged.Should().Be(original.Receipt.JournalHash);
    }

}
