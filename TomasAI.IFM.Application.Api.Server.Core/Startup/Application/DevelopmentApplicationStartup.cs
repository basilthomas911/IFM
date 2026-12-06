using Serilog;
using TomasAI.IFM.Application.Api.Server.Core.Development.Provisioning;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Development;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.Application;

/// <summary>Development business provisioning, invoked exclusively by Application startup.</summary>
public sealed class DevelopmentApplicationStartup(IServiceProvider provider, IHostEnvironment environment, IConfiguration configuration)
{
    public async Task RunAsync(CancellationToken token)
    {
                var workflowOptions = provider.GetRequiredService<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor.IntrinsicTimeStrategyWorkflowOptions>();
                if (environment.IsDevelopment()
                && workflowOptions.ProvisionDevelopmentMarketConditionAssessmentDefaults)
                {
                    var regimeDefaults = await provider
                    .GetRequiredService<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Development.RegimeDiscoveryDefaultProvisioner>()
                    .EnsureAsync(DateTime.UtcNow, "IFM Development startup");
                    Log.Information(
                    "Development Regime Discovery defaults ready: {ExistingProfiles} existing, {PublishedProfiles} published",
                    regimeDefaults.ExistingProfiles,
                    regimeDefaults.PublishedProfiles);
                    var defaults = await provider
                    .GetRequiredService<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Development.MarketConditionAssessmentDefaultProvisioner>()
                    .EnsureAsync(workflowOptions.MarketConditionAssessmentProfileId, DateTime.UtcNow, "IFM Development startup");
                    Log.Information(
                    "Development Market Condition Assessment defaults ready for {MarketProfileId}: {ExistingProfiles} existing, {PublishedProfiles} published, {ReplacedProfiles} replaced",
                    workflowOptions.MarketConditionAssessmentProfileId,
                    defaults.ExistingProfiles,
                    defaults.PublishedProfiles,
                    defaults.ReplacedProfiles);
                }
            var developmentPortfolio = provider.GetRequiredService<DevelopmentTradingPortfolioOptions>();
            if (environment.IsDevelopment()
            && developmentPortfolio.Enabled
            && string.IsNullOrWhiteSpace(configuration["IFM_TEST_ACTOR_DOMAIN"]))
            {
                using var provisioningDeadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
                var provisioner = provider.GetRequiredService<DevelopmentTradingPortfolioProvisioner>();
                await provisioner.EnsureAsync(provisioningDeadline.Token);
                if (Environment.GetCommandLineArgs().Contains("--verify-development-provisioning", StringComparer.Ordinal))
                {
                    var seeder = provider.GetServices<IHostedService>().OfType<DeferredBusinessService>().Select(service => service.Inner).OfType<DevelopmentOptionChainParameterSeeder>().Single();
                    if (!await seeder.EnsureAsync(provisioningDeadline.Token))
                    throw new InvalidOperationException("Development option-chain defaults were not published.");
                    var expected = DevelopmentTradingPortfolioDefaults.OptionCacheProfiles();
                    var database = provider.GetRequiredService<TomasAI.IFM.Application.Storage.IDbContextFactory>();
                    var projectionDeadline = DateTime.UtcNow.AddSeconds(15);
                    while (true)
                    {
                        var persisted = await database.MarketDataDb.ReadPublishedAsync("Development", provisioningDeadline.Token);
                        if (expected.All(profile => persisted.Any(row => row.ParameterSetId == profile.ParameterSetId && row.Hash() == profile.Hash()))) break;
                        if (DateTime.UtcNow >= projectionDeadline) throw new InvalidOperationException("Development option-chain default projection did not complete.");
                        await Task.Delay(100, provisioningDeadline.Token);
                    }
                    Log.Information("Verified three authoritative option-chain profiles in ScyllaDB.");
                    var repeated = await provisioner.EnsureAsync(provisioningDeadline.Token);
                    Log.Information("Development provisioning repeated successfully: {Report}",
                    System.Text.Json.JsonSerializer.Serialize(repeated));
                    provider.GetRequiredService<IHostApplicationLifetime>().StopApplication();
                }
            }

    }
}
