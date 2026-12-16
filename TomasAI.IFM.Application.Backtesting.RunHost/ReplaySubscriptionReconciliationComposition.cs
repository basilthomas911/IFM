using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Reset;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.MarketData.Subscriptions.Persistence;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.MarketDataServiceDb;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Framework.Storage.Postgres;
using TomasAI.IFM.Application.Storage.TradeDb;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Worker.ResultViews;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Uses the same intent singleton as real business realization and the
/// actual run-owned database contexts. No independently empty/default store can qualify.</summary>
public sealed class ReplaySubscriptionReconciliationComposition
{
    readonly ReplaySubscriptionReconciliation reader;
    readonly IDbContextFactory contexts;
    readonly string connection;
    readonly BacktestingRunTargets targets;
    readonly ReplayEsMarketDataOwner market;
    readonly IReplaySingleActorTradeSource? singleActor;
    readonly EsDailyPaperOwner? executionOwner;

    public ReplaySubscriptionReconciliationComposition(IServiceProvider provider, ReplayEsMarketDataOwner market,
        BacktestingRunTargets targets)
    {
        this.targets = targets;
        this.market=market;
        singleActor=provider.GetService<IReplaySingleActorTradeSource>();
        if(singleActor is not null)executionOwner=provider.GetRequiredService<EsDailyPaperOwner>();
        var intent = provider.GetRequiredService<IDurableSubscriptionIntentStore>();
        if (!market.UsesSubscriptionIntentStore(intent))
            throw new InvalidOperationException("BACKTEST.SUBSCRIPTIONS.BUSINESS_STORE_IDENTITY_MISMATCH");
        contexts = provider.GetRequiredService<IDbContextFactory>();
        RequireBusinessPersistence(provider, intent);
        var settings = provider.GetRequiredService<IDbConnectionSettings>();
        PostgresDatabaseIdentity.RequireSamePhysicalDatabase(settings, MarketDataServiceDbContext.MarketDataServiceDbConnection,
            EventSourceActorDbContext.EventSourceActorDbConnection);
        PostgresDatabaseIdentity.RequireSamePhysicalDatabase(settings, MarketDataServiceDbContext.MarketDataServiceDbConnection,
            TradeDbContext.TradeDbConnection);
        connection = settings[MarketDataServiceDbContext.MarketDataServiceDbConnection].ConnectionString;
        var actual = new NpgsqlConnectionStringBuilder(connection);
        if (actual.Host is not ("127.0.0.1" or "localhost") || actual.Port != 15432
            || actual.Database != targets.PostgresDatabase)
            throw new InvalidOperationException("BACKTEST.SUBSCRIPTIONS.DATABASE_NOT_RUN_OWNED");
        reader = new(intent, provider.GetRequiredService<ICommittedBusinessEventJournal>(), CommittedCompositionSubscriptionSource.EventNames);
    }

    internal static void RequireBusinessPersistence(IServiceProvider provider, IDurableSubscriptionIntentStore intent)
    {
        var persistence = provider.GetRequiredService<MarketDataServiceDbContext>();
        if (intent is not DurableSubscriptionIntentStore durable || !durable.UsesPersistence(persistence))
            throw new InvalidOperationException("BACKTEST.SUBSCRIPTIONS.BUSINESS_PERSISTENCE_IDENTITY_MISMATCH");
    }

    public async Task<ReplaySubscriptionReconciliationEvidence> CaptureAsync(ReplayFinancialReconciliationReport financial,
        bool requireFlat, CancellationToken token)
    {
        // Verify the actual connected server, not only a string claiming a target.
        await using var database = new PostgresObjectDataRepositoryConnection().As<NpgsqlConnection>(new NpgsqlConnectionStringBuilder(connection)
        { Options = "-c default_transaction_read_only=on -c statement_timeout=1500", ApplicationName = "IFM.Backtesting.FinalSubscriptions" }.ConnectionString);
        await database.OpenAsync(token).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT current_database(), current_user", database);
        await using var row = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
        if (!await row.ReadAsync(token).ConfigureAwait(false) || row.GetString(0) != targets.PostgresDatabase || row.GetString(1) != targets.RuntimePrincipal)
            throw new InvalidOperationException("BACKTEST.SUBSCRIPTIONS.CONNECTED_TARGET_MISMATCH");
        if(singleActor is not null)
        {
            var native=market.CaptureCompletedNativeSession();
            if(native.RunId != targets.Identity.RunId || native.Generation != targets.Identity.Generation)
                throw new InvalidOperationException("BACKTEST.SUBSCRIPTIONS.NATIVE_TARGET_MISMATCH");
            var proof=executionOwner!.ReplayEvidence ?? throw new InvalidOperationException("BACKTEST.SUBSCRIPTIONS.EXECUTION_EVIDENCE_MISSING");
            var trades=await singleActor.ReadAsync(native.EndExclusiveUtc,token).ConfigureAwait(false);
            var coverage=ReplaySingleActorSubscriptionCoverage.Capture(native,proof,trades,financial.EstablishedTrades,financial.ClosedTrades);
            var workflows=trades.Select(x => "IntrinsicTimeWorkflow:"+x.OpeningWorkflowId.ToString("N")).Distinct().ToArray();
            // Workflow leases remain ordinary durable business authority. Orders and positions are owned by the authenticated single actor.
            var audit=await reader.CaptureAsync(workflows,0,requireFlat,token).ConfigureAwait(false);
            var differences=audit.Summary.Differences.Concat(coverage.Differences).ToArray();
            return audit with { Summary=audit.Summary with { Version=2,Reconciled=differences.Length==0,Differences=differences,SingleActorExecution=coverage } };
        }
        var expected = new HashSet<string>(StringComparer.Ordinal);
        foreach (var proof in financial.StrategyTrades ?? [])
        {
            var id = TradeEntityId.Parse(proof.TradeId);
            var trade = await contexts.TradeDb.GetEstablishedTradeAsync(id, token).ConfigureAwait(false);
            // Missing lineage remains a failed proof; it must not prevent the
            // failed run's original chart/archive evidence from being retained.
            if (proof.OpeningWorkflowId is not {} workflow || workflow == Guid.Empty || trade is null
                || trade.Id != id || trade.ExecutionAttemptId == Guid.Empty) continue;
            expected.Add("IntrinsicTimeWorkflow:" + workflow.ToString("N"));
            expected.Add("TradeOrder:" + new OrderExecutionId(new(id.PortfolioId, id.FundId, id.OrderId), trade.ExecutionAttemptId).Format());
            expected.Add("TradePosition:" + StrategyPositionId.Create(id, trade.StrategyKind).Format());
        }
        return await reader.CaptureAsync(expected.ToArray(), financial.EstablishedTrades, requireFlat, token).ConfigureAwait(false);
    }
}
