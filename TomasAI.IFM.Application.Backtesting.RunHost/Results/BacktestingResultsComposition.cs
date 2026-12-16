using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.ResultViews;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.Backtesting.Worker.ResultViews;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.PortfolioDb;
using TomasAI.IFM.Application.Storage.TradeDb;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Shared.Storage;

namespace TomasAI.IFM.Application.Backtesting.RunHost.ResultViews;

public static class BacktestingResultsComposition
{
    public static ReplayResultsPublisher Create(IServiceProvider provider, ReplayTimeProvider clock,
        BacktestingWorkerInvocation invocation, ReplayPortfolioFinancialInput input,
        ReplayPortfolioFinancialBaselineRecipe recipe, decimal commissionPerSide,
        BacktestingResultSession[] sessions, Func<FrameworkAccountSnapshot> broker)
    {
        var calendar = provider.GetRequiredService<TomasAI.IFM.Application.MarketData.Contracts.Historical.IMarketSessionCalendar>();
        sessions = sessions.Select(session =>
        {
            var exchange = calendar.GetSession(session.ValueDate);
            return session with { DailyReturnEligible = session.StartUtc <= exchange.StartUtc && session.EndExclusiveUtc >= exchange.EndUtc };
        }).ToArray();
        var original = provider.GetRequiredService<IDbConnectionSettings>();
        PostgresDatabaseIdentity.RequireSamePhysicalDatabase(original, PortfolioDbContext.PortfolioDbConnection, TradeDbContext.TradeDbConnection);
        PostgresDatabaseIdentity.RequireSamePhysicalDatabase(original, PortfolioDbContext.PortfolioDbConnection, EventSourceActorDbContext.EventSourceActorDbConnection);
        var connection = new NpgsqlConnectionStringBuilder(original[PortfolioDbContext.PortfolioDbConnection].ConnectionString)
        {
            ApplicationName = "IFM.Backtesting.ReadonlyResults", MaxPoolSize = 2, MinPoolSize = 0, CommandTimeout = 2,
            Options = "-c default_transaction_read_only=on -c statement_timeout=1500 -c lock_timeout=1500"
        };
        var settings = new DbConnectionSettings();
        foreach (var name in new[] { PortfolioDbContext.PortfolioDbConnection, TradeDbContext.TradeDbConnection, EventSourceActorDbContext.EventSourceActorDbConnection })
            settings.Add(name, connection.ConnectionString, "System.Data.Postgres");
        var logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger<DbProvider>();
        var timeout = new PostgresQueryTimeout(TimeSpan.FromMilliseconds(1500), TimeSpan.FromMilliseconds(1500));
        var transactions = new PostgresEventTransaction(settings, defaultQueryTimeout: timeout, timeProvider: clock);
        var owners = new Dictionary<Type, object>();
        var factory = new DbContextFactory(new DbContextResolver(type => owners.TryGetValue(type.GenericTypeArguments.Single(), out var owner)
            ? owner : throw new InvalidOperationException("Results observer requested an unrelated owning context.")));
        var portfolio = new PortfolioDbContext(settings, logger, transactions);
        var trade = TradeDbContextExtensions.CreateObserver(settings, factory, provider.GetRequiredService<ISequenceIdGenerator>(), logger, clock, timeout);
        var events = new EventSourceActorDbContext(settings, factory, logger, timeProvider: clock);
        owners.Add(typeof(PortfolioDbContext), portfolio); owners.Add(typeof(TradeDbContext), trade); owners.Add(typeof(EventSourceActorDbContext), events);
        var readScope = new ReplayResultsReadScope(invocation.Run.Id.Value, invocation.Run.Generation,
            invocation.Run.RequestSha256, invocation.Run.TargetRegistrySha256, invocation.Input.SourceManifestSha256,
            invocation.Input.StrategyPresetSha256, recipe.PortfolioId, recipe.FundId, recipe.BookId,
            recipe.ChartIds.Cash, recipe.ChartIds.RealizedPnl, recipe.ChartIds.Expense, input.OpeningOperationId,
            input.InitialCapitalUsd, commissionPerSide, input.Baseline.Ledger.Book!.ExecutionAccountReference, sessions);
        var reader = new ReplayResultsReader(new FinancialQueryStore(transactions, timeProvider: clock), portfolio, trade, events,
            readScope, broker, () => clock.GetUtcNow(),
            provider.GetService<IReplaySingleActorTradeSource>() is ReplaySingleActorTradeSource single ? single.WithEvents(events) : null);
        return new(reader, new BacktestingResultsFileStore(Path.Combine(invocation.MutableDirectory, "readonly-results"),
            invocation.Run.Id.Value, invocation.Run.Generation), async () =>
            {
                foreach (var owner in owners.Values)
                    if (owner is IAsyncDisposable disposable) await disposable.DisposeAsync().ConfigureAwait(false);
            });
    }
}
