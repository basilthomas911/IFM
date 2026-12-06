using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Order.Broker.Query.Model;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.Application;

/// <summary>Business projection restoration and parameter migration, never pre-bootstrap work.</summary>
public sealed class ApplicationBusinessPreparation(IServiceProvider provider, ILogger<ApplicationBusinessPreparation> logger)
{
    public async Task RunAsync(CancellationToken token)
    {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(TimeSpan.FromSeconds(30));
                var container = provider.GetRequiredService<SimpleInjector.Container>();
                var store = container.GetInstance<IBrokerOrderReadStore>();
                var rebuilder = new BrokerOrderReadModelRebuilder(provider.GetRequiredService<IPostgresEventTransaction>());
                var restored = await rebuilder.RebuildAsync(store, deadline.Token);
                logger.LogInformation("Restored {Count} broker-order definitions from committed snapshots.", restored);
                var storage = provider.GetRequiredService<TomasAI.IFM.Application.Storage.IDbContextFactory>().MarketDataDb;
                while (await storage.ReadUnprojectedHistoricalDataLoadsAsync(token) is { Count: > 0 } legacy)
                    foreach (var checkpoint in legacy)
                        await storage.BackfillHistoricalAnalyticsProgressAsync(
                            TomasAI.IFM.Application.MarketData.Contracts.Historical.HistoricalAnalyticsDiagnosticsProjection.From(checkpoint),
                            token);
                var migratedParameters = await provider.GetRequiredService<TomasAI.IFM.Domain.Reference.ParameterSets.Migration.ParameterCatalogMigrationService>()
                    .ExecuteAsync(token);
                logger.LogInformation("Typed parameter catalog migration completed: {SourceFacts} source facts replayed", migratedParameters);
    }
}
