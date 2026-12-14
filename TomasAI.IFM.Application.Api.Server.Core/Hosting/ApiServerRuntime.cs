using TomasAI.IFM.Application.Api.Server.Core.Actors.Registration;
using TomasAI.IFM.Application.Api.Server.Core.Hosting.ServerManager;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Development.Provisioning;
using TomasAI.IFM.Application.Api.Server.Core.Hosting.Modes;
using TomasAI.IFM.Application.Api.Server.Core.Messaging.JetStream;
using TomasAI.IFM.Application.Api.Server.Core.Recovery.Shutdown;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Actors;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Schema;
using Serilog;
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
using TomasAI.IFM.Application.Storage.EventSourceDb.Schema;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Order.Broker.Query.Model;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;

namespace TomasAI.IFM.Application.Api.Server.Core.Hosting;

public sealed partial class ApiServerLifecycle
{
    static async Task RunServerAsync(WebApplication app, string[] args, Microsoft.Extensions.Logging.ILogger logger, IApiFatalRecoveryShutdown? fatalRecoveryShutdown)
    {
        DevelopmentExecutionProjectionRecovery.Map(app);
        if (EventLogQualification.Active is { } qualification)
        {

            await app.Services.GetRequiredService<ApplicationSchemaInitializer>()
                .InitializeAsync(CancellationToken.None);
            await qualification.InitializeCandidateAsync(CancellationToken.None);
        }

        var preflightFailures = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
        // PostgreSQL can race on CREATE SCHEMA IF NOT EXISTS when the namespace
        // does not exist yet. Only these table steps share the prerequisite.
        var marketDataNamespace = RunPreflightAsync("Market Data namespace", async () =>
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(app.Lifetime.ApplicationStopping);
            deadline.CancelAfter(TimeSpan.FromSeconds(30));
            await app.Services.GetRequiredService<MarketDataSchemaDb>().EnsureNamespaceAsync(deadline.Token)
                .ConfigureAwait(false);
        });
        await Task.WhenAll(
            marketDataNamespace,

            RunPreflightAsync("Aggregate checkpoint schema", async () =>
            {
                using var schemaDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                await app.Services.GetRequiredService<EventSourceSchemaDb>()
                    .EnsureAggregateCheckpointSchemaAsync(schemaDeadline.Token);
                await app.Services.GetRequiredService<EventSourceSchemaDb>()
                    .CreateAsync(["actor_stream_catalog_index"], schemaDeadline.Token);
            }),
            RunPreflightAsync("Recovery schema", async () =>
            {
                // Normal startup does not run full deployment schema initialization. Recovery readers
                // must have their additive operational table before any hosted services start.
                using (var recoverySchemaDeadline = new CancellationTokenSource(TimeSpan.FromMinutes(2)))
                    await app.Services.GetRequiredService<TomasAI.IFM.Application.Storage.TradeDb.Schema.TradeSchemaDb>()
                        .CreateAsync(["live_feed_recovery", "intrinsic_time_strategy_signal_queue", "intrinsic_time_strategy_updates_queue", "position_eod_recovery"], recoverySchemaDeadline.Token);
            }),
            RunPreflightAsync("Emulator quarantine projection schema", async () =>
            {
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                await app.Services.GetRequiredService<TomasAI.IFM.Application.Storage.TradeDb.Schema.TradeSchemaDb>()
                    .CreateAsync(["emulator_scenario_quarantine"], deadline.Token);
                await app.Services.GetRequiredService<TradePlanSchemaDb>()
                    .CreateAsync(["emulator_scenario_quarantine"], deadline.Token);
            }),
            RunPreflightAsync("Automatic iron-condor exit intent schema", async () =>
            {
                using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(30));
                await app.Services.GetRequiredService<TomasAI.IFM.Application.Storage.TradePlanDb.Schema.TradePlanSchemaDb>()
                    .CreateAsync(["iron_condor_exit_intent"],deadline.Token);
            }),
            RunPreflightAsync("Market Data recovery log schema", async () =>
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(app.Lifetime.ApplicationStopping);
                deadline.CancelAfter(TimeSpan.FromSeconds(30));
                await app.Services.GetRequiredService<TomasAI.IFM.Application.Storage.MarketDataServiceDb.Schema.MarketDataServiceSchemaDb>()
                    .CreateAsync(["market_data_service", "marketdata_recovery_log"], deadline.Token)
                    .ConfigureAwait(false);
            }),
            RunPreflightAsync("Scheduler schema", async () =>
            {
                if (app.Services.GetService<TomasAI.IFM.Application.Storage.ScheduledTaskDb.Schema.ScheduledTaskSchemaDb>() is { } scheduledTaskSchema)
                {
                    using var scheduledTaskSchemaDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                    await scheduledTaskSchema.CreateAllAsync().WaitAsync(scheduledTaskSchemaDeadline.Token);
                }
            }),
            RunPreflightAsync("Option cache schema", async () =>
            {
                // These additive cache tables must exist before background configuration readers start.
                using (var cacheSchemaDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
                await app.Services.GetRequiredService<MarketDataSchemaDb>().CreateAsync(
                ["strategy_option_chain_parameter_version", "strategy_option_chain_parameter_current", "position_eod_quote_evidence"], cacheSchemaDeadline.Token);
            }, marketDataNamespace),
            RunPreflightAsync("Historical analytics diagnostics schema", async () =>
            {
                using var schemaDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                await app.Services.GetRequiredService<MarketDataSchemaDb>().CreateAsync(
                    ["historical_data_loader", "historical_analytics_attempt_projection"], schemaDeadline.Token);

            }),
            RunPreflightAsync("Indicator seed coverage schema", async () =>
            {
                using var schemaDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                await app.Services.GetRequiredService<MarketDataSchemaDb>().CreateAsync(
                    ["indicator_calculation_metadata", "indicator_seed_coverage", "iti_trend_velocity"], schemaDeadline.Token);
            }, marketDataNamespace),
            RunPreflightAsync("Configuration schema and parameter migration", async () =>
            {
                await new TomasAI.IFM.Application.Storage.ConfigurationDb.Schema.ConfigurationSchemaDb(
                    app.Services.GetRequiredService<TomasAI.IFM.Shared.Storage.IDbConnectionSettings>(),
                    app.Services.GetRequiredService<ILogger<TomasAI.IFM.Framework.Storage.DbProvider>>()).CreateAllAsync();


            })
        ).ConfigureAwait(false);
        if (!preflightFailures.IsEmpty)
        {
            logger.LogError("API startup blocked HTTP and actor startup because prerequisite checks failed.");
            throw new AggregateException("API startup prerequisites failed.", preflightFailures);
        }

        // Rebuild this derived keyed index from bounded actor-stream registry pages
        // and existing snapshots before any business intake can query ownership.
        await app.Services.GetRequiredService<TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily.EsDailyDeploymentStore>()
            .RebuildOwnershipAsync(app.Lifetime.ApplicationStopping).ConfigureAwait(false);

        async Task<bool> RunPreflightAsync(string step, Func<Task> operation, Task<bool>? prerequisite = null)
        {
            if (prerequisite is not null && !await prerequisite.ConfigureAwait(false))
            {
                logger.LogWarning("API startup step {Step} blocked by Market Data namespace initialization.", step);
                return false;
            }
            try
            {
                await operation().ConfigureAwait(false);
                logger.LogInformation("API startup step {Step} completed.", step);
                return true;
            }
            catch (Exception error) when (!app.Lifetime.ApplicationStopping.IsCancellationRequested)
            {
                logger.LogError(error, "API startup step {Step} failed.", step);
                preflightFailures.Enqueue(new InvalidOperationException($"Startup step '{step}' failed: {error.Message}", error));
                return false;
            }
        }
        app.EnableServerManagerStandardInputShutdown(args, logger);
        // Bind the HTTP endpoint and start hosted infrastructure before exposing
        // any NATS actor subscriptions. If Kestrel cannot bind (for example, a
        // duplicate API host owns the port), no actor can consume messages from
        // a service provider that is immediately torn down.
        var systemBootstrap = ActorSystemBootstrap.For(app.Services.GetRequiredService<IActorSupervisor>());
        systemBootstrap.RequireCoordinatedStartup();
        await app.StartAsync();
        if (HistoricalSessionReplay.Active is null)
        await new NatsJetStreamStartupPurge(
        app.Services.GetRequiredService<INatsJetStreamConsumerOptions>().Url,
        app.Services.GetRequiredService<NatsConnectionManager>(),
        app.Services.GetRequiredService<ILogger<NatsJetStreamStartupPurge>>())
        .PurgeAsync(
        static name => name == "EventStream"
        || FinancialJetStreamPolicy.ShouldPurgeProjectorStream(name),
        app.Lifetime.ApplicationStopping);
        var managedActorLifecycle = app.Services.GetRequiredService<
        TomasAI.IFM.Domain.Supervisor.Shared.ServiceApi.ISupervisorManagedActorLifecycle>();
        var supervisorBootstrap = app.Services.GetRequiredService<
        TomasAI.IFM.Domain.Supervisor.Shared.ServiceApi.ISupervisorBootstrap>();
        var actorStartupSignal = app.Services.GetRequiredService<ActorRuntimeStartupSignal>();
        var actorsStarted = false;
        try
        {
            try
            {
                var orchestration = app.Services.GetRequiredService<StartupOrchestrationOptions>();
                using var actorStartupDeadline = CancellationTokenSource.CreateLinkedTokenSource(
                app.Lifetime.ApplicationStopping);
                actorStartupDeadline.CancelAfter(orchestration.ActorStartupTimeout);
                await app.MapEventModelActorsAsync(logger, actorStartupDeadline.Token);
                actorsStarted = true;
                if (!await app.Services.GetRequiredService<TomasAI.IFM.Application.Api.Server.Core.Startup.Readiness.IApplicationBootstrapReadiness>()
                    .IsHealthyAsync(actorStartupDeadline.Token).ConfigureAwait(false))
                    throw new InvalidOperationException("System bootstrap health verification failed; business startup is blocked.");
                systemBootstrap.Complete();
                await systemBootstrap.ActivateControlPlaneAsync(actorStartupDeadline.Token).ConfigureAwait(false);
                logger.LogInformation("System bootstrap complete: infrastructure and actor initialization verified; Application startup may begin.");
                actorStartupSignal.Complete();
            }
            catch (Exception exception)
            {
                actorStartupSignal.Fail(exception);
                systemBootstrap.Fail(exception);
                throw;
            }
            actorsStarted = true;
            await app.WaitForShutdownAsync();
        }
        finally
        {
            var shutdownComplete = true;
            if (actorsStarted)
            {
                var shutdown = await managedActorLifecycle.ShutdownActorsAsync(CancellationToken.None);
                if (!shutdown.Succeeded)
                {
                    shutdownComplete = false;
                    logger.LogError(
                    "Supervisor actor shutdown {OperationId} ended with {Outcome} at {Stage}: {FailureReason}",
                    shutdown.OperationId, shutdown.Outcome, shutdown.Stage, shutdown.FailureReason);
                }
                var supervisorShutdown = await supervisorBootstrap.StopSupervisorAsync(CancellationToken.None);
                if (!supervisorShutdown.Succeeded)
                {
                    shutdownComplete = false;
                    logger.LogError(
                    "Supervisor bootstrap shutdown {OperationId} ended with {Outcome} at {Stage}: {FailureReason}",
                    supervisorShutdown.OperationId, supervisorShutdown.Outcome,
                    supervisorShutdown.Stage, supervisorShutdown.FailureReason);
                }
            }
            if (fatalRecoveryShutdown?.IsRequested == true)
            {
                if (shutdownComplete) fatalRecoveryShutdown.MarkGracefulShutdownComplete();
                else fatalRecoveryShutdown.FailAndExit(
                new InvalidOperationException("Supervisor actor shutdown did not complete after fatal recovery."));
            }
        }
    }
}
