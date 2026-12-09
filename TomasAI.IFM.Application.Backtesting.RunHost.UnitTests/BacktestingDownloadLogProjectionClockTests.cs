using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NSubstitute;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.MarketDataDb;
using TomasAI.IFM.Application.Storage.MarketDataDb.Schema;
using TomasAI.IFM.Domain.MarketData.Shared.DownloadLog;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.MarketCondition.Model;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.Storage;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SimpleInjector;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

/// <summary>Actual enlisted PostgreSQL projection and coverage guards; no actors, providers or orders.</summary>
[Collection("Calendar projection owning database")]
public sealed class BacktestingDownloadLogProjectionClockTests
{
    sealed class IsolatedPostgresFactAttribute : FactAttribute
    {
        public IsolatedPostgresFactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("IFM_POSTGRES_EVENTSOURCE_TEST_CONNECTION")))
                Skip = "Requires an explicitly provisioned isolated Backtesting PostgreSQL database.";
        }
    }

    sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    static async Task<(MarketDataDbContext Market, PostgresEventTransaction Transactions)> OpenAsync(TimeProvider? clock = null)
    {
        var raw = Environment.GetEnvironmentVariable("IFM_POSTGRES_EVENTSOURCE_TEST_CONNECTION")!;
        var connection = new NpgsqlConnectionStringBuilder(raw);
        if (Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") != "Backtesting" ||
            connection.Host != "127.0.0.1" || connection.Port != 15432 ||
            !connection.Database!.StartsWith("ifm_backtest_", StringComparison.Ordinal))
            throw new InvalidOperationException("Only an explicitly isolated Backtesting database is permitted.");
        var settings = new DbConnectionSettings();
        settings.Add(MarketDataDbContext.MarketDataDbConnection, raw, "System.Data.Postgres");
        settings.Add(EventSourceActorDbContext.EventSourceActorDbConnection, raw, "System.Data.Postgres");
        MarketDataDbContext? market = null;
        var factory = new DbContextFactory(new DbContextResolver(_ => market!));
        market = new(settings, factory, Substitute.For<ISequenceIdGenerator>(), NullLogger<DbProvider>.Instance,
            timeProvider: clock);
        var transactions = new PostgresEventTransaction(settings);
        await transactions.ExecuteAsync(async (db, token) =>
        {
            await db.ExecuteAsync(MarketDataSchemaDb.CreateStatement, [], token);
            return true;
        });
        return (market, transactions);
    }

    static MarketDataDownloadOutcome Outcome(DateTime finished) => new()
    {
        Dataset = MarketDataDownloadDataset.EconomicCalendar, Provider = "FMP", Scope = "US",
        ValueDate = DateOnly.FromDateTime(finished), ImportCommandId = Guid.NewGuid(),
        SourceTerminalEventId = Guid.NewGuid(), RequestedAtUtc = finished.AddSeconds(-1),
        StartedAtUtc = finished.AddSeconds(-1), FinishedAtUtc = finished,
        Status = MarketDataDownloadStatus.Completed, DownloadedRecordCount = 28, PersistedRecordCount = 28,
        ElapsedMilliseconds = 1000
    };

    static async Task ProjectAsync(MarketDataDbContext market, PostgresEventTransaction transactions,
        MarketDataDownloadOutcome outcome) => await transactions.ExecuteAsync(async (db, token) =>
    {
        await market.ProjectDownloadLogAsync(db, outcome, MarketDataDownloadOutcome.LoggingCommandId(outcome.ImportCommandId),
            outcome.ComputeHash(), token);
        return true;
    });

    static async Task<MarketDataDownloadLogReadModel> ReadAsync(MarketDataDbContext market, MarketDataDownloadOutcome outcome)
    {
        var result = await market.GetMarketDataDownloadLogAsync(new(outcome.Dataset, outcome.Provider, outcome.Scope, outcome.ValueDate),
            new(outcome.RequestedAtUtc, outcome.ImportCommandId));
        return Assert.IsType<MarketDataDownloadLogReadModel>(result.Attempt);
    }

    [IsolatedPostgresFact, Trait("Category", "SelfContained")]
    public async Task EnlistedHistoricalProjectionUsesBoundClockAndPreservesOriginalProviderFacts()
    {
        var at = DateTimeOffset.Parse("2026-11-04T14:30:00Z");
        var (market, transactions) = await OpenAsync(new Clock(at));
        var outcome = Outcome(DateTime.Parse("2026-11-04T13:13:41.885Z").ToUniversalTime());
        await ProjectAsync(market, transactions, outcome);
        var row = await ReadAsync(market, outcome);
        Assert.Equal(at.UtcDateTime, row.ProjectedAtUtc);
        Assert.Equal(outcome, row.Outcome);
        Assert.Equal(outcome.ComputeHash(), row.PayloadSha256);
        var evidence = await MarketConditionCalendarCoverage.CaptureAsync(new Queries(market), at.UtcDateTime, 0, 0, default);
        Assert.True(evidence.CoverageConfirmed);
    }

    [IsolatedPostgresFact, Trait("Category", "SelfContained")]
    public async Task DefaultDevelopmentClockRemainsPhysicalUtc()
    {
        var (market, transactions) = await OpenAsync();
        var outcome = Outcome(DateTime.SpecifyKind(new DateTime(2026, 10, 4, 13, 0, 0), DateTimeKind.Utc));
        var before = TimeProvider.System.GetUtcNow().UtcDateTime.AddMilliseconds(-1);
        await ProjectAsync(market, transactions, outcome);
        var row = await ReadAsync(market, outcome);
        Assert.InRange(row.ProjectedAtUtc, before, TimeProvider.System.GetUtcNow().UtcDateTime);
        Assert.Equal(outcome, row.Outcome);
    }

    [IsolatedPostgresFact, Trait("Category", "SelfContained")]
    public async Task FutureProviderOutcomeIsNotBackdatedOrAcceptedAsAvailableCoverage()
    {
        var at = DateTimeOffset.Parse("2026-09-04T14:30:00Z");
        var (market, transactions) = await OpenAsync(new Clock(at));
        var outcome = Outcome(at.AddMinutes(1).UtcDateTime);
        await ProjectAsync(market, transactions, outcome);
        var row = await ReadAsync(market, outcome);
        Assert.Equal(at.UtcDateTime, row.ProjectedAtUtc);
        Assert.Equal(outcome.FinishedAtUtc, row.Outcome.FinishedAtUtc);
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await MarketConditionCalendarCoverage.CaptureAsync(new Queries(market), at.UtcDateTime, 0, 0, default));
    }

    [IsolatedPostgresFact, Trait("Category", "SelfContained")]
    public async Task ProjectionRollsBackWithItsOwningTransaction()
    {
        var at = DateTimeOffset.Parse("2026-08-04T14:30:00Z");
        var (market, transactions) = await OpenAsync(new Clock(at));
        var outcome = Outcome(at.AddMinutes(-1).UtcDateTime);
        await Assert.ThrowsAsync<InvalidOperationException>(() => transactions.ExecuteAsync<bool>(async (db, token) =>
        {
            await market.ProjectDownloadLogAsync(db, outcome, MarketDataDownloadOutcome.LoggingCommandId(outcome.ImportCommandId),
                outcome.ComputeHash(), token);
            throw new InvalidOperationException("Intentional isolated transaction rollback.");
        }));
        var result = await market.GetMarketDataDownloadLogAsync(new(outcome.Dataset, outcome.Provider, outcome.Scope, outcome.ValueDate),
            new(outcome.RequestedAtUtc, outcome.ImportCommandId));
        Assert.Null(result.Attempt);
    }

    [IsolatedPostgresFact, Trait("Category", "SelfContained")]
    public async Task ActualCoreComposedFactoryProjectsWithTheSameRegisteredReplayClock()
    {
        var at = DateTimeOffset.Parse("2026-07-04T14:30:00Z");
        var clock = new Clock(at);
        var (_, transactions) = await OpenAsync(clock);
        // Construct the same two-container registration used by ReplayApplicationHost;
        // neither hosted services, application startup nor providers are started.
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            { EnvironmentName = "Test", ContentRootPath = "C:/repos/IFM/TomasAI.IFM.Application.Api.Server" });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Storage:PostgresConnection"] = Environment.GetEnvironmentVariable("IFM_POSTGRES_EVENTSOURCE_TEST_CONNECTION"),
            ["ConnectionStrings:TradeTickQuoteDbConnection"] = "Contact Points=127.0.0.1;Port=19042;Default Keyspace=unused_projection_clock_fixture",
            ["AppSettings:Fmp:Enabled"] = "false", ["MarketDataHost:Enabled"] = "true",
            ["Telemetry:Logs:Enabled"] = "false", ["Telemetry:Metrics:Enabled"] = "false",
            ["Logging:File:Path"] = Path.Combine(Path.GetTempPath(), "ifm-calendar-clock-tests", Guid.NewGuid().ToString("N"), "registration-.log")
        });
        CoreServiceRegistration.ConfigureApiServer(builder, out var logger);
        builder.Services.AddSingleton<TimeProvider>(clock);
        CoreServiceRegistration.RegisterServices(builder.Services, builder.Configuration, logger, builder.Environment, clock);
        await using var application = builder.Build();
        var container = application.Services.GetRequiredService<Container>();
        container.Options.EnableAutoVerification = false; // This test resolves only owning storage, never actors. 
        application.Services.UseSimpleInjector(container);
        _ = container.GetInstance<TomasAI.IFM.Shared.Storage.IObjectRepository<MarketDataDbContext>>();
        var factory = application.Services.GetRequiredService<IDbContextFactory>();
        var market = Assert.IsType<MarketDataDbContext>(factory.MarketDataDb);
        Assert.Same(clock, application.Services.GetRequiredService<TimeProvider>());
        Assert.Same(clock, container.GetInstance<TimeProvider>());
        var outcome = Outcome(at.AddMinutes(-1).UtcDateTime);
        await ProjectAsync(market, transactions, outcome);
        Assert.Equal(at.UtcDateTime, (await ReadAsync(market, outcome)).ProjectedAtUtc);
        await container.DisposeAsync();
    }

    sealed class Queries(MarketDataDbContext market) : IDownloadLogQueryApi
    {
        public async ValueTask<ServiceResult<MarketDataDownloadHistoryResult>> GetHistoryAsync(MarketDataDownloadPartition partition,
            int pageSize = 100, MarketDataDownloadCursor? cursor = null, CancellationToken cancellationToken = default)
            => new(await market.GetMarketDataDownloadHistoryAsync(partition, pageSize, cursor, cancellationToken));
        public ValueTask<ServiceResult<MarketDataDownloadLogResult>> GetAttemptAsync(MarketDataDownloadPartition partition,
            MarketDataDownloadCursor attempt, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<ServiceResult<MarketDataDownloadStatusResult>> GetStatusAsync(MarketDataDownloadPartition partition,
            Guid? requiredImportCommandId = null, MarketDataDownloadCursor? cursor = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}

[CollectionDefinition("Calendar projection owning database", DisableParallelization = true)]
public sealed class CalendarProjectionOwningDatabaseCollection;


