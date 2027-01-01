using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using SimpleInjector;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.Composition;
using TomasAI.IFM.Application.EventSourcing.Command;
using TomasAI.IFM.Application.Storage.EventSourceDb.CommandAudit;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.BrokerAccount.Realtime;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Preparation;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.ServiceApi;
using TomasAI.IFM.Domain.Trade.Order.Broker.Realtime;
using TomasAI.IFM.Domain.Trade.Order.Broker.Query.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Storage;

namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

public sealed partial class BacktestingResidentApplicationRuntime
{
    public static IReadOnlyCollection<string> ConnectionNames { get; } = Array.AsReadOnly<string>([
        "EventSourceActorDbConnection", "ConfigurationDbConnection", "MarketDataServiceDbConnection",
        "SystemAdminDbConnection", "SequenceIdDbConnection", "PortfolioDbConnection", "MarketDataDbConnection",
        "ReferenceDbConnection", "SecuritiesDbConnection", "TradeDbConnection", "TradePlanDbConnection",
        "ScheduledTaskDbConnection", "TradeTickQuoteDbConnection"]);

    /// <summary>Called once inside graph construction. Every port is reused; this method starts no actors or subscriptions.</summary>
    public void Install(WebApplicationBuilder builder, Container container, ILogger logger, Guid applicationId,
        NatsConnectionManager sharedNats, string natsUrl, BacktestingNormalFinancialSettings settings,
        EsDailyStopRiskPolicy stopRiskPolicy)
    {
        ArgumentNullException.ThrowIfNull(builder); ArgumentNullException.ThrowIfNull(container); ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(settings); ArgumentNullException.ThrowIfNull(stopRiskPolicy);
        if (Interlocked.CompareExchange(ref installed, 1, 0) != 0)
            throw new InvalidOperationException("BACKTEST.RESIDENT.APPLICATION_REGISTRATION_IS_ONE_SHOT");
        void Bind<T>(T instance) where T : class
        { builder.Services.RemoveAll<T>(); builder.Services.AddSingleton(instance); container.RegisterInstance(instance); }
        Bind(this); Bind(Router); Bind(Clock); Bind(Scheduler); Bind(ClockBinding); Bind(FinancialAccessor);
        Bind<TimeProvider>(Clock); Bind<IReplayBusinessScheduler>(Scheduler); Bind<IReplayClockBinding>(ClockBinding);
        Bind<IActorMessageOriginScope>(Router); Bind<IActorMessageCompletionObserver>(Router);
        Bind<IReplayCausalMessageTracker>(Router); Bind<IReplayDurableEffectTracker>(Router); Bind<IReplayDeferredWorkTracker>(Router);
        Bind<IEsDailyPaperRunContextAccessor>(FinancialAccessor); Bind<IEsDailyExecutionActorRunAccessor>(FinancialAccessor);
        Bind<IEsDailyExecutionActorRunBinding>(FinancialAccessor);
        Bind<IBrokerOrderObservationRunAccessor>(FinancialAccessor); Bind<IBrokerAccountObservationRunAccessor>(FinancialAccessor);
        Bind<IParameterAccessPolicy>(new MetadataPort(this));
        var prepared = new PreparedPort(this);
        Bind<IEsDailyPreparedDeploymentScope>(prepared); Bind<IEsDailyPreparedExecutionPublicationScope>(prepared);
        Bind<IBacktestingOpeningCapitalAuthority>(new OpeningPort(this));
        Bind<IDbConnectionScopeAccessor>(this);
        var configuration = builder.Configuration;
        var roster = ApplicationStorageConnections.Create(configuration["IFM_TEST_POSTGRES_CONNECTION"] ??
            configuration["Storage:PostgresConnection"] ?? throw new InvalidDataException("BACKTEST.RESIDENT.STORAGE_ROSTER_REQUIRED"),
            configuration.GetConnectionString("TradeTickQuoteDbConnection") ?? throw new InvalidDataException("BACKTEST.RESIDENT.RAW_ROSTER_REQUIRED"));
        Bind<IDbConnectionSettings>(new ScopedDbConnectionSettings(roster, ConnectionNames, this));
        container.RegisterSingleton<ICommandAuditLogger>(() => new CommandAuditCoordinator(
            container.GetInstance<IEventSourceActorDbContext>(), container.GetInstance<ILogger<CommandAuditCoordinator>>(),
            container.GetInstance<CommandAuditPersistenceOptions>(), this));
        builder.Services.RemoveAll<ICommandAuditLogger>(); builder.Services.AddSingleton(_ => container.GetInstance<ICommandAuditLogger>());
        Bind<IBrokerOrderReadStore>(BrokerOrderReadStore.CreateScoped(this));

        Bind(sharedNats);
        var messaging = new BacktestingResidentNatsOptions(applicationId, Clock, Router, sharedNats, natsUrl);
        Bind(messaging); Bind<INatsProducerOptions>(messaging); Bind<INatsConsumerOptions>(messaging);
        Bind<INatsJetStreamProducerOptions>(messaging); Bind<INatsJetStreamConsumerOptions>(messaging);
        Bind<INatsEventListenerOptions>(new NatsEventListenerOptions { Url = natsUrl });
        Bind<INatsJetStreamEventListenerOptions>(new NatsJetStreamEventListenerOptions { Url = natsUrl,
            StreamName = "ifm_backtest_events_" + applicationId.ToString("N"), DurableConsumerNamePrefix = "ifm_backtest_" + applicationId.ToString("N") });
        Bind<ITradeBroker>(new BacktestingResidentTradeBroker(Router));
        Bind<IFrameworkOrderExecutionBroker>(new BacktestingResidentFrameworkOrderExecutionBroker(Router));
        Bind<IFrameworkBrokerAccount>(new BacktestingResidentFrameworkBrokerAccount(Router));
        var actors = new BacktestingRamFinancialActorRegistry(); Bind<IActorRegistry>(actors);
        Bind<IActorFactory>(new BacktestingRamFinancialActorFactory(container, actors));
        Bind(new TomasAI.IFM.Application.MarketData.Pricing.PricingSourceClockPolicy(0));
        Bind(new EsDailyConfiguredAccountScope(settings.Account));
        BacktestingNormalFinancialInfrastructure.ConfigureCashAccounting(builder.Services, container, settings);

        container.RegisterSingleton<BrokerOrderObservationBridge>(() => BrokerOrderObservationBridge.CreateResident(
            container.GetInstance<ITradeBroker>(), container.GetInstance<IActorSupervisor>(),
            container.GetInstance<ILogger<BrokerOrderObservationBridge>>(), FinancialAccessor));
        builder.Services.RemoveAll<BrokerOrderObservationBridge>(); builder.Services.AddSingleton(_ => container.GetInstance<BrokerOrderObservationBridge>());
        container.RegisterSingleton<BrokerAccountObservationBridge>(() => BrokerAccountObservationBridge.CreateResident(
            container.GetInstance<ITradeBroker>(), container.GetInstance<IActorSupervisor>(),
            container.GetInstance<ILogger<BrokerAccountObservationBridge>>(), FinancialAccessor));
        builder.Services.RemoveAll<BrokerAccountObservationBridge>(); builder.Services.AddSingleton(_ => container.GetInstance<BrokerAccountObservationBridge>());
        builder.Services.RemoveAll<EsDailyPaperOwner>();
        builder.Services.AddSingleton(provider => ActivatorUtilities.CreateInstance<EsDailyPaperOwner>(provider,
            container.GetInstance<ITradeBroker>(), new Func<FinancialAuthorityPreparation>(() => container.GetInstance<FinancialAuthorityPreparation>()), FinancialAccessor));
        builder.Services.RemoveAll<EsDailyExecutionCatalogPublisher>();
        builder.Services.AddSingleton(provider => new EsDailyExecutionCatalogPublisher(provider.GetRequiredService<IDbContextFactory>(),
            provider.GetRequiredService<IReferenceCommandApi>(), container.GetInstance<IInstrumentDefinitionStore>(),
            provider.GetRequiredService<ILogger<EsDailyExecutionCatalogPublisher>>(), configuration, Clock) { StopRiskPolicy = stopRiskPolicy });
    }
}
