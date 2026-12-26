using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NATS.Client.Core;
using SimpleInjector;
using TomasAI.IFM.Application.Api.Server.Core.Actors.Registration;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Schema;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Actors;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Readiness;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.MarketData.TradeStrategySymbols;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.Backtesting.Messaging;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Reset;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.Backtesting.Worker.MarketData;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Domain.Application.Shared;
using TomasAI.IFM.Domain.Application.Shared.ServiceApi;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Application.MarketData.FinancialModelingPrep;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.TradeBroker;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.Supervisor.Shared.ServiceApi;
using TomasAI.IFM.Framework.MarketData.TickAggregation;
using TomasAI.IFM.Framework.MarketData.DataBento;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.MarketData.Contracts.TickAggregation;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>Composes the ordinary API actors against exact restricted run stores.
/// The run lifecycle owns financial preparation and replay admission. A null run
/// is the explicitly separate technical startup qualification path.</summary>
public static class ReplayApplicationHost
{
    internal static KeyValuePair<string, string?> CommandAuditPersistenceOverride
        => new("CommandAuditPersistence:DrainOnlyAvailableCommands", "true");

    // No transient UI tick subscribers exist in this technical host. Normal
    // aggregation/market-price/ITI publication is handled by the real publisher.
    // This does not qualify a Rust UI subscription or UI quote delivery.
    sealed class NoUiSubscriberTickSink : ITickLiveEventSink
    {
        long received;
        public long Received => Interlocked.Read(ref received);
        public ValueTask OnQuoteAsync(LiveTickQuoteServiceEvent value) { Interlocked.Increment(ref received); return ValueTask.CompletedTask; }
        public ValueTask OnTradeAsync(LiveTickTradeServiceEvent value) { Interlocked.Increment(ref received); return ValueTask.CompletedTask; }
    }
    sealed class NoExternalHttp : IHttpMessageHandlerBuilderFilter
    {
        public Action<HttpMessageHandlerBuilder> Configure(Action<HttpMessageHandlerBuilder> next) => builder =>
        { next(builder); builder.PrimaryHandler = new Reject(); };
        sealed class Reject : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
                => throw new InvalidOperationException("REPLAY.PROVIDER_HTTP_FORBIDDEN");
        }
    }
    public static async Task<int> RunAsync(string datasetPath, string manifestPath, string metadataPath, string reportPath,
        string? historyManifest = null, IReplayApplicationRun? run = null)
    {
        var supervision=((WorkerV2Kernel)(WorkerEpochProtocolScope.Current??throw new InvalidOperationException("WORKER.V2.KERNEL_REQUIRED"))).PhysicalSupervision?.Owner??throw new InvalidDataException("SUPERVISION.WORKER_REQUIRED");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(supervision.AdmissionToken);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token, run?.StartupCancellation ?? CancellationToken.None);
        var token = lifetime.Token;
        var accessKernel=(WorkerV2Kernel)(WorkerEpochProtocolScope.Current??throw new InvalidOperationException("WORKER.V2.KERNEL_REQUIRED"));
        var environmentAccess=CaseAccessComposition.RequireProcessOwner(accessKernel.Invocation);
        var ownedCleanup=new WorkerOwnedCleanup();
        ownedCleanup.Register("CleanupPhase",0,_=>{accessKernel.PhysicalSupervision!.BeginCleanupPhase();return Task.CompletedTask;});
        // Refuse before configuration, logger, Core DI, source providers or native owners can run.
        environmentAccess.RequireCompleteNormalCoverage();
        var sdkBuffers=new TomasAI.IFM.Framework.Messaging.NatsJetStream.SupervisorNatsBufferBudget(supervision);sdkBuffers.Install();
        string? error = null; object? evidence = null; var secrets = new List<string>(); string? logsDirectory = null;
        ReplayWorkerShutdownEvidence? shutdownEvidence = null;
        var stoppedDuringPreparation = false;
        var businessStarted = false;
        var hostStartupAttempted = false;
        var variables = new[] { "DOTNET_ENVIRONMENT", "ASPNETCORE_ENVIRONMENT", "POSTGRES_BACKTEST_KEY", "SCYLLADB_BACKTEST_KEY" };
        var prior = variables.ToDictionary(key => key, Environment.GetEnvironmentVariable);
        try
        {
            var manifest = await File.ReadAllBytesAsync(manifestPath, token);
            using var parsed = JsonDocument.Parse(manifest); var target = parsed.RootElement.GetProperty("Targets");
            var identity = target.GetProperty("Identity");
            var generation = new ReplayGeneration(identity.GetProperty("RunId").GetGuid(), identity.GetProperty("Generation").GetInt64());
            var targets = new BacktestingRunTargets(generation, target.GetProperty("InfrastructureInstance").GetString()!, ((WorkerV2Kernel)WorkerEpochProtocolScope.Current!).Invocation.RuntimeStateRoot ?? throw new InvalidDataException("WORKER.V2.STATE_ROOT_REQUIRED"));
            logsDirectory = Path.Combine(targets.MutableDirectory, "logs");
            targets.RequirePostgresTarget(target.GetProperty("PostgresDatabase").GetString()!);
            targets.RequireScyllaTarget(target.GetProperty("ScyllaKeyspace").GetString()!);
            targets.RequireNatsTarget(target.GetProperty("NatsAccount").GetString()!);
            if (Path.GetFullPath(target.GetProperty("MutableDirectory").GetString()!) != targets.MutableDirectory
                || target.GetProperty("RuntimePrincipal").GetString() != targets.RuntimePrincipal) throw new InvalidDataException("Foreign run targets.");
            using var metadata = JsonDocument.Parse(await File.ReadAllBytesAsync(metadataPath, token));
            using var marker = JsonDocument.Parse(metadata.RootElement.GetProperty("Owner").GetString()!);
            if (metadata.RootElement.GetProperty("State").GetString() != "Prepared"
                || marker.RootElement.GetProperty("Instance").GetString() != targets.InfrastructureInstance
                || marker.RootElement.GetProperty("RunId").GetGuid() != generation.RunId
                || marker.RootElement.GetProperty("Generation").GetInt64() != generation.Generation
                || marker.RootElement.GetProperty("TargetSha256").GetString() != Convert.ToHexStringLower(SHA256.HashData(manifest)))
                throw new InvalidDataException("Bootstrap requires the exact prepared generation.");
            var passwords = metadata.RootElement.GetProperty("Secrets");
            var observedTransport=metadata.RootElement.GetProperty("TransportIdentity");
            if(observedTransport.GetProperty("RuntimePrincipal").GetString()!=targets.RuntimePrincipal||observedTransport.GetProperty("NatsAccount").GetString()!=targets.NatsAccount)throw new InvalidDataException("ACCESS.NATS.OWNED_TRANSPORT_IDENTITY");
            NatsAuditSocketProfile.Configure(observedTransport.GetProperty("NatsServerId").GetString()!,targets.RuntimePrincipal,targets.NatsAccount,"_INBOX.IFM."+generation.RunId.ToString("N")+".g"+generation.Generation.ToString(System.Globalization.CultureInfo.InvariantCulture));
            string Secret(string key) { var secret = passwords.GetProperty(key).GetString()!; secrets.Add(secret); return secret; }
            Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", "Backtesting"); Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Backtesting");
            Environment.SetEnvironmentVariable("POSTGRES_BACKTEST_KEY", JsonSerializer.Serialize(new { userid = targets.RuntimePrincipal, password = Secret("pg") }));
            var cqlNotSelected=metadata.RootElement.TryGetProperty("SelectedResources",out var selectedResources)
                &&selectedResources.TryGetProperty("Scylla",out var cqlSelection)&&cqlSelection.GetString()=="NotSelected.FileReplay";
            if(cqlNotSelected)
            {
                if(run?.WorkloadProfile!=TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy.DailyFuturesProfile
                    ||run.InitialDataset is not {ReplayExecutable:not null,MarketArchives.Count:>0})
                    throw new InvalidDataException("HARNESS.RESOURCES.CQL_EXCLUSION_REQUIRES_DAILY_FILE_REPLAY");
                // No principal or keyspace is claimed prepared. An unexpected CQL consumer fails credential resolution.
                Environment.SetEnvironmentVariable("SCYLLADB_BACKTEST_KEY",null);
            }
            else Environment.SetEnvironmentVariable("SCYLLADB_BACKTEST_KEY", JsonSerializer.Serialize(new { userid = targets.RuntimePrincipal, password = Secret("scylla") }));
            var workspace = Directory.GetCurrentDirectory();
            run?.VerifyControllerOwnership(workspace);
            using var ownership = run is null ? StackSessionLease.Acquire(workspace, StackMode.Backtesting,
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TomasAI", "IFM", "StackOwnership"),
                LegacyDevelopmentOwnership.Read(workspace, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TomasAI", "IFM", "Development", "server-manager-session.json"))) : null;
            var dataset = run?.InitialDataset ?? JsonSerializer.Deserialize<ReplayEsDataset>(await File.ReadAllBytesAsync(datasetPath, token))!;
            var clock = new ReplayTimeProvider(dataset.InitialHistoryStartUtc, generation);
            var barrier = new ReplayCausalBarrier(generation); var registry = new ReplayCausalWorkRegistry(clock, barrier);
            registry.BindPendingBudget(supervision);
            var ordering=(run as ReplayWorkerRun??throw new InvalidDataException("ORDER.DATA_DRIVEN_WORKER_REQUIRED")).BindOrdering(clock,barrier,registry);
            ReplayCausalBarrier.Work? startupFrame = null;
            using var calibrationSources = new ReplayCalibrationSourceAdmission(clock, barrier);
            var connection = new NatsConnectionManager(NatsRequestReplyMode.SharedInbox,
                new NatsAuthOpts { Username = targets.RuntimePrincipal, Password = Secret("nats") });
            ownedCleanup.Register("NatsConnection",90,_=>connection.DisposeAsync().AsTask());
            var transport = new BacktestingNatsOptions(generation, clock, connection, registry);
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Backtesting", ContentRootPath = targets.MutableDirectory, Args = [] });
            builder.Configuration.Sources.Clear();
            var configurationFiles=((WorkerV2Kernel)WorkerEpochProtocolScope.Current!).Invocation.ConfigurationFiles??throw new InvalidDataException("WORKER.V2.CONFIGURATION_PINS_REQUIRED");
            builder.Configuration.AddJsonFile(configurationFiles.Application.Path)
                .AddJsonFile(configurationFiles.Development.Path);
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Storage:PostgresConnection"] = $"Host=127.0.0.1;Port=15432;Database={targets.PostgresDatabase};Timeout=5;Command Timeout=30",
                // Preserve bounded group commit without waiting for a physical batching timer in replay.
                [CommandAuditPersistenceOverride.Key] = CommandAuditPersistenceOverride.Value,
                ["ConnectionStrings:TradeTickQuoteDbConnection"] = $"Contact Points=127.0.0.1;Port=19042;Default Keyspace={targets.ScyllaKeyspace}",
                ["ApplicationStartup:AutoStartAfterBootstrap"] = "false", ["MarketDataHost:Enabled"] = "true",
                [TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy.ConfigurationKey] = run is null
                    ? builder.Configuration[TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy.ConfigurationKey]
                    : run.WorkloadProfile,
                ["MarketDataRecovery:Enabled"] = "true", ["MarketDataRecovery:HardRecovery:Pipeline:Enabled"] = "true",
                ["TradeBroker:Emulator:OfflineSimulation:Enabled"] = "false",
                ["AppSettings:IntrinsicTimeStrategyWorkflow:Enabled"] = run is null ? builder.Configuration["AppSettings:IntrinsicTimeStrategyWorkflow:Enabled"] : "true",
                ["AppSettings:IntrinsicTimeStrategyWorkflow:EsDailyOnly"] = run is null ? builder.Configuration["AppSettings:IntrinsicTimeStrategyWorkflow:EsDailyOnly"] : "true",
                ["AppSettings:IntrinsicTimeStrategyWorkflow:LocalDecisionRuntimeEnabled"] = run is null ? builder.Configuration["AppSettings:IntrinsicTimeStrategyWorkflow:LocalDecisionRuntimeEnabled"] : "false",
                ["AppSettings:IntrinsicTimeStrategyWorkflow:ExecuteDevelopmentOpenings"] = "false",
                ["TradeBroker:Emulator:LedgerPath"] = Path.Combine(targets.MutableDirectory, "emulator-ledger.json"),
                ["TradeBroker:Emulator:AccountAlias"] = run?.AccountAlias ?? "IFM-BACKTEST-" + generation.RunId.ToString("N"),
                ["Actors:RealtimeMailboxes:Directory"] = Path.Combine(targets.MutableDirectory, "mailboxes"),
                ["Actors:RealtimeMailboxes:Enabled"] = "false", ["Actors:SessionCapture:Enabled"] = "false",
                ["ScheduledTasks:OutputRoot"] = Path.Combine(targets.MutableDirectory, "tasks"),
                ["DatabaseBackup:OutputRoot"] = Path.Combine(targets.MutableDirectory, "backups"),
                ["Backtesting:MutableDirectory"] = targets.MutableDirectory,
                ["Backtesting:Resources:StartupCausalReceiptLimit"]=(run?.StartupCausalReceiptLimit??10_000).ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["RawFuturesStorage:Enabled"] = "true", ["RawFuturesStorage:Scope"] = "backtest-"+generation.RunId.ToString("N"),
                ["RawFuturesStorage:NatsUrl"] = BacktestingNatsOptions.DedicatedUrl,
                ["SessionCapture:Enabled"] = "false",
                // Online provider registration requires credentials. Replay
                // imports the required original calendar through its owning
                // archive coordinator below; no live FMP client may be enabled.
                ["AppSettings:Fmp:Enabled"] = "false",
                ["Logging:Console:Enabled"] = "false", ["Telemetry:Logs:Enabled"] = "false",
                ["Logging:File:Path"] = Path.Combine(targets.MutableDirectory, "logs", "ifm-apiserver-.log")
            });
            BacktestingNatsEndpointConfiguration.Apply(builder.Configuration);
            builder.Configuration.AddInMemoryCollection(BacktestingRunStoragePaths.Create(targets.MutableDirectory));
            BacktestingRunStoragePaths.Require(builder.Configuration, targets.MutableDirectory);
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            CoreServiceRegistration.ConfigureApiServer(builder, out var logger);
            builder.Services.AddSingleton<TimeProvider>(clock);
            builder.Services.AddSingleton(cqlNotSelected?TomasAI.IFM.Shared.Workloads.StorageWorkloadSelection.AuthenticatedFileReplay
                :TomasAI.IFM.Shared.Workloads.StorageWorkloadSelection.Normal);
            EsDailyHistoricalPreparationInput? historyInput = null;
            if (historyManifest is not null)
            {
                var sourceBytes = await File.ReadAllBytesAsync(historyManifest, token);
                historyInput = new(1, Path.GetFullPath(historyManifest), sourceBytes.Length,
                    Convert.ToHexStringLower(SHA256.HashData(sourceBytes)), dataset.ValueDate, dataset.Contract, generation.RunId,
                    "RawWithInitialBarCalibration.v1", run?.AccountAlias ?? "IFM-BACKTEST-" + generation.RunId.ToString("N"),
                    run?.PortfolioId ?? 101, run?.FundId ?? 701, run?.StopRiskPolicy, run?.SingleActorQualification == true);
                builder.Configuration["EsDailyArchiveBootstrap:Enabled"] = "true";
                builder.Configuration["EsDailyArchiveBootstrap:ManifestPath"] = historyInput.ManifestPath;
                builder.Configuration["EsDailyArchiveBootstrap:ManifestSha256"] = historyInput.ManifestSha256;
                builder.Configuration["ApplicationStartup:ParticipantTimeout"] = "00:30:00";
                builder.Configuration["AppSettings:Fmp:Schedule:LookbackDays"] = "1";
                builder.Configuration["AppSettings:Fmp:Schedule:ForwardDays"] = "1";
                builder.Services.AddHostedService<ReplayMarketDataStartupService>();
            }
            CoreServiceRegistration.RegisterServices(builder.Services, builder.Configuration, logger, builder.Environment, clock);
            builder.Services.AddSingleton(targets);
            var container = (Container)builder.Services.Single(d => d.ServiceType == typeof(Container)).ImplementationInstance!;
            ownedCleanup.Register("Container",70,_=>container.DisposeContainerAsync());
            container.Options.AllowOverridingRegistrations = true;
            IEmulatorLedgerStore? store = null;
            ownedCleanup.Register("LedgerStore",75,_=>{(store as IDisposable)?.Dispose();return Task.CompletedTask;});
            var emulatorClock = new BacktestingEmulatorClock(clock); var account = run?.AccountAlias ?? "IFM-BACKTEST-" + generation.RunId.ToString("N");
            using var observations = new BacktestingBrokerObservationContext(clock, registry, account);
            // Explicit technical bootstrap scenario; it is not a product default or
            // a substitute for the user's eventual frozen execution/capital input.
            var scenario = emulatorClock.CreateScenario(account, run?.InitialCapitalUsd ?? 50_000,
                run?.CommissionPerContractSideUsd ?? 1, run?.MaximumQuoteAge ?? TimeSpan.FromSeconds(2),
                futuresCashPolicy: run?.FuturesCashPolicy ?? "LegacyPrincipal.v1",
                intradayFuturesMarginPerContractUsd: run?.IntradayFuturesMarginPerContractUsd,
                slippageTicks: run?.SlippageTicks ?? 0, brokerResponseLatency: run?.BrokerResponseLatency);
            container.RegisterInstance(scenario); container.RegisterInstance<IEmulatorClock>(emulatorClock);
            // Do not resolve the cross-wired container while registrations are
            // still being composed. The normal host initializes that bridge after Build.
            container.RegisterSingleton<EmulatorLedger>(() => new(scenario, emulatorClock,
                store = container.GetInstance<IEmulatorLedgerStore>(), observations));
            container.RegisterSingleton<ITradeBroker>(() => new InteractiveBrokersEmulatorTradeBroker(
                container.GetInstance<IFrameworkOrderExecutionBroker>(), container.GetInstance<IFrameworkBrokerAccount>(), logger, clock, observations, BrokerQuoteIngressOwner.NativeReplay));
            void Replace<T>(T value) where T : class { builder.Services.RemoveAll<T>(); builder.Services.AddSingleton(value); }
            ReplayEsMarketDataOwner? marketOwner = null;
            ownedCleanup.Register("MarketOwner",60,_=>marketOwner?.DisposeAsync().AsTask()??Task.CompletedTask);
            Replace<TomasAI.IFM.Application.MarketData.Recovery.IPositionClosingQuoteSource>(new ReplayRecordedPositionClosingQuoteSource(()=>marketOwner?.ApplicationAdapter,clock,dataset));
            Replace(connection); Replace<INatsProducerOptions>(transport); Replace<INatsConsumerOptions>(transport);
            Replace<INatsJetStreamProducerOptions>(transport); Replace<INatsJetStreamConsumerOptions>(transport);
            Replace<INatsEventListenerOptions>(new NatsEventListenerOptions { Url = BacktestingNatsOptions.DedicatedUrl });
            Replace<IActorMessageOriginScope>(registry); Replace<IActorMessageCompletionObserver>(registry);
            Replace<IReplayCausalMessageTracker>(registry); Replace<IReplayDurableEffectTracker>(registry); Replace<IReplayDeferredWorkTracker>(registry);
            Replace<TomasAI.IFM.Domain.MarketData.Analytics.Shared.IEsDailyCalibrationSourceClassifier>(calibrationSources);
            Replace<IReplayClockBinding>(registry);
            ReplayAnalyticsComposition.Apply(builder.Services, clock, run?.SingleActorQualification == true);
            
            List<ReplayStartupSchedulerPump.Evidence> startupTimerDispatches=[];
            IServiceProvider? runtimeServices=null;
            builder.Services.AddSingleton(environmentAccess.Session);
            var pools=new W10ConnectionPoolPolicy(supervision);
            builder.Services.AddSingleton(supervision);builder.Services.AddSingleton(pools);
            environmentAccess.ApplyNamedSettings(builder.Services,container,()=>runtimeServices,targets.PostgresDatabase,targets.RuntimePrincipal,settingsPolicy:pools.WrapNormal);
            TomasAI.IFM.Application.Backtesting.CaseAccess.NormalEffectAccess.InstallPostgresConfigurationObserver(pools.RequireResolvedConnectionString);
            if(cqlNotSelected)
            {
                ReplayRawFactoryComposition.Apply(builder.Services,container,()=>runtimeServices,()=>marketOwner?.RawArchiveReads
                    ??throw new InvalidOperationException("Authenticated raw archive source owner is not prepared."));
                builder.Services.RemoveAll<IApplicationStartupActivities>();
                builder.Services.AddSingleton<ReplayStartupActivities>(provider=>new(
                    provider.GetRequiredService<ApiApplicationStartupActivities>(),async cancellation=>
                    {
                        await marketOwner!.BusinessSchedule.WaitForOwnersAsync(new[]{"HistoricalDailyAnalyticsInitializationService",
                            "EmaRegimeWarmupService/Daily","EmaRegimeWarmupService/Weekly","EmaRegimeWarmupService/Monthly"},
                            TimeSpan.FromSeconds(30),cancellation).ConfigureAwait(false);
                        var pumped=await ReplayStartupSchedulerPump.DispatchAsync(marketOwner!.BusinessSchedule,clock,
                            startupFrame??throw new InvalidOperationException("Normal startup causal frame is not admitted."),store!,cancellation).ConfigureAwait(false);
                        startupTimerDispatches.Add(pumped);
                        await File.WriteAllTextAsync(Path.Combine(targets.MutableDirectory,"startup-timer-dispatch.json"),JsonSerializer.Serialize(startupTimerDispatches),cancellation);
                    }));
                builder.Services.AddSingleton<IApplicationStartupActivities>(provider=>provider.GetRequiredService<ReplayStartupActivities>());
            }
            builder.Services.RemoveAll<InstrumentDefinitionRefresh>();
            builder.Services.AddSingleton(provider => new InstrumentDefinitionRefresh(
                new ReplayInstrumentDefinitionProvider(() => marketOwner?.PreparedUniverseDefinitions
                    ?? throw new InvalidOperationException("Native universe definitions are not prepared."),clock),
                provider.GetRequiredService<IInstrumentDefinitionStore>(),
                new() { FeedOptions = DatabentoFeedOptions.ForProfile(FeedDeploymentProfile.Development,"GLBX.MDP3"),
                    TradeStrategySymbolDatasets = dataset.CompanionFutures is {Count:>0} ? ["GLBX.MDP3","XCBF.PITCH"] : ["GLBX.MDP3"], Contracts = [] },
                clock,provider.GetRequiredService<ILogger<InstrumentDefinitionRefresh>>()));
            ReplayDatasetAdmission? replayAdmission = null;
            ownedCleanup.Register("SourceAdmission",10,async _=>{if(replayAdmission is not null)await replayAdmission.DisposeAsync();shutdownEvidence=shutdownEvidence is null?null:shutdownEvidence with{SourceAdmissionClosed=true};});
            if(cqlNotSelected)
            {
                builder.Services.AddSingleton(_=>new ReplayFileRawSourceHealth(()=>marketOwner??throw new InvalidOperationException("Authenticated replay raw owner is not prepared."),dataset));
                builder.Services.AddSingleton<TomasAI.IFM.Application.MarketData.Storage.IRawFuturesStorageSourceHealth>(provider=>provider.GetRequiredService<ReplayFileRawSourceHealth>());
                builder.Services.AddSingleton(provider=>new ReplayAuthenticatedArchiveTickPublisher(provider.GetRequiredService<ITickAggregationEventPublisher>(),
                    clock,barrier,provider.GetRequiredService<TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy>(),dataset,
                    ()=>provider.GetRequiredService<ReplayFileRawSourceHealth>()));
            }
            var noUiSubscribers = new NoUiSubscriberTickSink();
            builder.Services.AddSingleton<IReplayBusinessScheduler>(provider =>
            {
                _ = provider.GetRequiredService<IMarketDataApi>();
                return marketOwner?.BusinessSchedule ?? throw new InvalidOperationException("Replay market scheduler is not prepared.");
            });
            builder.Services.AddSingleton<TomasAI.IFM.Domain.Trade.Shared.Recovery.ITradeFeedRecoveryStore,
                TomasAI.IFM.Application.Storage.TradeDb.TradeFeedRecoveryStore>();
            var consoleOwner = new TomasAI.IFM.Application.Backtesting.CaseData.HarnessRunScope(generation.RunId, generation.Generation, targets.MutableDirectory);
            builder.Services.AddSingleton(consoleOwner);
            var referenceData=dataset.ReferenceData is {} referencesPackage ? ReplayReferenceServicesComposition.Apply(builder.Services,referencesPackage,clock) : null;
            if (dataset.Historical is {} historicalPackage) ReplayHistoricalServicesComposition.Apply(builder.Services, historicalPackage, clock, consoleOwner);
            builder.Services.AddSingleton(new TomasAI.IFM.Application.Backtesting.CaseData.HarnessPublicationHistory<TomasAI.IFM.Shared.StatusConsole.Events.StatusConsoleLoggedEvent>(consoleOwner, 8192));
            builder.Services.RemoveAll<TomasAI.IFM.Shared.StatusConsole.ServiceApi.IStatusConsoleEventProducer>();
            builder.Services.AddSingleton<TomasAI.IFM.Shared.StatusConsole.ServiceApi.IStatusConsoleEventProducer, ReplayObservedStatusConsoleProducer>();
            run?.ConfigureServices(builder.Services, clock, barrier);
            run?.ConfigureEffectiveWorkload(builder.Services,builder.Configuration);
            var archivePreparation=run?.WorkloadProfile==TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy.DailyFuturesProfile
                ?new ReplayArchivePreparationAdmission(clock):null;
            archivePreparation?.Apply(builder.Services);
            PortableWorkerHistoryComposition.Apply(builder.Services,clock,historyManifest);
            ReplayMarketOutlookConsoleComposition.Apply(builder.Services);
            if (historyInput is not null)
            {
                var calendarSource = dataset.EconomicCalendar ?? throw new InvalidDataException("Frozen historical calendar evidence is required.");
                builder.Services.RemoveAll<IFmpMarketDataImportCoordinator>();
                builder.Services.AddSingleton<IFmpMarketDataImportCoordinator>(provider => new ReplayCalendarPreparation(
                    calendarSource, clock, barrier, provider.GetRequiredService<IActorService>(),
                    provider.GetRequiredService<IDownloadLogCommandApi>(), dataset.AdditionalEconomicCalendars));
                if (dataset.AdditionalEconomicCalendars is { Count: > 0 } calendarUpdates)
                    builder.Services.AddSingleton<IApplicationStartupPreparation>(provider => new ReplayCalendarUpdatesPreparation(
                        calendarUpdates, clock, barrier, provider.GetRequiredService<IReplayBusinessScheduler>(),
                        provider.GetRequiredService<TomasAI.IFM.Application.MarketData.Contracts.Historical.IMarketSessionCalendar>(),
                        provider.GetRequiredService<IActorService>(), provider.GetRequiredService<IDownloadLogCommandApi>()));
                var access = new TomasAI.IFM.Application.Backtesting.Control.BacktestingParameterAccessPolicy("Backtesting", clock, barrier, targets);
                Replace<IParameterAccessPolicy>(access); container.RegisterInstance<IParameterAccessPolicy>(access);
                builder.Services.RemoveAll<IInstrumentDefinitionStore>();
                builder.Services.AddSingleton<IInstrumentDefinitionStore>(provider => new TomasAI.IFM.Domain.Reference.Repository.InstrumentDefinitionStore(
                    provider.GetRequiredService<IDbContextFactory>().ReferenceDb, provider.GetRequiredService<ITradeStrategySymbolStore>(), clock));
                builder.Services.AddSingleton<IApplicationStartupPreparation>(provider => new ReplayInstrumentCatalogPreparation(
                    () => marketOwner?.PreparedDefinitions ?? throw new InvalidOperationException("Native ES definitions are not prepared."),
                    clock, barrier, provider.GetRequiredService<IInstrumentDefinitionStore>(), provider.GetRequiredService<IDbContextFactory>().ReferenceDb,
                    provider.GetRequiredService<ILogger<TomasAI.IFM.Application.MarketData.TradeStrategySymbols.InstrumentDefinitionRefresh>>(),
                    () => marketOwner?.PreparedUniverseDefinitions ?? throw new InvalidOperationException("Native universe definitions are not prepared.")));
                builder.Services.AddSingleton<IApplicationStartupPreparation>(provider => new ReplaySecuritiesReferencePreparation(
                    provider.GetRequiredService<IMarketDataApi>(), provider.GetRequiredService<IDbContextFactory>().SecuritiesDb,
                    provider.GetRequiredService<IActorService>(), clock, barrier,dataset.Contract));
                if(cqlNotSelected)
                {
                builder.Services.AddSingleton<ReplayQualifiedIndicatorSeedPreparation>(provider => new ReplayQualifiedIndicatorSeedPreparation(
                    ()=>marketOwner?.HostAdapter??throw new InvalidOperationException("Replay seed source owner is not prepared."),
                    provider.GetRequiredService<IMarketDataApi>(),provider.GetRequiredService<IDbContextFactory>().MarketDataDb,
                    clock,barrier,dataset.Contract,run?.IndicatorSeedAsOfUtc,run?.IndicatorSeedAvailabilityContract));
                builder.Services.AddSingleton<IApplicationStartupPreparation>(provider=>provider.GetRequiredService<ReplayQualifiedIndicatorSeedPreparation>());
                }
                if(cqlNotSelected)
                {
                    builder.Services.AddSingleton(provider=>new ReplayStoredIndicatorPreparation(
                        provider.GetRequiredService<StoredSessionIndicatorWarmup>().WarmAsync,provider.GetRequiredService<IIndicatorHealthReader>(),clock,barrier,dataset.Contract));
                    builder.Services.AddSingleton<IApplicationOperationalPreparation>(provider=>provider.GetRequiredService<ReplayStoredIndicatorPreparation>());
                }
                builder.Services.AddSingleton<IApplicationOperationalPreparation>(_ => new ReplayInitialMarketPreparation(
                    () => marketOwner ?? throw new InvalidOperationException("Replay market is not prepared."),
                    () => startupFrame ?? throw new InvalidOperationException("Startup frame is not admitted.")));
                builder.Services.AddSingleton<IApplicationOperationalPreparation>(provider => new ReplayTradeRecoveryPreparation(
                    provider.GetRequiredService<TomasAI.IFM.Application.Api.Server.Core.HostedServices.TradeFeedRecoveryStartupService>(), clock, barrier));
                builder.Services.AddSingleton<IApplicationOperationalPreparation>(_ => new ReplayBrokerAccountPreparation(
                    container.GetInstance<EmulatorLedger>(), emulatorClock, observations, clock, barrier));
                builder.Services.AddSingleton<IApplicationStartupPreparation>(provider => new EsDailyHistoricalPreparation(historyInput, clock,
                    provider.GetRequiredService<IActorService>(), provider.GetRequiredService<IParameterSetsApi>(), container.GetInstance<ITradeBroker>(),
                    provider.GetRequiredService<TomasAI.IFM.Application.MarketData.Contracts.Historical.IMarketSessionCalendar>(),
                    provider.GetRequiredService<TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily.EsDailyDeploymentStore>(),
                    provider.GetRequiredService<ILogger<EsDailyHistoricalPreparation>>()));
            }
            builder.Services.RemoveAll<Microsoft.Extensions.Caching.Distributed.IDistributedCache>(); builder.Services.AddDistributedMemoryCache();
            builder.Services.AddSingleton<IHttpMessageHandlerBuilderFilter, NoExternalHttp>();
            Replace(new EsDailyNativeInputQueue(Path.Combine(targets.MutableDirectory, "es-native-inputs"), registry, clock));
            builder.Services.RemoveAll<ITickAggregationEventPublisher>();
            builder.Services.AddSingleton<ITickAggregationEventPublisher>(provider => new TickAggregationEventPublisher(provider.GetRequiredService<IActorSupervisor>(), timeProvider: clock, replayBinding: registry));
            BacktestingFileReplayProcess CreateNative(uint lane=1)
            {
                var child=new BacktestingFileReplayProcess(dataset.ReplayExecutable??throw new ReplayNoCoverageException("SeparateRustFileReplayProcess"),
                    targets.MutableDirectory,clock.Identity.RunId,clock.Identity.Generation,clock.WorkerGenerationId,dataset.ValueDate,clock.GetUtcNow(),TimeSpan.FromSeconds(supervision.Profile.IoSeconds),token,lane:lane);
                try{using var observed=System.Diagnostics.Process.GetProcessById(child.ProcessId);accessKernel.PhysicalSupervision!.SuperviseProcess(WorkerV2Files.Inspect(observed));return child;}
                catch{child.Dispose();throw;}
            }
            if (run is not null)builder.Services.AddSingleton<IReplayNativeServices>(_ => CreateNative());
            builder.Services.AddSingleton<ReplayDatasetAdmission>(provider => replayAdmission = new(
                provider.GetRequiredService<DatasetWorkerAdmissionRegistry>(), clock, dataset.ValueDate, dataset.Version,
                (admissions, identity) => (marketOwner
                    ?? throw new InvalidOperationException("REPLAY.MARKET_OWNER_NOT_PREPARED"))
                    .BindDatasetAdmission(admissions, identity), dataset.CompanionFutures is { Count: > 0 } ? ["GLBX.MDP3", "XCBF.PITCH"] : ["GLBX.MDP3"]));
            builder.Services.RemoveAll<IMarketDataApi>(); builder.Services.AddSingleton<IMarketDataApi>(provider =>
            {
                var databases = provider.GetRequiredService<IDbContextFactory>();
                var options = new DatabentoMarketDataRuntimeOptions { FeedOptions = DatabentoFeedOptions.ForProfile(FeedDeploymentProfile.Development, "GLBX.MDP3"), Contracts = [] };
                var actorBootstrap = ActorSystemBootstrap.For(provider.GetRequiredService<IActorSupervisor>());
                marketOwner = ReplayEsMarketDataOwner.PrepareAsync(dataset, clock, barrier, registry,
                    cqlNotSelected?provider.GetRequiredService<ReplayAuthenticatedArchiveTickPublisher>():provider.GetRequiredService<ITickAggregationEventPublisher>(), new TickQuoteBufferPool(run?.QuoteProjection is{} projection?[(1,8),(projection.Capacity,8)]:[(1,8)]),
                    noUiSubscribers, container.GetInstance<EmulatorLedger>(), emulatorClock, () => actorBootstrap.BusinessIsActive,
                    run?.MaximumQuoteAge ?? TimeSpan.FromSeconds(2), TimeSpan.FromMinutes(12), token,
                    ReplayNormalReferencePersistence.Resolve(provider,options),
                    new(provider.GetRequiredService<TomasAI.IFM.Application.MarketData.Subscriptions.Persistence.IDurableSubscriptionIntentStore>(), databases.MarketDataServiceDb),
                    new(databases.MarketDataDb, databases.MarketDataServiceDb),
                    provider.GetRequiredService<TomasAI.IFM.Domain.Trade.Shared.Recovery.ITradeFeedRecoveryStore>(),
                    () => actorBootstrap.IsComplete && !actorBootstrap.BusinessIsActive,
                    replayNativeServices: run is null ? null : provider.GetRequiredService<IReplayNativeServices>(),quoteProjection:run?.QuoteProjection, calibration:calibrationSources, stageTimings:run is null ? null : new ReplayStageTimings(),
                    nativeLaneFactory: run is null ? null : lane => lane == TomasAI.IFM.Application.MarketData.Rust.Delivery.MarketDataLane.FuturesGlbx
                        ? provider.GetRequiredService<IReplayNativeServices>() : CreateNative(2),
                    historical: dataset.Historical is null ? null : new ReplayHistoricalServiceBinding(
                        () => provider.GetRequiredService<IMarketDataHistoricalApi>(), () => provider.GetRequiredService<TomasAI.IFM.Application.MarketData.Historical.HistoricalDataLoader>()),
                    referenceRefresh: () => provider.GetRequiredService<InstrumentDefinitionRefresh>(),referenceData:referenceData).GetAwaiter().GetResult();
                marketOwner.BindProductCatalog(new StoredInstrumentDefinitionSymbolCatalog(provider.GetRequiredService<IInstrumentDefinitionStore>()));
                // Use the ordinary supervised-source fence for the exact replay epoch.
                provider.GetRequiredService<ReplayDatasetAdmission>().Admit();
                return marketOwner.Api;
            });
            var app = builder.Build();
            ownedCleanup.Register("Actors",20,async cleanupToken=>{if(hostStartupAttempted)await app.Services.GetRequiredService<ISupervisorManagedActorLifecycle>().ShutdownActorsAsync(cleanupToken);shutdownEvidence=shutdownEvidence is null?null:shutdownEvidence with{ActorsJoined=true};});
            ownedCleanup.Register("Supervisor",30,async cleanupToken=>{if(hostStartupAttempted)await app.Services.GetRequiredService<ISupervisorBootstrap>().StopSupervisorAsync(cleanupToken);shutdownEvidence=shutdownEvidence is null?null:shutdownEvidence with{SupervisorStopped=true};});
            ownedCleanup.Register("ApplicationStop",40,async cleanupToken=>{if(hostStartupAttempted)await app.StopAsync(cleanupToken);shutdownEvidence=shutdownEvidence is null?null:shutdownEvidence with{ApplicationStopped=true};});
            ownedCleanup.Register("ApplicationDispose",80,_=>app.DisposeAsync().AsTask());
            runtimeServices=app.Services;
            run?.ConfigureEndpoints(app);
            Exception? applicationFailure = null;
            try
            {
                // All schema creation is in the exact reset-owned stores. No
                // Development data, financial journals or snapshots are imported.
                app.Services.UseSimpleInjector(container);
                ordering.RequireClockOwner("MicrosoftDI.TimeProvider",app.Services.GetRequiredService<TimeProvider>());
                ordering.RequireClockOwner("SimpleInjector.TimeProvider",container.GetInstance<TimeProvider>());
                ordering.RequireClockOwner("ActorReplayClockBinding",app.Services.GetRequiredService<IReplayClockBinding>().BusinessClock);
                ordering.RequireClockOwner("EmulatorClock",emulatorClock.BusinessClock);
                // Resolve directly so a composition failure retains its cause;
                // the compatibility storage adapter otherwise returns null.
                _ = container.GetInstance<TomasAI.IFM.Shared.Storage.IObjectRepository<TomasAI.IFM.Application.Storage.ReferenceDb.ReferenceDbContext>>();
                await WorkerEpochProtocolScope.Current!.RequireAsync(WorkerEpochEffect.Startup,token);
                await app.Services.GetRequiredService<ApplicationSchemaInitializer>().InitializeAsync(token);
                await WorkerEpochProtocolScope.Current!.RequireAsync(WorkerEpochEffect.Startup,token);
                await ReplayApplicationStartupGate.RunAsync(run, app.Services, clock, async () =>
                {
                var bootstrap = ActorSystemBootstrap.For(app.Services.GetRequiredService<IActorSupervisor>()); bootstrap.RequireCoordinatedStartup();
                archivePreparation?.Configure(bootstrap);
                hostStartupAttempted = true;
                await WorkerEpochProtocolScope.Current!.RequireAsync(WorkerEpochEffect.Startup,token);
                await app.StartAsync(token);
                await WorkerEpochProtocolScope.Current!.RequireAsync(WorkerEpochEffect.Startup,token);
                ((WorkerV2Kernel)WorkerEpochProtocolScope.Current!).NormalStarted();
                await app.MapEventModelActorsAsync(logger, token);
                if (!await app.Services.GetRequiredService<IApplicationBootstrapReadiness>().IsHealthyAsync(token)) throw new InvalidOperationException("Full actor bootstrap health did not qualify.");
                bootstrap.Complete(); await bootstrap.ActivateControlPlaneAsync(token);
                app.Services.GetRequiredService<ActorRuntimeStartupSignal>().Complete();
                if (bootstrap.BusinessIsActive || store is null || store.Load() is not null || noUiSubscribers.Received != 0)
                    throw new InvalidDataException("Business, tick or financial processing occurred during bootstrap, or its ledger was not verified.");
                object? startupEvidence = null;
                if (historyInput is not null)
                {
                    var root = barrier.BeginFrame(generation, 1);
                    startupFrame = root;
                    using (registry.EnterRoot(root))
                    {
                        registry.ConfigureFrameReceiptLimit(root,run?.StartupCausalReceiptLimit??10_000);
                        var accepted = await app.Services.GetRequiredService<IApplicationCommandApi>().StartApplicationAsync(dataset.ValueDate).WaitAsync(token);
                        if (!accepted.Success) throw new InvalidOperationException("Normal StartApplication rejected: " + accepted.ErrorMessage);
                        var statuses = app.Services.GetRequiredService<IApplicationStartupStatusStore>();
                        ApplicationStartupStatus current;
                        var progress = System.Diagnostics.Stopwatch.StartNew(); var completedActivities = -1;
                        while (true)
                        {
                            current = statuses.Current;
                            if (current.CommandId == accepted.Value && current.Activities.Length != completedActivities)
                            {
                                completedActivities = current.Activities.Length; progress.Restart();
                                await File.WriteAllTextAsync(reportPath + ".startup-status.json", JsonSerializer.Serialize(current), token);
                            }
                            if (current.CommandId == accepted.Value && current.State is ApplicationLifecycleState.Running
                                or ApplicationLifecycleState.Failed or ApplicationLifecycleState.Degraded or ApplicationLifecycleState.ScheduledStopped) break;
                            if (current.Activities.Any(row => row.Activity == ApplicationStartupActivity.ResolveAuthority && row.IsSatisfied)
                                && progress.Elapsed > TimeSpan.FromMinutes(5))
                                throw new TimeoutException("Historical startup made no activity progress for five physical minutes: "
                                    + JsonSerializer.Serialize(current) + "; ordered ITI: " + FuturesItiOrderedIngress.StatusReason);
                            await Task.Delay(TimeSpan.FromMilliseconds(250), TimeProvider.System, token);
                        }
                        startupEvidence = current;
                        if (current.State != ApplicationLifecycleState.Running)
                            throw new InvalidOperationException("Normal historical application startup did not qualify: " + JsonSerializer.Serialize(current));
                        businessStarted = true;
                        if (run is not null)
                            await run.PrepareCapitalAsync(new(app.Services, marketOwner!, container.GetInstance<EmulatorLedger>(), store!,
                                clock, barrier, registry, current, app.Urls.Single()), token).ConfigureAwait(false);
                        var activated=await ReplayStartupSchedulerPump.DispatchAsync(marketOwner!.BusinessSchedule,clock,root,store!,token).ConfigureAwait(false);
                        startupTimerDispatches.Add(activated);
                        await File.WriteAllTextAsync(Path.Combine(targets.MutableDirectory,"startup-timer-dispatch.json"),JsonSerializer.Serialize(startupTimerDispatches),token);
                        root.CompleteAfterDurableEffectsRegistered();
                        await barrier.WaitForQuiescenceAsync(token);
                        await File.WriteAllTextAsync(Path.Combine(targets.MutableDirectory,"startup-causal-receipt-usage.json"),JsonSerializer.Serialize(registry.CaptureUsage()),token);
                    }
                    if (run is not null)
                        await run.ReplayAndReconcileAsync(new(app.Services, marketOwner!, container.GetInstance<EmulatorLedger>(), store!,
                            clock, barrier, registry, (ApplicationStartupStatus)startupEvidence!, app.Urls.Single()), token).ConfigureAwait(false);
                }
                evidence = new { Actors = app.Services.GetRequiredService<IActorRegistry>().ActorTypes.Length, bootstrap.IsComplete,
                    bootstrap.BusinessIsActive, generation.RunId, generation.Generation, targets.PostgresDatabase, targets.ScyllaKeyspace,
                    targets.NatsAccount, MarketInitialInputs = marketOwner?.InitialHistoryInputs, LogicalUtc = clock.GetUtcNow(), OrdersCreated = run is null ? false : (bool?)null,
                    Startup = startupEvidence };
                }, token).ConfigureAwait(false);
            }
            catch (Exception failure) { applicationFailure = failure; throw; }
            finally
            {
                shutdownEvidence = new(TimeProvider.System.GetUtcNow(),clock.GetUtcNow(),null,barrier.OutstandingCount,
                    businessStarted ? app.Services.GetService<EsDailyNativeIntake>()?.Failure : null);
                try
                {
                var physicalCleanup=ownedCleanup.Start(supervision,accessKernel.TrackOwnedTask,sdkBuffers.BeginEstablishedCleanup);
                await supervision.RunCleanupAsync(async _=>{await physicalCleanup;return true;});
                shutdownEvidence = shutdownEvidence with { NativeJoined = true, ResourcesReleased = true, PhysicalCompletedAtUtc = TimeProvider.System.GetUtcNow() };
                ((WorkerV2Kernel)WorkerEpochProtocolScope.Current!).NormalJoined();
                }
                catch (Exception cleanupFailure) when (applicationFailure is not null)
                { throw new AggregateException("Backtesting execution and cleanup both failed.",applicationFailure,cleanupFailure); }
                finally { shutdownEvidence = shutdownEvidence with { LogicalAfterUtc = clock.GetUtcNow() }; }
            }
        }
        catch (OperationCanceledException failure) when (ReplayWorkerShutdownEvidence.IsCleanStartupStop(failure,
            run?.StartupCancellation.IsCancellationRequested == true,deadline.IsCancellationRequested,shutdownEvidence))
        { stoppedDuringPreparation = true; }
        catch (Exception failure)
        { error = failure.ToString(); foreach (var secret in secrets) error = error.Replace(secret, "[redacted]", StringComparison.Ordinal); if (error.Length > 14000) error = error[..14000]; }
        finally
        {
            // Also covers failures during configuration/DI or Build, before the inner host lifetime exists.
            try{var remainingCleanup=ownedCleanup.Start(supervision,accessKernel.TrackOwnedTask,sdkBuffers.BeginEstablishedCleanup);await supervision.RunCleanupAsync(async _=>{await remainingCleanup;return true;});}
            catch(Exception cleanupError){error=(error is null?"":error+Environment.NewLine)+"Owned cleanup incomplete: "+cleanupError.GetType().Name;}
            // Retain bounded, redacted diagnostics before the parent retires
            // this exact run directory; cleanup must not erase failure evidence.
            if (logsDirectory is not null && Directory.Exists(logsDirectory))
            {
                try
                {
                    var retained = new System.Text.StringBuilder();
                    foreach (var path in Directory.EnumerateFiles(logsDirectory, "*.log").Order(StringComparer.Ordinal).TakeLast(2))
                    {
                        using var input = new StreamReader(TomasAI.IFM.Application.Backtesting.CaseAccess.NormalFileEffects.OpenStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
                        var tail = new Queue<string>();
                        while (input.ReadLine() is { } line) { tail.Enqueue(line); if (tail.Count > 2000) tail.Dequeue(); }
                        foreach (var line in tail)
                        {
                            var safe = line;
                            foreach (var secret in secrets) safe = safe.Replace(secret, "[redacted]", StringComparison.Ordinal);
                            if (retained.Length + safe.Length > 4 * 1024 * 1024) break;
                            retained.AppendLine(safe);
                        }
                    }
                    await File.WriteAllTextAsync(reportPath + ".startup.log", retained.ToString());
                }
                catch (Exception captureError)
                {
                    var detail = captureError.Message;
                    foreach (var secret in secrets) detail = detail.Replace(secret, "[redacted]", StringComparison.Ordinal);
                    error = (error is null ? "" : error + Environment.NewLine) + "Qualification log retention failed: " + detail;
                }
            }
            foreach (var variable in prior) Environment.SetEnvironmentVariable(variable.Key, variable.Value);
        }
        var report = new { Status = error is not null ? "Failed" : stoppedDuringPreparation ? "Stopped" : "Passed", Scope = run is null ? "FullApiActorsFreshGenerationBootstrapOnly" : "RunOwnedApiExecution", Evidence = evidence,
            StoppedDuringPreparation = stoppedDuringPreparation, HostedStartupAttempted = hostStartupAttempted, Shutdown = shutdownEvidence,
            SdkBuffers=sdkBuffers.Snapshot(), Error = error, HistoricalStrategyRoundTripQualified = false, PublicLauncherQualified = false, PaidData = false, LiveOrders = false };
        await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        return error is null ? 0 : 1;
    }
}
