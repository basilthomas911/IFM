using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.MarketDataDb;
using TomasAI.IFM.Application.Storage.PortfolioDb;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Shared.Storage;

namespace TomasAI.IFM.Application.Backtesting.RunHost.Charts;

public static class BacktestingChartComposition
{
    /// <summary>A separate read-only PostgreSQL pool, bounded to two connections.
    /// It cannot borrow the actor writer pool or commit accidental mutations.</summary>
    public static IBacktestingChartProjectionReader CreateReader(IServiceProvider provider, ReplayTimeProvider clock,
        ReplayPortfolioFinancialBaselineRecipe recipe, DateOnly firstDate, Func<FrameworkAccountSnapshot> broker,
        Func<BacktestingChartReadContext?> currentSession,ReplayVxRecording? vxHistory=null)
    {
        var original = provider.GetRequiredService<IDbConnectionSettings>();
        var connection = new NpgsqlConnectionStringBuilder(original[MarketDataDbContext.MarketDataDbConnection].ConnectionString)
        { ApplicationName = "IFM.Backtesting.ReadonlyCharts", MaxPoolSize = 2, MinPoolSize = 0, CommandTimeout = 2,
            Options = "-c default_transaction_read_only=on -c statement_timeout=1500" };
        var settings = new DbConnectionSettings();
        foreach (var name in new[] { MarketDataDbContext.MarketDataDbConnection, PortfolioDbContext.PortfolioDbConnection,
            EventSourceActorDbContext.EventSourceActorDbConnection }) settings.Add(name, connection.ConnectionString, "System.Data.Postgres");
        var logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger<DbProvider>();
        MarketDataDbContext? market = null;
        var factory = new DbContextFactory(new DbContextResolver(type => type.GenericTypeArguments is [var item] && item == typeof(MarketDataDbContext)
            ? market! : throw new InvalidOperationException("Chart reader requested an unrelated owning context.")));
        market = new(settings, factory, provider.GetRequiredService<ISequenceIdGenerator>(), logger, clock,
            provider.GetRequiredService<TomasAI.IFM.Application.MarketData.Contracts.Historical.IMarketSessionCalendar>());
        var transactions = new PostgresEventTransaction(settings, defaultQueryTimeout: new PostgresQueryTimeout(TimeSpan.FromMilliseconds(1500), TimeSpan.FromMilliseconds(1500)), timeProvider: clock);
        var portfolio = new PortfolioDbContext(settings, logger, transactions);
        var finance = new BacktestingFinancialChartReader(new FinancialQueryStore(transactions, timeProvider: clock), portfolio,
            new FinancialReadScope { PortfolioId = recipe.PortfolioId, FundId = recipe.FundId,
                Access = new("Backtesting read-only chart observer", ["PortfolioAdministrator"]) }, firstDate, recipe.BookId,
            recipe.ChartIds.Cash, recipe.ChartIds.RealizedPnl, recipe.ChartIds.Expense, broker, () => clock.GetUtcNow());
        return new BacktestingMarketChartProjectionReader(market, async (context, token) =>
        {
            var before = currentSession();
            var observation = await finance.ReadAsync(context.LogicalUtc, token).ConfigureAwait(false);
            var after = currentSession(); var actualEnd = clock.GetUtcNow();
            bool Matches(BacktestingChartReadContext? candidate) => candidate is not null
                && candidate.RunId == clock.Identity.RunId && candidate.Generation == clock.Identity.Generation
                && candidate.WorkerGeneration == clock.WorkerGenerationId && candidate.SessionEpoch != Guid.Empty
                && candidate.RunId == context.RunId && candidate.Generation == context.Generation
                && candidate.WorkerGeneration == context.WorkerGeneration && candidate.SessionEpoch == context.SessionEpoch
                && candidate.Contract == context.Contract && candidate.ValueDate == context.ValueDate
                && candidate.ValueDate == TomasAI.IFM.Domain.MarketData.Shared.FuturesTradingValueDate.GetOperational(actualEnd);
            return observation with { CurrentSession = Matches(before) && Matches(after) && observation.AsOfUtc <= actualEnd
                ? after! with { LogicalUtc = actualEnd } : null };
        }, finance.ResetHistory,(contract,date) => provider.GetRequiredService<SimpleInjector.Container>()
            .GetInstance<TomasAI.IFM.Application.MarketData.MarketOutlook.IMarketOutlookHotCache>()
            .TryGetCurrent(new(contract,date),out var outlook) ? outlook : null,vxHistory);
    }
}
