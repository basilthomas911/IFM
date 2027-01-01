using Microsoft.Extensions.DependencyInjection.Extensions;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Actors;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Readiness;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.Application;

/// <summary>The Application command is the only owner of business-service activation.</summary>
public sealed class ApplicationBusinessServices(IServiceProvider provider, IActorSupervisor supervisor,
    IActorRuntimeStartupSignal actors, IApplicationBootstrapReadiness readiness,
    ILogger<ApplicationBusinessServices> logger, ApplicationAnalyticsScope? scope = null,
    TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy? workload = null)
{
    readonly SemaphoreSlim activation = new(1, 1);
    bool started;
    bool prepared;

    public async Task PrepareAsync(CancellationToken token)
    {
        await actors.WaitAsync(token).ConfigureAwait(false);
        if (!await readiness.IsHealthyAsync(token).ConfigureAwait(false))
            throw new InvalidOperationException("Operational initialization requires healthy system bootstrap.");
        await activation.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (prepared) return;
            var bootstrap = ActorSystemBootstrap.For(supervisor);
            if (scope is not null)
            {
                scope.RequireClock(provider.GetRequiredService<TimeProvider>());
                bootstrap.ConfigurePreparationCommands(scope.PreparationCommands);
                bootstrap.ConfigureStartupActors(scope.PreparationReadActors);
            }
            bootstrap.ConfigureStartupActors(provider.GetRequiredService<IActorRegistry>().ActorTypes
                .Select(type => type.IsGenericType ? type.GetGenericArguments()[0] : type)
                .Where(IsInitializationActor).Select(type => type.GetField("ActorName")?.GetValue(null) as string
                    ?? (type.Name.EndsWith("Actor", StringComparison.Ordinal) ? type.Name[..^5] : type.Name)));
            await bootstrap.ActivateStartupAsync(token).ConfigureAwait(false);
            if (provider.GetService<ApplicationBusinessPreparation>() is { } preparation)
                await preparation.RunAsync(token).ConfigureAwait(false);
            foreach (var service in provider.GetServices<IHostedService>().OfType<DeferredBusinessService>()
                .Where(service => (workload??TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy.Full).RunsService(service.ServiceName)
                    && (scope?.Initializes(service.Inner.GetType()) ?? IsInitializationService(service.Inner.GetType()))))
                await service.ActivateAsync(token).ConfigureAwait(false);
            prepared = true;
            logger.LogInformation("Startup feed and indicator initialization activated; ordinary business processing remains blocked.");
        }
        finally { activation.Release(); }
    }

    public async Task StartAsync(CancellationToken token)
    {
        await actors.WaitAsync(token).ConfigureAwait(false);
        if (!await readiness.IsHealthyAsync(token).ConfigureAwait(false))
            throw new InvalidOperationException("Application business activation requires healthy system bootstrap.");
        await provider.GetRequiredService<IApplicationOperationalReadiness>().WaitAsync(token).ConfigureAwait(false);
        await activation.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (started) return;
            logger.LogInformation("Operational feeds and indicator seeds qualified; releasing ordinary business actors and workers.");
            await ActorSystemBootstrap.For(supervisor).ActivateAsync(token).ConfigureAwait(false);
            await provider.GetRequiredService<DevelopmentApplicationStartup>().RunAsync(token).ConfigureAwait(false);
            foreach (var service in provider.GetServices<IHostedService>().OfType<DeferredBusinessService>())
                if (scope?.Runs(service.Inner.GetType()) != false && (workload??TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy.Full).RunsService(service.ServiceName))
                    await service.ActivateAsync(token).ConfigureAwait(false);
            started = true;
            logger.LogInformation("Application command activated all business startup services.");
        }
        finally { activation.Release(); }
    }

    public static void Coordinate(IServiceCollection services)
    {
        services.TryAddSingleton<ApplicationBusinessServices>();
        services.TryAddSingleton<IApplicationOperationalReadiness, ApplicationOperationalReadiness>();
        services.TryAddSingleton<DevelopmentApplicationStartup>();
        for (var index = 0; index < services.Count; index++)
        {
            var descriptor = services[index];
            if (descriptor.ServiceType != typeof(IHostedService)) continue;
            services[index] = ServiceDescriptor.Singleton<IHostedService>(provider =>
            {
                var instance = (IHostedService)(descriptor.ImplementationInstance
                    ?? descriptor.ImplementationFactory?.Invoke(provider)
                    ?? ActivatorUtilities.CreateInstance(provider, descriptor.ImplementationType!));
                return IsInfrastructure(instance.GetType()) ? instance : new DeferredBusinessService(instance, descriptor.ImplementationType is not null);
            });
        }
    }

    internal static bool IsInfrastructure(Type type)
        => type.Namespace?.StartsWith("TomasAI.IFM.", StringComparison.Ordinal) != true
            || type.Name is "DeploymentIdentityEnforcementService" or "WorkflowRuntimePreparationService"
                or "FuturesMarketSessionAuthorityHostedService" or "ApplicationStartupCommandDispatcher" or "FileArchiveStorageStartup";

    internal static bool IsInitializationActor(Type type)
        => type != typeof(TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily.EsDailyDeploymentCommandActor)
            && (type.Namespace?.StartsWith("TomasAI.IFM.Domain.MarketData.", StringComparison.Ordinal) == true
                || type.Namespace?.StartsWith("TomasAI.IFM.Domain.Reference.", StringComparison.Ordinal) == true);

    internal static bool IsInitializationService(Type type)
        => type.Name is "MarketDataClientReceiver" or "RawFuturesStorageConsumer" or "RawFuturesEodCoalescer"
            or "EmaRegimeWarmupService" or "SessionAnalyticsStartupService" or "HistoricalDailyAnalyticsInitializationService"
            or "MarketOutlookUpdateProcessor" or "LatestMarketOutlookSnapshotPublisher" or "MarketOutlookConsolePublisher"
            or "DevelopmentOptionChainParameterSeeder" or "DatabentoMarketDataWatchdogService" or "VxBootstrapPriceService"
            or "RealtimePublicationRecoveryService" or "TradeFeedRecoveryStartupService" or "OptionChainBackgroundUpdater";
}

/// <summary>Preserves host supervision and shutdown while holding all business execution behind Application startup.</summary>
public sealed class DeferredBusinessService(IHostedService inner, bool disposeInner = false) : BackgroundService
{
    readonly TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly TaskCompletionSource initialized = new(TaskCreationOptions.RunContinuationsAsynchronously);
    bool started;
    internal IHostedService Inner => inner;
    public string ServiceName => inner.GetType().Name;
    public bool IsActivated => started;

    public async Task ActivateAsync(CancellationToken token)
    {
        release.TrySetResult();
        await initialized.Task.WaitAsync(token).ConfigureAwait(false);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await release.Task.WaitAsync(stoppingToken).ConfigureAwait(false);
            if (inner is IHostedLifecycleService lifecycle) await lifecycle.StartingAsync(stoppingToken).ConfigureAwait(false);
            started = true;
            await inner.StartAsync(stoppingToken).ConfigureAwait(false);
            if (inner is IHostedLifecycleService startedLifecycle) await startedLifecycle.StartedAsync(stoppingToken).ConfigureAwait(false);
            initialized.TrySetResult();
            if (inner is BackgroundService { ExecuteTask: { } execution }) await execution.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { initialized.TrySetCanceled(stoppingToken); }
        catch (Exception error) { initialized.TrySetException(error); throw; }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        if (started)
        {
            if (inner is IHostedLifecycleService lifecycle) await lifecycle.StoppingAsync(cancellationToken).ConfigureAwait(false);
            await inner.StopAsync(cancellationToken).ConfigureAwait(false);
            if (inner is IHostedLifecycleService stoppedLifecycle) await stoppedLifecycle.StoppedAsync(cancellationToken).ConfigureAwait(false);
        }
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    public override void Dispose()
    {
        if (disposeInner && inner is IDisposable disposable) disposable.Dispose();
        base.Dispose();
    }
}
