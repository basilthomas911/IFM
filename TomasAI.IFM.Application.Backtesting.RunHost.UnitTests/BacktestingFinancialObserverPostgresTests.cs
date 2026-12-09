using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.RunHost.Charts;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.Storage.MarketDataDb;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Shared.Storage;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class BacktestingFinancialObserverPostgresTests
{
    sealed class PreservedRunFactAttribute : FactAttribute
    {
        public PreservedRunFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("IFM_GENUINE_FINANCIAL_INVOCATION") is not { Length: > 0 })
                Skip = "Requires explicit joined preserved Backtesting run, never Development.";
        }
    }

    [PreservedRunFact, Trait("Category", "SelfContained")]
    public async Task Full_chart_composition_reads_genuine_preserved_run_through_readonly_pool()
    {
        Assert.Equal("Backtesting", Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT"));
        using var invocation = JsonDocument.Parse(await File.ReadAllTextAsync(Environment.GetEnvironmentVariable("IFM_GENUINE_FINANCIAL_INVOCATION")!));
        var input = invocation.RootElement;
        var run = input.GetProperty("Run").GetProperty("Id");
        // The frozen request RunId may be its serialized identity wrapper.
        var runId = run.ValueKind == JsonValueKind.String ? run.GetGuid() : run.GetProperty("Value").GetGuid();
        var mutable = input.GetProperty("MutableDirectory").GetString()!;
        using var terminal = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(mutable, "worker-execution.json")));
        Assert.True(terminal.RootElement.GetProperty("Shutdown").GetProperty("Complete").GetBoolean());
        var cutoff = terminal.RootElement.GetProperty("Shutdown").GetProperty("LogicalAfterUtc").GetDateTimeOffset();
        using var preset = JsonDocument.Parse(await File.ReadAllTextAsync(input.GetProperty("StrategyPresetPath").GetString()!));
        var recipe = preset.RootElement.GetProperty("FinancialRecipe").Deserialize<ReplayPortfolioFinancialBaselineRecipe>()!;
        var checkpoint = JsonSerializer.Deserialize<EmulatorLedgerCheckpoint>(await File.ReadAllBytesAsync(Path.Combine(mutable, "emulator-ledger.json")))!;
        // This exact preserved qualification was stopped overnight before any entry.
        // Exposing original checkpoint fields here is an observation, not a new fill or valuation.
        Assert.Empty(checkpoint.Orders); Assert.Empty(checkpoint.Positions);
        Assert.Equal(50000m, checkpoint.Cash);
        var broker = new FrameworkAccountSnapshot { AccountAlias = checkpoint.AccountAlias!, Currency = "USD",
            CashBalance = checkpoint.Cash, Positions = checkpoint.Positions, Complete = true,
            AsOfUtc = cutoff.UtcDateTime, SourceSequence = checkpoint.CommitRevision };
        var raw = Environment.GetEnvironmentVariable("IFM_GENUINE_CHART_QUERY_CONNECTION")!;
        var connection = new NpgsqlConnectionStringBuilder(raw);
        Assert.Equal("127.0.0.1", connection.Host); Assert.Equal(15432, connection.Port);
        Assert.Equal("ifm_backtest_" + Path.GetFileName(mutable), connection.Database);
        var settings = new DbConnectionSettings().Add(MarketDataDbContext.MarketDataDbConnection, raw, "System.Data.Postgres");
        using var provider = new ServiceCollection().AddSingleton<IDbConnectionSettings>(settings)
            .AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance).AddSingleton(Substitute.For<ISequenceIdGenerator>())
            .AddSingleton(Substitute.For<TomasAI.IFM.Application.MarketData.Contracts.Historical.IMarketSessionCalendar>()).BuildServiceProvider();
        var clock = new ReplayTimeProvider(cutoff, new(runId, 1));
        var context = new BacktestingChartReadContext(runId, 1, clock.WorkerGenerationId, clock.WorkerGenerationId, "ES20261218", new(2026, 11, 4), cutoff);
        var reader = BacktestingChartComposition.CreateReader(provider, clock, recipe, recipe.PeriodStart, () => broker, () => context);
        CommittedMarketChartCursor? cursor = null; var marketPoints = 0; var financialPoints = 0;
        BacktestingFinancialChartObservation? financial = null;
        for (var page = 0; page < 100; page++)
        {
            var batch = await reader.ReadAsync(context, cursor, 2048, default);
            marketPoints += batch.Points.Count(point => !point.Identity.StartsWith("financial/", StringComparison.Ordinal));
            financialPoints += batch.Points.Count(point => point.Identity.StartsWith("financial/", StringComparison.Ordinal));
            financial = Assert.IsType<BacktestingFinancialChartObservation>(batch.Financial);
            Assert.Null(financial.NoCoverage); Assert.Equal(50000m, financial.CashUsd);
            Assert.Equal(0m, financial.GrossPnlUsd); Assert.Equal(0m, financial.NetPnlUsd); Assert.Equal(0m, financial.FeesUsd);
            Assert.Equal(0m, financial.HeldReserve); Assert.Equal(0m, financial.WorkingReserve); Assert.Equal(0m, financial.PositionReserve);
            Assert.Equal(0, financial.OpenPositions);
            cursor = batch.NextCursor;
            if (!batch.HasMore && !batch.AdditionalHistoryHasMore) break;
            Assert.True(page < 99, "Complete committed prefix must drain within this explicit bound.");
        }
        Assert.True(marketPoints > 0); Assert.Equal(4, financialPoints); Assert.True(financial!.JournalHistoryComplete);
        // Observer-only controlled clock checks against the same actual retained
        // database. No source/actor/business input is advanced or fabricated.
        clock.AdvanceClockTo(cutoff.AddSeconds(1));
        var advancing = await reader.ReadAsync(context, cursor, 2048, default);
        var current = Assert.IsType<BacktestingFinancialChartObservation>(advancing.Financial);
        Assert.Equal(50000m, current.CashUsd); Assert.True(current.AsOfUtc > cutoff);
        Assert.Equal(cutoff, current.MarketHistoryThroughUtc);
        Assert.All(advancing.Points, point => Assert.True(point.SourceUtc <= cutoff));
        clock.AdvanceClockTo(new DateTimeOffset(2026, 11, 4, 23, 0, 0, TimeSpan.Zero));
        var pastDate = await reader.ReadAsync(context, cursor, 2048, default);
        Assert.Null(pastDate.Financial); Assert.Contains("currentFinancial", pastDate.NoCoverage!.Keys);

        var report = Environment.GetEnvironmentVariable("IFM_GENUINE_FINANCIAL_CHART_REPORT");
        if (!string.IsNullOrWhiteSpace(report)) await File.WriteAllTextAsync(report, JsonSerializer.Serialize(new
        { RunId = runId, CapturedLogicalUtc = cutoff, MarketPoints = marketPoints, FinancialPoints = financialPoints,
            Financial = financial, Scope = "ActualPreservedRunFullChartComposition_ReadOnly_NoActors_NoWrites" }, new JsonSerializerOptions { WriteIndented = true }));
    }
    [PreservedRunFact, Trait("Category", "SelfContained")]
    public async Task Real_completion_composition_reconciles_actual_preserved_capital_without_any_writes()
    {
        Assert.Equal("Backtesting", Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT"));
        using var invocation = JsonDocument.Parse(await File.ReadAllTextAsync(Environment.GetEnvironmentVariable("IFM_GENUINE_FINANCIAL_INVOCATION")!));
        var inv = invocation.RootElement; var runId = inv.GetProperty("Run").GetProperty("Id").GetProperty("Value").GetGuid();
        var generation = inv.GetProperty("Run").GetProperty("Generation").GetInt64();
        var mutable = inv.GetProperty("MutableDirectory").GetString()!;
        using var terminal = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(mutable, "worker-execution.json")));
        Assert.True(terminal.RootElement.GetProperty("Shutdown").GetProperty("Complete").GetBoolean());
        var cutoff = terminal.RootElement.GetProperty("Shutdown").GetProperty("LogicalAfterUtc").GetDateTimeOffset();
        var financialInput = JsonSerializer.Deserialize<ReplayPortfolioFinancialInput>(await File.ReadAllBytesAsync(Path.Combine(mutable, "resolved-financial-input.json")))!;
        using var preset = JsonDocument.Parse(await File.ReadAllTextAsync(inv.GetProperty("StrategyPresetPath").GetString()!));
        var frozen = preset.RootElement;
        var raw = Environment.GetEnvironmentVariable("IFM_GENUINE_CHART_QUERY_CONNECTION")!;
        var connection = new NpgsqlConnectionStringBuilder(raw);
        Assert.Equal("127.0.0.1", connection.Host); Assert.Equal(15432, connection.Port);
        Assert.Equal("ifm_backtest_" + Path.GetFileName(mutable), connection.Database);
        var clock = new ReplayTimeProvider(cutoff, new(runId, generation));
        var ledgerPath = Path.Combine(mutable, "emulator-ledger.json");
        var beforeBytes = await File.ReadAllBytesAsync(ledgerPath);
        using var file = new FileEmulatorLedgerStore(ledgerPath);
        var guard = new NeverWriteStore(file);
        var brokerClock = new TomasAI.IFM.Application.Backtesting.Trading.BacktestingEmulatorClock(clock);
        var ledger = new EmulatorLedger(brokerClock.CreateScenario(financialInput.Baseline.Ledger.Book!.ExecutionAccountReference,
            financialInput.InitialCapitalUsd, frozen.GetProperty("CommissionPerContractSideUsd").GetDecimal(),
            TimeSpan.Parse(frozen.GetProperty("MaximumQuoteAge").GetString()!),
            futuresCashPolicy: frozen.GetProperty("FuturesCashPolicy").GetString()!,
            intradayFuturesMarginPerContractUsd: frozen.GetProperty("IntradayFuturesMarginPerContractUsd").GetDecimal(),
            slippageTicks: frozen.GetProperty("SlippageTicks").GetInt32(),
            brokerResponseLatency: TimeSpan.Parse(frozen.GetProperty("BrokerResponseLatency").GetString()!)), brokerClock, guard);
        var settings = new DbConnectionSettings();
        foreach (var key in new[] { TomasAI.IFM.Application.Storage.TradeDb.TradeDbContext.TradeDbConnection,
            TomasAI.IFM.Application.Storage.PortfolioDb.PortfolioDbContext.PortfolioDbConnection,
            TomasAI.IFM.Application.Storage.EventSourceDb.EventSourceActorDbContext.EventSourceActorDbConnection }) settings.Add(key, raw, "System.Data.Postgres");
        TomasAI.IFM.Application.Storage.TradeDb.TradeDbContext? trades = null;
        TomasAI.IFM.Application.Storage.PortfolioDb.PortfolioDbContext? portfolio = null;
        TomasAI.IFM.Application.Storage.EventSourceDb.EventSourceActorDbContext? events = null;
        var factory = new TomasAI.IFM.Application.Storage.DbContextFactory(new TomasAI.IFM.Application.Storage.DbContextResolver(type =>
        {
            var owner = type.GenericTypeArguments.Single();
            if (owner == typeof(TomasAI.IFM.Application.Storage.TradeDb.TradeDbContext)) return trades!;
            if (owner == typeof(TomasAI.IFM.Application.Storage.PortfolioDb.PortfolioDbContext)) return portfolio!;
            if (owner == typeof(TomasAI.IFM.Application.Storage.EventSourceDb.EventSourceActorDbContext)) return events!;
            throw new InvalidOperationException("Unrelated completion context.");
        }));
        var transactions = new TomasAI.IFM.Application.Storage.EventSourceDb.PostgresEventTransaction(settings,
            defaultQueryTimeout: new(TimeSpan.FromSeconds(5)), timeProvider: clock);
        trades = new(settings, factory, Substitute.For<ISequenceIdGenerator>(), NullLogger<TomasAI.IFM.Framework.Storage.DbProvider>.Instance, clock);
        portfolio = new(settings, NullLogger<TomasAI.IFM.Framework.Storage.DbProvider>.Instance, transactions);
        events = new(settings, factory, NullLogger<TomasAI.IFM.Framework.Storage.DbProvider>.Instance, timeProvider: clock);
        await using var eventDisposal = (IAsyncDisposable)events;
        using var services = new ServiceCollection().AddSingleton<TomasAI.IFM.Application.Storage.IDbContextFactory>(factory)
            .AddSingleton<TomasAI.IFM.Domain.Portfolio.Financial.Repository.IFinancialQueryStore>(
                new TomasAI.IFM.Domain.Portfolio.Financial.Repository.FinancialQueryStore(transactions, timeProvider: clock)).BuildServiceProvider();
        async Task<string> DatabaseFingerprint()
        {
            await using var db = new NpgsqlConnection(TomasAI.IFM.Framework.Storage.Postgres.PostgresObjectDataRepositoryConnection.ResolveHostConnectionString(raw));
            await db.OpenAsync(); await using var transaction = await db.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
            await using var query = new NpgsqlCommand("""
                SET TRANSACTION READ ONLY;
                SELECT json_build_object('Journals',(SELECT json_agg(row_to_json(j) ORDER BY j.journal_id) FROM portfolio_financial.ledger_journal j),
                  'Accounts',(SELECT json_agg(row_to_json(a) ORDER BY a.book_id,a.account_id,a.fund_id) FROM portfolio_financial.ledger_account_balance a),
                  'Capacity',(SELECT json_agg(row_to_json(c) ORDER BY c.portfolio_id,c.scope_kind,c.scope_key,c.measure,c.unit) FROM portfolio_financial.capacity_usage c),
                  'EventHistoryHash',(SELECT md5(string_agg(eventpayload::text,',' ORDER BY eventversion)) FROM public.event_log))::text;
                """, db, transaction);
            var value = (string)(await query.ExecuteScalarAsync())!; await transaction.CommitAsync(); return value;
        }
        var before = await DatabaseFingerprint();
        var reconciler = TomasAI.IFM.Application.Backtesting.RunHost.ReplayFinancialReconciliationComposition.Create(services, ledger, guard, clock);
        var actual = await reconciler.CaptureAndReconcileAsync(financialInput, requireFlat: true, default,
            expectedMarginPerContractUsd: frozen.GetProperty("IntradayFuturesMarginPerContractUsd").GetDecimal(),
            expectedCommissionPerContractSideUsd: frozen.GetProperty("CommissionPerContractSideUsd").GetDecimal(),
            expectedFuturesCashPolicy: frozen.GetProperty("FuturesCashPolicy").GetString());
        Assert.True(actual.Reconciled, string.Join(";", actual.Differences));
        var expectedCount=int.Parse(Environment.GetEnvironmentVariable("IFM_PRESERVED_EXPECTED_CLOSED_TRADES")??"0",System.Globalization.CultureInfo.InvariantCulture);
        var expectedNet=decimal.Parse(Environment.GetEnvironmentVariable("IFM_PRESERVED_EXPECTED_NET_PNL_USD")??"0",System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(expectedCount,0,16);
        Assert.Empty(actual.Differences); Assert.Equal(financialInput.InitialCapitalUsd+expectedNet,actual.LedgerCashUsd); Assert.Equal(actual.LedgerCashUsd, actual.EmulatorCashUsd);
        Assert.Equal(2*expectedCount, actual.BrokerFills); Assert.Equal(expectedCount, actual.EstablishedTrades); Assert.Equal(expectedCount, actual.ClosedTrades);
        Assert.Equal(expectedNet, actual.NetPnlUsd); Assert.Equal(0, actual.OpenPositions);
        if(expectedCount>0)Assert.All(actual.StrategyTrades!,trade=>Assert.NotNull(trade.OpeningWorkflowId));
        if (Environment.GetEnvironmentVariable("IFM_PRESERVED_RESULTS_REPORT") is { Length: > 0 } resultsReport)
        {
            // Explicit failed-run financial observation; this does not upgrade the original run.
            var typed = JsonSerializer.Deserialize<TomasAI.IFM.Application.Backtesting.Control.BacktestingWorkerInvocation>(inv.GetRawText())!;
            var recipe = frozen.GetProperty("FinancialRecipe").Deserialize<ReplayPortfolioFinancialBaselineRecipe>()!;
            var readScope = new TomasAI.IFM.Application.Backtesting.Worker.ResultViews.ReplayResultsReadScope(runId, generation,
                typed.Run.RequestSha256, typed.Run.TargetRegistrySha256, typed.Input.SourceManifestSha256,
                typed.Input.StrategyPresetSha256, recipe.PortfolioId, recipe.FundId, recipe.BookId,
                recipe.ChartIds.Cash, recipe.ChartIds.RealizedPnl, recipe.ChartIds.Expense,
                financialInput.OpeningOperationId, financialInput.InitialCapitalUsd,
                frozen.GetProperty("CommissionPerContractSideUsd").GetDecimal(), recipe.AccountAlias,
                [new(financialInput.ValueDate, cutoff.AddMinutes(-13), cutoff, DailyReturnEligible: false)]);
            var reader = new TomasAI.IFM.Application.Backtesting.Worker.ResultViews.ReplayResultsReader(
                services.GetRequiredService<TomasAI.IFM.Domain.Portfolio.Financial.Repository.IFinancialQueryStore>(),
                portfolio, trades, events, readScope, () => ledger.Snapshot(), () => clock.GetUtcNow());
            var files = new TomasAI.IFM.Application.Backtesting.ResultViews.BacktestingResultsFileStore(
                resultsReport + ".snapshots", runId, generation);
            await using var publisher = new TomasAI.IFM.Application.Backtesting.Worker.ResultViews.ReplayResultsPublisher(reader, files);
            Assert.True(await publisher.PollOnceAsync(default), publisher.LastFailure);
            var observed = await publisher.ReadAsync(null, default); Assert.NotNull(observed);
            var page = TomasAI.IFM.Application.Backtesting.ResultViews.BacktestingResultsDataReader.Positions(observed, "run", "closed");
            Assert.Single(page.Positions);
            Assert.Equal("373", page.Metrics["netPnlUsd"].Value);
            Assert.Equal("375", page.Metrics["grossPnlUsd"].Value);
            Assert.Equal("2", page.Metrics["feesUsd"].Value);
            Assert.Null(page.Metrics["dailyMtmSharpe"].Value);
            var detail = TomasAI.IFM.Application.Backtesting.ResultViews.BacktestingResultsDataReader.Detail(observed, page.Positions[0].PositionId, "run");
            Assert.Equal(2, detail.Fills.Length);
            var artifact = await publisher.RetainQualifiedPrefixAsync(default); Assert.NotNull(artifact);
            Assert.False(observed.Scope.IsTerminal);
            var finalArtifact = await publisher.FinalizeAsync(actual, default); Assert.NotNull(finalArtifact);
            Assert.Null(finalArtifact.Qualifier);
            var finalSnapshot = await publisher.ReadAsync(null, default); Assert.NotNull(finalSnapshot);
            Assert.True(finalSnapshot.Scope.IsTerminal);
            await using var output = new FileStream(resultsReport, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            await JsonSerializer.SerializeAsync(output, new { Scope = "ActualFailedRunReadOnlyFinancialObservation_NotOriginalAcceptance",
                OriginalStatus = terminal.RootElement.GetProperty("Status").GetString(), Artifact = artifact, FinalArtifact = finalArtifact, FinalScope = finalSnapshot.Scope,
                Index = TomasAI.IFM.Application.Backtesting.ResultViews.BacktestingResultsDataReader.Index(observed), Page = page, Detail = detail },
                new JsonSerializerOptions { WriteIndented = true });
        }
        Assert.Equal(before, await DatabaseFingerprint()); Assert.Equal(beforeBytes, await File.ReadAllBytesAsync(ledgerPath));
        Assert.Equal(0, guard.Writes); Assert.Null(clock.ReplayFrameId); Assert.Equal(cutoff, clock.GetUtcNow());
        await File.WriteAllTextAsync(Environment.GetEnvironmentVariable("IFM_GENUINE_FINANCIAL_RECONCILIATION_REPORT")!, JsonSerializer.Serialize(new
        { RunId = runId, Generation = generation, CutoffUtc = cutoff, Report = actual,
            BeforeLedgerSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(beforeBytes)),
            AfterLedgerSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(ledgerPath))),
            BeforeDatabaseSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(before))),
            AfterDatabaseSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(await DatabaseFingerprint()))),
            LedgerWrites = guard.Writes, ActorQueries = false, Scope = expectedCount==0 ? "ActualOwningCompletionReconciler_PreservedJoinedZeroTradeRun_NotThreePolicyRoundTripProof"
                : "ReadOnlyRevalidation_OriginalRunStatusUnchanged_NotRetroactiveOriginalRunPass",
            OriginalRunStatus=terminal.RootElement.GetProperty("Status").GetString(),
            OriginalCompletionSha256=File.Exists(Path.Combine(mutable,"completion-evidence.json")) ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(Path.Combine(mutable,"completion-evidence.json")))) : null }, new JsonSerializerOptions { WriteIndented = true }));
    }

    sealed class NeverWriteStore(IEmulatorLedgerStore inner) : IEmulatorLedgerStore
    {
        internal int Writes;
        public EmulatorLedgerCheckpoint? Load() => inner.Load();
        public void Save(EmulatorLedgerCheckpoint checkpoint) { Writes++; throw new InvalidOperationException("Preserved qualification must never save a ledger."); }
    }

}
