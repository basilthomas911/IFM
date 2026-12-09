using TomasAI.IFM.Application.Api.Server.Core.Recovery.Databento.Verification;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.ConfigurationDb.Schema;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.EventSourceDb.Schema;
using TomasAI.IFM.Application.Storage.ReferenceDb;
using TomasAI.IFM.Application.Storage.ReferenceDb.Schema;
using TomasAI.IFM.Application.Storage.SequenceIdDb.Schema;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.IntegrationTesting;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Storage;

namespace TomasAI.IFM.Domain.Reference.IntegrationTests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ReferenceIntegrationInfrastructureCollection
    : ICollectionFixture<ReferenceIntegrationInfrastructureFixture>
{
    public const string Name = "Reference isolated infrastructure";
}

/// <summary>
/// Owns the disposable PostgreSQL, Redis, NATS, Cassandra-compatible CQL, and production Kestrel
/// services used by the complete Reference integration-test project.
/// </summary>
public sealed class ReferenceIntegrationInfrastructureFixture : IAsyncLifetime
{
    readonly string _runId = Guid.NewGuid().ToString("N")[..12];
    readonly IsolatedIntegrationInfrastructure _infrastructure = new("reference");
    TomasAI.IFM.IntegrationTesting.KestrelWebApplicationFactory<TomasAI.IFM.Application.Api.Server.ApiServerEntryPoint>? _source;
    TomasAI.IFM.IntegrationTesting.KestrelWebApplicationFactory<TomasAI.IFM.Application.Api.Server.ApiServerEntryPoint>? _host;

    IActorSupervisor? _supervisor;

    public string PostgresConnectionString { get; private set; } = string.Empty;

    public string NatsUrl { get; private set; } = string.Empty;
    public string CqlConnectionString { get; private set; } = string.Empty;
    public HttpClient HttpClient { get; private set; } = default!;
    public IActorProducer ActorProducer { get; private set; } = default!;
    public TomasAI.IFM.Application.Api.Server.Core.Recovery.Databento.Verification.SupervisorRecoveryCanaryProbe RecoveryCanaryProbe { get; private set; } = default!;
    public TomasAI.IFM.Domain.Supervisor.Shared.Service.Health.SupervisorOperationStore SupervisorOperations { get; private set; } = default!;
    public TomasAI.IFM.Application.Storage.MarketDataDb.IMarketDataDbContext MarketDataDb { get; private set; } = default!;
    public ReferenceDbContext ReferenceDb { get; private set; } = default!;
    public EventSourceActorDbContext ActorEventSourceDb { get; private set; } = default!;
    public TomasAI.IFM.Application.Storage.ConfigurationDb.IConfigurationDbContext ConfigurationDb { get; private set; } = default!;
    public IPostgresEventTransaction EventTransactions { get; private set; } = default!;


    public async Task InitializeAsync()
    {
        try
        {
            await _infrastructure.StartAsync();
            PostgresConnectionString = _infrastructure.PostgresConnectionString;

            NatsUrl = _infrastructure.NatsUrl;
            CqlConnectionString = _infrastructure.CqlConnectionString;

            var logger = NullLogger<DbProvider>.Instance;
            var settings = new DbConnectionSettings()
                .Add("ConfigurationDbConnection", PostgresConnectionString, "System.Data.Postgres")
                .Add("EventSourceActorDbConnection", PostgresConnectionString, "System.Data.Postgres")
                .Add("SequenceIdDbConnection", PostgresConnectionString, "System.Data.Postgres")
                .Add("MarketDataDbConnection", PostgresConnectionString, "System.Data.Postgres")
                .Add("TradeDbConnection", PostgresConnectionString, "System.Data.Postgres")
                .Add("TradePlanDbConnection", PostgresConnectionString, "System.Data.Postgres")
                .Add("ReferenceDbConnection", PostgresConnectionString, "System.Data.Postgres");
            await new ConfigurationSchemaDb(settings, logger).CreateAllAsync();
            await new EventSourceSchemaDb(settings, logger).CreateAllAsync();
            await new SequenceIdSchemaDb(settings, logger).CreateAllAsync();
            await new ReferenceSchemaDb(settings, logger).CreateAllAsync();
            // Normal API preflight adds operational tables/views to an already deployed
            // schema; this disposable host owns their underlying deployment tables too.
            await new TomasAI.IFM.Application.Storage.TradeDb.Schema.TradeSchemaDb(settings, logger).CreateAllAsync();
            await new TomasAI.IFM.Application.Storage.TradePlanDb.Schema.TradePlanSchemaDb(settings, logger).CreateAllAsync();
            await new TomasAI.IFM.Application.Storage.MarketDataDb.Schema.MarketDataSchemaDb(settings, logger).CreateAsync(["strategy_option_chain_parameter_version", "strategy_option_chain_parameter_current"]);

            _source = new TomasAI.IFM.IntegrationTesting.KestrelWebApplicationFactory<TomasAI.IFM.Application.Api.Server.ApiServerEntryPoint>();
            _host = _source.WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development")
                    .UseSetting("IFM_TEST_ACTOR_DOMAIN", "TomasAI.IFM.Domain.Reference")
                    .UseSetting("IFM_TEST_NATS_URL", NatsUrl)

                    .UseSetting("IFM_TEST_POSTGRES_CONNECTION", PostgresConnectionString);
                foreach (var name in new[] { "MarketData", "Reference", "Securities", "Trade" })
                    builder.UseSetting($"ConnectionStrings:{name}DbConnection", PostgresConnectionString);
                builder.UseSetting("ConnectionStrings:TradeTickQuoteDbConnection", CqlConnectionString);
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IHostedService>();
                    // This actor-only fixture never activates business processing and does not
                    // register remote-feed indicator readers. Do not validate an unused live
                    // business-readiness service as part of Reference query transport startup.
                    services.RemoveAll<TomasAI.IFM.Application.Api.Server.Core.Startup.Application.IApplicationOperationalReadiness>();
                });
            });

            HttpClient = _host.CreateClient();
            if (HttpClient.BaseAddress!.Port == 0)
                throw new InvalidOperationException("The Reference integration host did not bind an isolated Kestrel port.");
            using var startupDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            await WaitForActorReadinessAsync(HttpClient, startupDeadline.Token);

            _supervisor = _host.Services.GetRequiredService<IActorSupervisor>();
            // Exercise the real parameter command/query mailboxes while all trading and
            // live-feed actors remain behind the normal business activation barrier.
            var bootstrap = ActorSystemBootstrap.For(_supervisor);
            bootstrap.ConfigureStartupActors(["ParameterSetCommand", "ParameterSetQuery", "ParameterPreparationQuery"]);
            await bootstrap.ActivateStartupAsync(startupDeadline.Token);
            ActorProducer = _host.Services.GetRequiredService<IActorProducer>();
            RecoveryCanaryProbe = _host.Services.GetRequiredService<TomasAI.IFM.Application.Api.Server.Core.Recovery.Databento.Verification.SupervisorRecoveryCanaryProbe>();
            SupervisorOperations = _host.Services.GetRequiredService<TomasAI.IFM.Domain.Supervisor.Shared.Service.Health.SupervisorOperationStore>();
            await ActorProducer.StartAsync(new ActorMailboxId(ActorType.Query, "ReferenceIntegrationTests"));
            var dbFactory = _host.Services.GetRequiredService<IDbContextFactory>();
            MarketDataDb = dbFactory.MarketDataDb;
            ReferenceDb = (ReferenceDbContext)dbFactory.ReferenceDb;
            ActorEventSourceDb = (EventSourceActorDbContext)dbFactory.ActorEventSourceDb;
            ConfigurationDb = dbFactory.ConfigurationDb;
            EventTransactions = _host.Services.GetRequiredService<IPostgresEventTransaction>();

        }
        catch
        {
            await DisposeAsync();
            throw;
        }
    }

    public async Task DisposeAsync()
    {
        var failures = new List<Exception>();
        async Task Attempt(Func<Task> dispose)
        {
            try { await dispose(); }
            catch (Exception error) { failures.Add(error); }
        }
        // This fixture removes hosted services and therefore owns the shutdown ordering too.
        // Quiesce the supervisor while its consumers and connection managers still exist.
        if (_supervisor is not null)
            await Attempt(() => _supervisor.ShutdownAsync().AsTask());
        if (ActorProducer is not null)
            await Attempt(() => ActorProducer.StopAsync().AsTask());
        HttpClient?.Dispose();
        if (_host is not null)
            await Attempt(() => _host.DisposeAsync().AsTask());
        if (_source is not null)
            await Attempt(() => ((IAsyncDisposable)_source).DisposeAsync().AsTask());
        await Attempt(() => _infrastructure.DisposeAsync().AsTask());
        if (failures.Count != 0) throw new AggregateException("Reference integration fixture cleanup failed", failures);
    }

    static async Task WaitForActorReadinessAsync(HttpClient client, CancellationToken token)
    {
        string responseBody = string.Empty;
        while (!token.IsCancellationRequested)
        {
            using var response = await client.GetAsync("/health/actors", token);
            responseBody = await response.Content.ReadAsStringAsync(token);
            if (response.IsSuccessStatusCode)
                return;
            await Task.Delay(100, token);
        }

        throw new TimeoutException($"The production actor runtime did not become ready: {responseBody}");
    }

}
