using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Deployment.Identity;
using TomasAI.IFM.Application.Api.Server.Core.Hosting.Contracts;
using TomasAI.IFM.Application.Api.Server.Core.Hosting.Modes;
using TomasAI.IFM.Application.Api.Server.Core.Http.Endpoints;
using TomasAI.IFM.Application.Api.Server.Core.Recovery.Shutdown;
using Serilog;
using SimpleInjector;
using TomasAI.IFM.Application.Storage.PortfolioDb.Schema;
using TomasAI.IFM.Application.Storage.ReferenceDb;
using TomasAI.IFM.Application.Storage.ReferenceDb.Schema;
using TomasAI.IFM.Application.Storage.SecuritiesDb.Schema;
using TomasAI.IFM.Application.Storage.SequenceIdDb.Schema;
using TomasAI.IFM.Application.Storage.MarketDataServiceDb;
using TomasAI.IFM.Application.Storage.MarketDataServiceDb.Schema;
using TomasAI.IFM.Application.Storage.TradePlanDb.Schema;
using TomasAI.IFM.Application.MarketData.OperationsHealth;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Development;
using Microsoft.AspNetCore.OutputCaching;
using TomasAI.IFM.Domain.Supervisor.Shared.ServiceApi;
using TomasAI.IFM.Domain.Supervisor.Shared.Service.Health;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Application.Storage.MarketDataDb.Schema;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;

namespace TomasAI.IFM.Application.Api.Server.Core.Hosting;

/// <summary>Coordinates existing API runtime stages using the built host provider.</summary>
public sealed partial class ApiServerLifecycle : IApiServerLifecycle
{
    public async Task RunAsync(WebApplication app, string[] args, Microsoft.Extensions.Logging.ILogger logger)
    {
        var actorContainer = app.Services.GetRequiredService<SimpleInjector.Container>();
        IApiFatalRecoveryShutdown? fatalRecoveryShutdown = app.Services.GetService<IApiFatalRecoveryShutdown>();

        try
        {
            var deploymentIdentity = app.Services.GetRequiredService<DeploymentIdentityMonitor>()
            .EnsureStartupValid();
            Log.Information("Deployment identity verified: {BuildId}", deploymentIdentity.BuildId);
            if (ApiServerModes.RequiresOfflineFinancialMaintenance(args))
            {
                // Financial maintenance runs from audited plans before trading owners and hosted services start.
                actorContainer.Options.EnableAutoVerification = false;
                app.Services.UseSimpleInjector(actorContainer);
                await ApiServerModes.RunBuiltHostModeAsync(app, args, logger);
                return;
            }
            CoreServiceRegistration.ConfigureRequestPipeline(app, logger);
            ApiOperationalEndpoints.MapOperationalEndpoints(app);
            HistoricalSessionReplay.Active?.MapControlEndpoints(app);
            if (!await ApiServerModes.RunBuiltHostModeAsync(app, args, logger))
            await RunServerAsync(app, args, logger, fatalRecoveryShutdown);
        }
        catch (Exception ex)
        {
            // Readiness must report failures before actor startup as well as failures
            // within it, so callers receive the cause rather than a readiness timeout.
            app.Services.GetRequiredService<TomasAI.IFM.Application.Api.Server.Core.Startup.Actors.ActorRuntimeStartupSignal>()
                .Fail(ex);
            ApiServerProcess.ReportFailure(ex, args, fatalRecoveryShutdown);
        }
        finally
        {
            // Actor projectors own async resources. Dispose them before their cross-wired
            // Microsoft DI dependencies; the synchronous integration wrapper cannot do this.
            await actorContainer.DisposeContainerAsync();
        }
    }
}
