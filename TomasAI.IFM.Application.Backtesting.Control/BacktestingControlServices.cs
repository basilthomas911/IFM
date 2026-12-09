using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NATS.Client.Core;
using TomasAI.IFM.Application.EventModelActor;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Application.EventSourcing.Command;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.BacktestingDb;
using TomasAI.IFM.Application.Storage.BacktestingDb.Schema;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.EventSourceDb.Schema;
using TomasAI.IFM.Application.Storage.SequenceIdDb;
using TomasAI.IFM.Application.Storage.SequenceIdDb.Schema;
using TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Command.Actor;
using TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Command.EventProjector;
using TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Command.State;
using TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Query.Actor;
using TomasAI.IFM.Framework.Messaging.Nats;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.Storage;

namespace TomasAI.IFM.Application.Backtesting.Control;

/// <summary>Explicit minimal composition: no application/trading/feed assemblies are scanned or started.</summary>
public static class BacktestingControlServices
{
    public static IServiceCollection AddBacktestingControlRuntime(this IServiceCollection services,
        string postgresBaseConnection, NatsAuthOpts natsAuthentication)
    {
        const string natsUrl = "nats://127.0.0.1:14222";
        var settings = new DbConnectionSettings();
        settings.Add(BacktestingDbContext.ConnectionName, postgresBaseConnection, "System.Data.Postgres");
        settings.Add(EventSourceActorDbContext.EventSourceActorDbConnection, postgresBaseConnection, "System.Data.Postgres");
        settings.Add(SequenceIdDbContext.SequenceIdDbConnection, postgresBaseConnection, "System.Data.Postgres");
        services.AddLogging();
        services.AddSingleton<TimeProvider>(TimeProvider.System);
        services.AddSingleton<IDbConnectionSettings>(settings);
        services.AddSingleton<BacktestingDbContext>();
        services.AddSingleton<IBacktestingDbReadContext>(provider => provider.GetRequiredService<BacktestingDbContext>());
        services.AddSingleton<IBacktestingDbWriteContext>(provider => provider.GetRequiredService<BacktestingDbContext>());
        services.AddSingleton<BacktestingSchemaDb>();
        services.AddSingleton<EventSourceSchemaDb>();
        services.AddSingleton<SequenceIdSchemaDb>();
        services.AddSingleton<IDbContextResolver>(provider => new DbContextResolver(provider.GetRequiredService));
        services.AddSingleton<IDbContextFactory, DbContextFactory>();
        services.AddSingleton<EventSourceActorDbContext>();
        services.AddSingleton<IEventSourceActorDbContext>(provider => provider.GetRequiredService<EventSourceActorDbContext>());
        services.AddSingleton<IObjectRepository<EventSourceActorDbContext>>(provider => provider.GetRequiredService<EventSourceActorDbContext>());
        services.AddSingleton<IObjectRepository<SequenceIdDbContext>, SequenceIdDbContext>();
        services.AddSingleton<IPostgresEventTransaction, PostgresEventTransaction>();
        services.AddSingleton<ICommandAuditLogger, CommandAuditCoordinator>();
        services.AddSingleton<IActorStateFactoryResolver>(provider => new ActorStateFactoryResolver(provider.GetRequiredService));
        services.AddSingleton<IEventSourceActorStateFactory, EventSourceActorStateFactory>();
        services.AddTransient<IEventSourceActorState<BacktestingRunCommandState>, BacktestingRunCommandState>();
        services.AddSingleton<IEventSourceActorStateRepository<BacktestingRunCommandState>, BacktestingRunStateRepository>();

        services.AddSingleton(_ => new NatsConnectionManager(NatsRequestReplyMode.SharedInbox, natsAuthentication));
        services.AddSingleton<INatsProducerOptions>(new NatsProducerOptions { Url = natsUrl });
        services.AddSingleton<INatsConsumerOptions>(new NatsConsumerOptions { Url = natsUrl });
        services.AddSingleton<INatsJetStreamProducerOptions>(new NatsJetStreamProducerOptions { Url = natsUrl });
        services.AddSingleton<INatsJetStreamConsumerOptions>(new NatsJetStreamConsumerOptions { Url = natsUrl });
        services.AddTransient<IActorProducer>(provider => new NatsActorProducer(provider.GetRequiredService<INatsProducerOptions>(),
            provider.GetRequiredService<ILogger<NatsActorProducer>>(), provider.GetRequiredService<NatsConnectionManager>(), TimeProvider.System));
        services.AddTransient<IActorConsumer>(provider => new NatsActorConsumer(provider.GetRequiredService<INatsConsumerOptions>(),
            provider.GetRequiredService<ILogger<NatsActorConsumer>>(), provider.GetRequiredService<NatsConnectionManager>(), timeProvider: TimeProvider.System));
        services.AddTransient<IJSActorProducer, NatsJetStreamActorProducer>();
        services.AddSingleton<IDurableReplayQueue, NatsJSDurableReplayQueue>();
        services.AddTransient<IActorThreadQueue>(_ => new ActorThreadQueueV2());
        services.AddSingleton<IContainerInstance>(provider => new ContainerInstance(provider.GetRequiredService));
        services.AddSingleton<IActorSupervisor>(provider => new ActorSupervisor(provider.GetRequiredService<IContainerInstance>(),
            provider.GetRequiredService<ILogger<ActorSupervisor>>()));
        services.AddSingleton<IActorService, ActorService>();
        services.AddSingleton<IActorRegistry>(new ActorRegistry(
            [typeof(IActor<SystemAdminBacktestingRunCommandActor>), typeof(IActor<SystemAdminBacktestingRunQueryActor>)]));
        services.AddSingleton<IActorFactory>(provider => new ActorFactory(provider.GetRequiredService));
        services.AddSingleton<IEventProjector<SystemAdminBacktestingRunCommandActor>, SystemAdminBacktestingRunEventProjector>();
        services.AddSingleton<ICommandActorContext<SystemAdminBacktestingRunCommandActor>, SystemAdminBacktestingRunCommandContext>();
        services.AddSingleton<IQueryActorContext<SystemAdminBacktestingRunQueryActor>, SystemAdminBacktestingRunQueryContext>();
        services.AddSingleton<IActor<SystemAdminBacktestingRunCommandActor>, SystemAdminBacktestingRunCommandActor>();
        services.AddSingleton<IActor<SystemAdminBacktestingRunQueryActor>, SystemAdminBacktestingRunQueryActor>();
        services.AddSingleton<BacktestingControlRuntime>();
        services.AddSingleton<IBacktestingControlReadiness>(provider => provider.GetRequiredService<BacktestingControlRuntime>());
        return services;
    }
}
