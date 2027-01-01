using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Function.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RiskManager.Function.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.TradeSelection.Function.Actor;
using TomasAI.IFM.Domain.Reference.Shared.ServiceApi;
using TomasAI.IFM.Domain.Supervisor.Shared.Service.Health;
using TomasAI.IFM.Domain.Supervisor.Shared.Service;
using TomasAI.IFM.Domain.Supervisor.Shared.Service.Logging;
using TomasAI.IFM.Domain.Supervisor.Shared.Service.Metrics;
using TomasAI.IFM.Domain.Supervisor.Recovery;
using TomasAI.IFM.Domain.Supervisor.Recovery.Event.Projection;
using TomasAI.IFM.Domain.Supervisor.Shared.ServiceApi;
using Hazelcast;
using Hazelcast.Caching;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Serilog;
using Serilog.Events;
using SimpleInjector;
using SimpleInjector.Lifestyles;
using System.Buffers;
using System.Reflection;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Actor.Client;
using TomasAI.IFM.Application.MarketData.Databento;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Application.MarketData.Databento.Workers;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Historical;
using TomasAI.IFM.Application.MarketData.MarketOutlook;
using TomasAI.IFM.Application.MarketData.OperationsHealth;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Application.MarketData.Host.Worker;
using TomasAI.IFM.Application.MarketData.FinancialModelingPrep;
using TomasAI.IFM.Application.EventProjector;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.SequenceIdDb;
using TomasAI.IFM.Application.Storage.PortfolioDb;
using TomasAI.IFM.Application.Storage.PortfolioDb.Schema;
using TomasAI.IFM.Application.Storage.MarketDataDb;
using TomasAI.IFM.Application.Storage.ReferenceDb;
using TomasAI.IFM.Application.Storage.SecuritiesDb;
using TomasAI.IFM.Application.Storage.TradeDb;
using TomasAI.IFM.Application.Storage.EventSourceDb.Schema;
using TomasAI.IFM.Application.Storage.MarketDataDb.Schema;
using TomasAI.IFM.Application.Storage.ReferenceDb.Schema;
using TomasAI.IFM.Application.Storage.SecuritiesDb.Schema;
using TomasAI.IFM.Application.Storage.SequenceIdDb.Schema;
using TomasAI.IFM.Application.Storage.TradeDb.Schema;
using TomasAI.IFM.Application.Storage.TradePlanDb.Schema;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Application.Storage.ConfigurationDb.Schema;
using TomasAI.IFM.Application.Storage.MarketDataServiceDb;
using TomasAI.IFM.Application.Storage.MarketDataServiceDb.Schema;
using TomasAI.IFM.Domain.MarketData.Analytics.RegimeDiscovery;
using TomasAI.IFM.Domain.Application.Shared;
using TomasAI.IFM.Domain.Application.Event;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.RegimeDiscovery;
using TomasAI.IFM.Application.Storage.SystemAdminDb.Schema;
using TomasAI.IFM.Domain.Portfolio;
using TomasAI.IFM.Domain.Portfolio.Identity;
using TomasAI.IFM.Domain.Portfolio.Persistence;
using TomasAI.IFM.Domain.Portfolio.Projection;
using TomasAI.IFM.Domain.Portfolio.Operations;
using TomasAI.IFM.Domain.MarketData;
using TomasAI.IFM.Domain.MarketData.Query;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesTradeSessionBarSignal.Realtime.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesTradeSessionBarSignal.Realtime.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesVwapSignal.Recovery;
using TomasAI.IFM.Domain.MarketData.Analytics.HistoricalDataLoader;
using TomasAI.IFM.Domain.MarketData.Analytics.MarketOutlookSnapshot.Model.Processing;
using TomasAI.IFM.Domain.MarketData.Analytics.MarketOutlookSnapshot.Query;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Shared.MarketData.Contracts.Historical;
using TomasAI.IFM.Domain.MarketData.Feed;
using TomasAI.IFM.Domain.MarketData.Securities;
using TomasAI.IFM.Domain.Reference;
using TomasAI.IFM.Domain.Reference.Services;
using TomasAI.IFM.Domain.SystemAdmin;
using TomasAI.IFM.Domain.SystemAdmin.Shared.DatabaseBackup.Legacy;
using TomasAI.IFM.Domain.Trade;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RegimeDiscovery.Options;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RegimeDiscovery.Function.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.MarketCondition.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.MarketCondition.Function.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Development;
using DomainApplicationActorAssembly = TomasAI.IFM.Domain.Application.Actor.ApplicationActorAssembly;
using TomasAI.IFM.Framework.Caching;
using TomasAI.IFM.Framework.Messaging;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
using TomasAI.IFM.Framework.Messaging.Nats;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;
using TomasAI.IFM.Framework.MarketData.DataBento;
using TomasAI.IFM.Framework.MarketData.FinancialModelingPrep;
using TomasAI.IFM.Framework.MarketData.TickAggregation;
using TomasAI.IFM.Framework.SequenceId;
using TomasAI.IFM.Framework.SequenceId.Postgres;
using TomasAI.IFM.Framework.Serialization;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Framework.Storage.Azure;
using TomasAI.IFM.Framework.Telemetry.Metrics;
using TomasAI.IFM.Domain.Application.Shared.ServiceApi;
using TomasAI.IFM.Shared.Caching;
using TomasAI.IFM.Application.CommandPipeline;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Application.EventServices;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.Extensions;
using TomasAI.IFM.Shared.StatusConsole.Model;
using TomasAI.IFM.Shared.StatusConsole.ServiceApi;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ServiceApi;
using TomasAI.IFM.Domain.MarketData.Feed.Shared;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.ServiceApi;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Contracts;
using TomasAI.IFM.Domain.Trade.Shared.ServiceApi;
using TomasAI.IFM.Domain.Trade.Shared.TradePlan.ServiceApi;
using TomasAI.IFM.Domain.MarketData.Feed.FuturesBarData.Command.Model;

namespace TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;

public static partial class CoreServiceRegistration
{
    static void RegisterWorkflowServices(IServiceCollection services, ConfigurationManager config, Microsoft.Extensions.Logging.ILogger logger, IHostEnvironment? hostEnvironment, Container siContainer, bool focusedActorIntegration)
    {
        services.AddSingleton<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.TradeSelection.WorkflowSelectionConfigurationCache>();
        services.AddSingleton<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Runtime.WorkflowPreparedConfigurationCache>();
        services.AddSingleton<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Runtime.WorkflowResidentStateRegistry>();
        services.AddSingleton<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Runtime.WorkflowDecisionExecutor>();
        services.AddSingleton<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Runtime.WorkflowRuntimePreparation>();
        services.AddSingleton<TomasAI.IFM.Application.Api.Server.Core.HostedServices.WorkflowRuntimePreparationService>();
        services.AddHostedService(provider=>provider.GetRequiredService<TomasAI.IFM.Application.Api.Server.Core.HostedServices.WorkflowRuntimePreparationService>());
        services.AddHealthChecks().AddCheck<TomasAI.IFM.Application.Api.Server.Core.HostedServices.WorkflowRuntimePreparationService>(
            "workflow_runtime_preparation",tags:["bootstrap","ready"]);
        services.AddSingleton<TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition.WorkflowDecisionSession>();
        services.AddSingleton<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Runtime.WorkflowCalculationRuntime>();
        services.AddSingleton<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Runtime.WorkflowCompositionInputCache>();
        services.AddSingleton(provider => new TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Runtime.WorkflowDecisionBatchRunner(
            () => new IntrinsicTimeStrategyWorkflowRealtimeContext(provider.GetRequiredService<IActorSupervisor>(),
                provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<IntrinsicTimeStrategyWorkflowRealtimeActor>>(),
                provider.GetRequiredService<IntrinsicTimeStrategyWorkflowOptions>(), provider.GetRequiredService<RegimeDiscoveryExecutionOptions>(),
                provider.GetRequiredService<TimeProvider>()), provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Runtime.WorkflowDecisionBatchRunner>>()));
        services.AddSingleton(provider => new TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Runtime.WorkflowLocalDispatcher(
            () => new IntrinsicTimeStrategyWorkflowRealtimeContext(provider.GetRequiredService<IActorSupervisor>(),
                provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<IntrinsicTimeStrategyWorkflowRealtimeActor>>(),
                provider.GetRequiredService<IntrinsicTimeStrategyWorkflowOptions>(), provider.GetRequiredService<RegimeDiscoveryExecutionOptions>(),
                provider.GetRequiredService<TimeProvider>()),
            provider.GetRequiredService<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Runtime.WorkflowResidentStateRegistry>(),
            provider.GetRequiredService<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Runtime.WorkflowCalculationRuntime>(),
            provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Runtime.WorkflowLocalDispatcher>>(),
            provider.GetRequiredService<TimeProvider>()));
        services.AddHostedService(provider => provider.GetRequiredService<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Runtime.WorkflowLocalDispatcher>());
        services.AddHostedService<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Runtime.WorkflowRuntimeRecoveryService>();
        services.AddHostedService(provider=>new TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.WorkflowPublicationRecoveryService(
            ()=>new IntrinsicTimeStrategyWorkflowRealtimeContext(provider.GetRequiredService<IActorSupervisor>(),provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<IntrinsicTimeStrategyWorkflowRealtimeActor>>(),
                provider.GetRequiredService<IntrinsicTimeStrategyWorkflowOptions>(),provider.GetRequiredService<RegimeDiscoveryExecutionOptions>(),provider.GetRequiredService<TimeProvider>()),
            provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.WorkflowPublicationRecoveryService>>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetService<TomasAI.IFM.Shared.EventModelActor.Contracts.IReplayBusinessScheduler>()));
        services.AddSingleton<TomasAI.IFM.Domain.Portfolio.OrderComposition.Model.PortfolioDecisionStateCache>();
        services.AddSingleton<TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition.IPortfolioDecisionStateReader>(provider =>
            provider.GetRequiredService<TomasAI.IFM.Domain.Portfolio.OrderComposition.Model.PortfolioDecisionStateCache>());
        services.AddSingleton<TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition.IPortfolioEntryDecisionCalculator,
            TomasAI.IFM.Domain.Portfolio.OrderComposition.Model.PortfolioEntryDecisionCalculator>();
        services.AddHostedService<TomasAI.IFM.Application.Api.Server.Core.HostedServices.PortfolioDecisionStatePreparationService>();
        services.AddSingleton<TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition.IPortfolioEntryCommitApi,
            TomasAI.IFM.Application.Api.Server.Core.Hosting.Trading.PortfolioEntryCommitApi>();
        services.AddHostedService<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Runtime.WorkflowInputPreparationService>();
        services.AddSingleton<MarketConditionHistoryCache>();
        services.AddHostedService<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Runtime.MarketConditionHistoryPreparationService>();
        services.AddSingleton(_ => new TomasAI.IFM.Domain.Trade.Futures.Option.Realtime.FuturesOptionRoutingReceipts(
            config["AppSettings:FuturesOptionRoutingRecovery:Directory"]
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IFM", "futures-option-routing-receipts")));
        services.AddSingleton(_ => new TomasAI.IFM.Domain.Trade.Futures.Realtime.FuturesRoutingReceipts(
            config["AppSettings:FuturesRoutingRecovery:Directory"]
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IFM", "futures-routing-receipts")));
        services.AddSingleton(_ => new TomasAI.IFM.Domain.Trade.Futures.Position.Realtime.DailyFuturesExitIntents(
            config["AppSettings:DailyFuturesExitRecovery:Directory"]
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IFM", "daily-futures-exit-intents")));
        services.AddHostedService<TomasAI.IFM.Domain.Trade.Futures.Position.Realtime.DailyFuturesFlattenService>();
        services.AddSingleton(_ => new TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.WorkflowInitializationTerminals(
            config["AppSettings:WorkflowInitializationRecovery:Directory"]
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IFM", "workflow-initialization-terminals")));
        services.AddSingleton(_ => new TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.WorkflowCompositionFailures(
            config["AppSettings:WorkflowCompositionRecovery:Directory"]
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IFM", "workflow-composition-failures")));
        services.AddSingleton(_ => new TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.WorkflowMarketConditionFailures(
            config["AppSettings:WorkflowMarketConditionRecovery:Directory"]
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IFM", "workflow-market-condition-failures")));
        services.AddSingleton(_ => new TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.WorkflowReservationFailures(
            config["AppSettings:WorkflowReservationRecovery:Directory"]
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IFM", "workflow-reservation-failures")));
        services.AddSingleton(_ => new TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.WorkflowCompositionFunctionTerminals(
            config["AppSettings:WorkflowCompositionFunctionRecovery:Directory"]
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IFM", "workflow-composition-function-terminals")));
        services.AddSingleton(_ => new TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.WorkflowSelectionFunctionFailures(
            config["AppSettings:WorkflowSelectionFunctionRecovery:Directory"]
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IFM", "workflow-selection-function-failures")));
        services.AddSingleton(_ => new TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.WorkflowAssessmentFunctionFailures(
            config["AppSettings:WorkflowAssessmentFunctionRecovery:Directory"]
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IFM", "workflow-assessment-function-failures")));
        services.AddSingleton(_ => new TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.WorkflowRegimeFunctionFailures(
            config["AppSettings:WorkflowRegimeFunctionRecovery:Directory"]
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IFM", "workflow-regime-function-failures")));
        services.AddSingleton(_ => new TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.WorkflowPublicationJournal(
            config["AppSettings:WorkflowPublicationRecovery:Directory"] ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IFM", "workflow-publications"),
            config.GetValue("AppSettings:WorkflowPublicationRecovery:MaximumRetainedBytes", TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.WorkflowPublicationJournal.DefaultMaximumRetainedBytes)));
        services.AddSingleton<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.IWorkflowPublicationOwner,TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.WorkflowPublicationOwner>();
        services.AddSingleton(provider => new IntrinsicTimeStrategyWorkflowOptions
        {
            Enabled = provider.GetRequiredService<IConfiguration>().GetValue("AppSettings:IntrinsicTimeStrategyWorkflow:Enabled", false),
            LocalDecisionRuntimeEnabled = provider.GetRequiredService<IConfiguration>().GetValue("AppSettings:IntrinsicTimeStrategyWorkflow:LocalDecisionRuntimeEnabled", false),
            RequiresAssignment = hostEnvironment?.IsDevelopment() == true &&
                string.IsNullOrWhiteSpace(config["IFM_TEST_ACTOR_DOMAIN"]) &&
                config.GetValue(DevelopmentTradingPortfolioOptions.SectionName + ":Enabled", false),
            ExecuteDevelopmentOpenings = hostEnvironment?.IsDevelopment() == true && provider.GetRequiredService<IConfiguration>()
                .GetValue("AppSettings:IntrinsicTimeStrategyWorkflow:ExecuteDevelopmentOpenings", false),
            MarketConditionAssessmentProfileId = provider.GetRequiredService<IConfiguration>().GetValue("AppSettings:IntrinsicTimeStrategyWorkflow:MarketConditionAssessmentProfileId", "ES.Standard")!,
            EsDailyOnly = provider.GetRequiredService<TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy>().IsEsOnly
                || config.GetValue("AppSettings:IntrinsicTimeStrategyWorkflow:EsDailyOnly", false),
            PublishAnalysisUpdates = config.GetValue("AppSettings:IntrinsicTimeStrategyWorkflow:PublishAnalysisUpdates", false),
            ProvisionDevelopmentMarketConditionAssessmentDefaults = provider.GetRequiredService<IConfiguration>().GetValue(
            "AppSettings:IntrinsicTimeStrategyWorkflow:ProvisionDevelopmentMarketConditionAssessmentDefaults", false),
            FundId = provider.GetRequiredService<IConfiguration>().GetValue("AppSettings:IntrinsicTimeStrategyWorkflow:FundId", 1),
            PortfolioId = provider.GetRequiredService<IConfiguration>().GetValue("AppSettings:IntrinsicTimeStrategyWorkflow:PortfolioId", 1),
        });
        EsDailySnapshotCaptureRegistration.AddEsDailySnapshotCapture(services, config, hostEnvironment?.EnvironmentName ?? "Unspecified");
        EsDailySnapshotCaptureRegistration.AddEsDailySnapshotPreparation(services);
        EsDailySnapshotAuditRegistration.AddEsDailySnapshotAudit(services);
        EsDailySnapshotPresentationRegistration.AddEsDailySnapshotPresentation(services, config, hostEnvironment?.EnvironmentName ?? "Unspecified");
        EsDailySnapshotWorkflowRegistration.AddEsDailySnapshotWorkflow(services,hostEnvironment?.IsDevelopment()==true);
        services.AddSingleton<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.IIntrinsicTimeWorkflowStartPolicy>(
        provider => new TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyWorkflowStartPolicy(
            provider.GetRequiredService<IntrinsicTimeStrategyWorkflowOptions>(),
            provider.GetRequiredService<TomasAI.IFM.Domain.Reference.Shared.ParameterSets.IParameterSetsApi>(),
            () =>
            {
                var broker = siContainer.GetInstance<TomasAI.IFM.Application.TradeBroker.Contracts.ITradeBroker>();
                return broker.Environment == TomasAI.IFM.Application.TradeBroker.Contracts.BrokerEnvironment.Emulator ? broker.AccountAlias : null;
            }, config.GetValue("AppSettings:IntrinsicTimeStrategyWorkflow:EsDailyOnly", false)));
        services.AddHostedService<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution.StrategyExecutionHandoffRecoveryService>();
        services.AddHostedService<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.IntrinsicTimeSignalQueueRecoveryService>();
        services.AddSingleton<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution.CanonicalSubscriptionOwnershipVerifier>();
        services.AddSingleton<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution.ICanonicalSubscriptionOwnershipVerifier>(provider =>
            provider.GetRequiredService<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution.CanonicalSubscriptionOwnershipVerifier>());
        services.AddSingleton<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution.CanonicalSubscriptionOwnershipBridge>();
        services.AddSingleton<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution.Projection.StrategyExecutionHandoffReadStore>();
        services.AddSingleton<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution.StrategyExecutionHandoffProcessor>();
        services.AddSingleton<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution.StrategyOpeningEvidenceVerifier>();
        services.AddSingleton<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History.EsDailyHistoryReceiptVerifier>();
        services.AddSingleton<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.EsDailySourceReadStore>();
        services.AddSingleton<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model.IEsDailyExecutionSubscriptionOwner,
            TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailySubscriptionOwnershipVerifier>();
        services.AddSingleton<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.IEsDailyArchiveImportReader>(provider =>
            ActivatorUtilities.CreateInstance<TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyArchiveImportReader>(provider,
                siContainer.GetInstance<TomasAI.IFM.Application.TradeBroker.Contracts.ITradeBroker>()));
        services.AddSingleton<TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyIndicatorReceiptReader>();
        services.AddSingleton<TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyNativeSessionIngress>();
        services.AddSingleton(provider => ActivatorUtilities.CreateInstance<TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyExecutionStage>(provider,
            siContainer.GetInstance<TomasAI.IFM.Application.TradeBroker.Contracts.ITradeBroker>()));
        if (hostEnvironment?.IsDevelopment() == true && string.IsNullOrWhiteSpace(config["IFM_TEST_ACTOR_DOMAIN"]) &&
            File.Exists(TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyExecutionPlan.FilePath))
        {
        services.AddSingleton(provider => ActivatorUtilities.CreateInstance<TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyPaperOwner>(provider,
            siContainer.GetInstance<TomasAI.IFM.Application.TradeBroker.Contracts.ITradeBroker>(),
            new Func<TomasAI.IFM.Domain.Portfolio.GeneralLedger.Preparation.FinancialAuthorityPreparation>(() =>
                siContainer.GetInstance<TomasAI.IFM.Domain.Portfolio.GeneralLedger.Preparation.FinancialAuthorityPreparation>())));
        services.AddHostedService(provider => provider.GetRequiredService<TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyPaperOwner>());
        }
        services.AddSingleton<TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailySessionCoordinator>();
        services.AddSingleton(provider =>
        {
            if (provider.GetRequiredService<IHostEnvironment>().IsEnvironment("Backtesting"))
                throw new InvalidOperationException("Backtesting requires an explicitly composed run-owned ES input queue; the Development path is forbidden.");
            var broker = siContainer.GetInstance<TomasAI.IFM.Application.TradeBroker.Contracts.ITradeBroker>();
            var account = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(broker.AccountAlias)));
            return new TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyNativeInputQueue(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IFM", "EsDailyNativeInputs", account),
                allowLiveRecovery: provider.GetRequiredService<TimeProvider>() is not TomasAI.IFM.Shared.Time.IMessageClockIdentity);
        });
        services.AddSingleton<TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyInputRecoveryJournal>();
        services.AddSingleton(provider => ActivatorUtilities.CreateInstance<TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyNativeIntake>(provider,
            siContainer.GetInstance<TomasAI.IFM.Application.TradeBroker.Contracts.ITradeBroker>()));
        services.AddSingleton(_=>new TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyFactOnlyNativeMemory(config.GetValue("AppSettings:EsDailySnapshot:RetainedSourceViews",4096)));
        services.AddSingleton(provider=>new TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyFactOnlyNativeIntake(
            provider.GetRequiredService<TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyFactOnlyNativeMemory>(),
            provider.GetRequiredService<TomasAI.IFM.Application.MarketData.Contracts.Historical.IMarketSessionCalendar>(),
            provider.GetRequiredService<TimeProvider>(),config.GetValue("AppSettings:EsDailySnapshot:RetainedFactSessions",8)));
        services.AddSingleton(provider=>new TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyCompositeOrderedSourceConsumer(
            provider.GetRequiredService<TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyFactOnlyNativeIntake>(),
            provider.GetRequiredService<TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyNativeIntake>(),
            provider.GetRequiredService<TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.IEsDailyNativePriceObservationIngress>()));
        services.AddSingleton<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.IEsDailyOrderedSourceConsumer>(
            provider => provider.GetRequiredService<TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyCompositeOrderedSourceConsumer>());
        services.AddHostedService(provider => provider.GetRequiredService<TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyNativeIntake>());
        if (hostEnvironment?.IsDevelopment() == true && string.IsNullOrWhiteSpace(config["IFM_TEST_ACTOR_DOMAIN"]) &&
            File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "TomasAI", "IFM", "Development", "execution-stage.json")))
            services.AddHostedService(provider => provider.GetRequiredService<TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyExecutionStage>());
        services.AddHealthChecks().AddCheck<TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyNativeIntakeHealthCheck>(
            "es_daily_native_intake", tags: ["runtime", "es-daily", "ready"]);
        services.AddSingleton<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.EsDailyDecisionSourceVerifier>();
        services.AddSingleton<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.EsDailyOpeningMonitorHandoff>();
        services.AddSingleton(provider => ActivatorUtilities.CreateInstance<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.EsDailyCapacitySettlementService>(provider,
            siContainer.GetInstance<TomasAI.IFM.Application.TradeBroker.Contracts.ITradeBroker>()));
        services.AddSingleton<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session.EsDailyHistorySessionHandoff>();
        services.AddSingleton(_ => new TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session.EsDailyOpeningDispatch());
        services.AddSingleton<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session.EsDailyPositionMonitorDispatch>();
        services.AddSingleton<TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily.EsDailyDeploymentStore>();
        services.AddSingleton<TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyExecutionCatalogPublisher>(provider =>
            ActivatorUtilities.CreateInstance<TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyExecutionCatalogPublisher>(provider,
                siContainer.GetInstance<TomasAI.IFM.Application.MarketData.Contracts.IInstrumentDefinitionStore>()));
        services.AddSingleton<TomasAI.IFM.Domain.Reference.Shared.ParameterSets.IEsDailyDeploymentEffects,
            TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyDeploymentEffects>();
        services.AddSingleton<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.IEsDailyOpeningPreparation>(provider =>
            ActivatorUtilities.CreateInstance<TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyOpeningPreparation>(provider,
                siContainer.GetInstance<TomasAI.IFM.Application.TradeBroker.Contracts.ITradeBroker>()));
        services.AddSingleton<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.IEsDailySessionAdmission,
            TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailySessionAdmission>();
        services.AddSingleton<TomasAI.IFM.Domain.MarketData.Analytics.Shared.IEsDailyNativeDetector,
            TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model.EsDailyOriginalAsymmetricDetector>();
        services.AddSingleton<TomasAI.IFM.Domain.Portfolio.Fund.Command.StrategyFundOrderRegistrationProof>();
        services.AddSingleton<TomasAI.IFM.Domain.Portfolio.GeneralLedger.IPortfolioTradeAccountingApi>(
            _ => siContainer.GetInstance<TomasAI.IFM.Domain.Portfolio.GeneralLedger.IPortfolioTradeAccountingApi>());
        var developmentPortfolio = config.GetSection(DevelopmentTradingPortfolioOptions.SectionName)
        .Get<DevelopmentTradingPortfolioOptions>() ?? new DevelopmentTradingPortfolioOptions();
        services.AddSingleton(developmentPortfolio.Validate());
        services.AddSingleton<DevelopmentTradingPortfolioProvisioner>();
        services.AddSingleton<TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.IEsDailyDevelopmentPermissions>(provider =>
            ActivatorUtilities.CreateInstance<TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyDevelopmentPermissions>(provider,
                siContainer.GetInstance<TomasAI.IFM.Application.TradeBroker.Contracts.ITradeBroker>()));
        if (hostEnvironment?.IsDevelopment() == true && developmentPortfolio.Enabled && string.IsNullOrWhiteSpace(config["IFM_TEST_ACTOR_DOMAIN"]))
            services.AddHostedService<DevelopmentWorkflowAssignmentRefreshService>();
        services.AddSingleton<DevelopmentTradingPortfolioIdentityRecovery>();
        services.AddSingleton<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Development.MarketConditionAssessmentDefaultProvisioner>();
        services.AddSingleton<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Development.RegimeDiscoveryDefaultProvisioner>();
        services.AddSingleton<TomasAI.IFM.Domain.Trade.Futures.Option.Position.IronCondor.Plan.Model.StrategyRiskParameterSetResolver>(provider => new(
        provider.GetRequiredService<IDbContextFactory>(), provider.GetRequiredService<IHostEnvironment>().EnvironmentName,
        config.GetValue<Guid?>("StrategyRisk:IronCondor:ParameterSetId"),
        config.GetValue<int>("StrategyRisk:IronCondor:Version", 1)));

        services.AddSingleton<TomasAI.IFM.Domain.MarketData.Analytics.Shared.RegimeDiscovery.IFuturesAtrSnapshotReader,
            TomasAI.IFM.Domain.MarketData.Analytics.RegimeDiscovery.FuturesAtrHotCacheReader>();
        var regimeDiscoveryExecutionOptions = config.GetSection(RegimeDiscoveryExecutionOptions.SectionName)
            .Get<RegimeDiscoveryExecutionOptions>() ?? new RegimeDiscoveryExecutionOptions();
        regimeDiscoveryExecutionOptions.Validate();
        services.AddSingleton(regimeDiscoveryExecutionOptions);
        services.AddSingleton<IBoundedContextFactoryResolver, BoundedContextFactoryResolver>(_ => new BoundedContextFactoryResolver(e => GetContainerInstance(siContainer, e)!));
        services.AddSingleton<IBoundedContextFactory, BoundedContextFactory>();
        services.AddSingleton<IActorStateFactoryResolver, ActorStateFactoryResolver>(_ => new ActorStateFactoryResolver(e => GetContainerInstance(siContainer, e)!));
        services.AddSingleton<IEventSourceActorStateFactory, EventSourceActorStateFactory>();
        //services.AddSingleton<IAlgorithmBuilder, AlgorithmBuilder>();
        services.AddSingleton<IExceptionDecoratorFactory>(_ => new ExceptionDecoratorFactory(e => GetContainerInstance(siContainer, e)!));
        services.AddSingleton<IValidationDecoratorFactory>(_ => new ValidationDecoratorFactory(e => GetContainerInstance(siContainer, e)!));
        services.AddSingleton<IOptionTradeLiveFeedMap, OptionTradeLiveFeedMap>();


    }
}
