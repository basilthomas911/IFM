using TomasAI.IFM.Domain.Reference.Repository;
using TomasAI.IFM.Application.Storage.TradeTickQuoteDb.Schema;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Actors;
using TomasAI.IFM.Application.Storage.ConfigurationDb.Schema;
using TomasAI.IFM.Application.Storage.EventSourceDb.Schema;
using TomasAI.IFM.Application.Storage.MarketDataDb.Schema;
using TomasAI.IFM.Application.Storage.MarketDataServiceDb.Schema;
using TomasAI.IFM.Application.Storage.PortfolioDb.Schema;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Application.Storage.ReferenceDb.Schema;
using TomasAI.IFM.Application.Storage.ReferenceDb;
using TomasAI.IFM.Application.Storage.SecuritiesDb.Schema;
using TomasAI.IFM.Application.Storage.SequenceIdDb.Schema;
using TomasAI.IFM.Application.Storage.SystemAdminDb.Schema;
using TomasAI.IFM.Application.Storage.TradeDb.Schema;
using TomasAI.IFM.Application.Storage.TradePlanDb.Schema;
using TomasAI.IFM.Domain.Reference.StrategyCatalog;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.Schema;

/// <summary>Runs explicit deployment-time schema and catalog initialization.</summary>
public sealed class ApplicationSchemaInitializer(
    IServiceProvider services,
    StartupOrchestrationOptions options,TomasAI.IFM.Shared.Workloads.StorageWorkloadSelection? storageSelection=null,
    TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy? workload=null,TimeProvider? clock=null)
{
    /// <summary>Creates every canonical schema and applies idempotent catalog initialization.</summary>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var requiresScylla=storageSelection?.RequiresScylla!=false;
        if(!requiresScylla&&storageSelection?.UsesNormalFileArchive!=true&&(workload?.Profile!=TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy.DailyFuturesProfile
            ||clock is not TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity))
            throw new InvalidOperationException("Authenticated raw-file schema ownership requires an explicit Daily futures replay clock.");
        // Native domain outboxes and receipts reference the authoritative event log.
        await services.GetRequiredService<EventSourceSchemaDb>().CreateAllAsync().ConfigureAwait(false);
        await services.GetRequiredService<TradeSchemaDb>().CreateAsync(["emulator_scenario_quarantine_registry"], cancellationToken).ConfigureAwait(false);
        var initializers = new Func<Task>[]
        {
            services.GetRequiredService<TradeSchemaDb>().CreateAllAsync,
            services.GetRequiredService<TomasAI.IFM.Application.Storage.ScheduledTaskDb.Schema.ScheduledTaskSchemaDb>().CreateAllAsync,
            services.GetRequiredService<TradePlanSchemaDb>().CreateAllAsync,
            services.GetRequiredService<PortfolioSchemaDb>().CreateAllAsync,
            services.GetRequiredService<ReferenceSchemaDb>().CreateAllAsync,
            services.GetRequiredService<SequenceIdSchemaDb>().CreateAllAsync,
            services.GetRequiredService<MarketDataSchemaDb>().CreateAllAsync,
            services.GetRequiredService<MarketDataServiceSchemaDb>().CreateAllAsync,
            services.GetRequiredService<SecuritiesSchemaDb>().CreateAllAsync,
            services.GetRequiredService<SystemAdminSchemaDb>().CreateAllAsync,
            services.GetRequiredService<ConfigurationSchemaDb>().CreateAllAsync
        };
        var selectedInitializers=requiresScylla?initializers.Append(services.GetRequiredService<TradeTickQuoteSchemaDb>().CreateAllAsync).ToArray():initializers;
        await Parallel.ForEachAsync(
            selectedInitializers,
            new ParallelOptions
            {
                CancellationToken = cancellationToken,
                MaxDegreeOfParallelism = options.MaximumSchemaInitializationConcurrency
            },
            async (initialize, token) =>
            {
                token.ThrowIfCancellationRequested();
                await initialize().ConfigureAwait(false);
            }).ConfigureAwait(false);
        // Additive snapshot tables share trade's namespace. Apply only after its
        // canonical initializer has completed, avoiding concurrent namespace DDL.
        await services.GetRequiredService<TomasAI.IFM.Application.Storage.EsDailySnapshot.EsDailySnapshotSchemaDb>().CreateAllAsync().ConfigureAwait(false);
        // PortfolioSchemaDb creates the same financial namespace/tables used
        // by this transactional registration. IF NOT EXISTS is not concurrency
        // control for fresh PostgreSQL namespaces or relation types.
        await services.GetRequiredService<PortfolioFinancialSchema>()
            .InitializeAsync(cancellationToken).ConfigureAwait(false);
        await services.GetRequiredService<TradeStrategyFamilyBootstrapper>().EnsureV1Async();
        await services.GetRequiredService<StrategyCatalogMigration>().EnsureAsync();
    }
}
