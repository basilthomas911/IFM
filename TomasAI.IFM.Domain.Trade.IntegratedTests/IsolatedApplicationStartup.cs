using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Domain.Application.Shared;
using TomasAI.IFM.Domain.Application.Shared.ServiceApi;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Domain.Trade.IntegratedTests;

/// <summary>
/// Provider-free lifecycle for transport/persistence qualification. These tests supply frozen
/// selection evidence and have no provider subscriptions. Explicitly requested clock workers are
/// activated only through the persisted StartApplication command and Application event actor.
/// </summary>
internal sealed class IsolatedApplicationStartup(IActorSupervisor supervisor) : IApplicationStartupActivities
{
    IReadOnlyList<TomasAI.IFM.Application.Api.Server.Core.Startup.Application.DeferredBusinessService> businessWorkers = [];
    static ValueTask<ApplicationStartupActivityOutcome> Satisfied(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ApplicationStartupActivityOutcome.AlreadySatisfied);
    }

    public async ValueTask<ApplicationStartupActivityOutcome> ResolveAuthorityAsync(ApplicationStartupContext context, CancellationToken token)
    {
        await ActorSystemBootstrap.For(supervisor).ActivateStartupAsync(token);
        return ApplicationStartupActivityOutcome.AlreadySatisfied;
    }
    public ValueTask<ApplicationStartupActivityOutcome> ReconcileReferenceDataAsync(ApplicationStartupContext context, CancellationToken token) => Satisfied(token);
    public ValueTask<ApplicationStartupActivityOutcome> ReconcileCurrentContractsAsync(ApplicationStartupContext context, CancellationToken token) => Satisfied(token);
    public ValueTask<ApplicationStartupActivityOutcome> StartMarketDataAsync(ApplicationStartupContext context, CancellationToken token) => Satisfied(token);
    public ValueTask<ApplicationStartupActivityOutcome> WarmHistoricalAnalyticsAsync(ApplicationStartupContext context, CancellationToken token) => Satisfied(token);
    public ValueTask<ApplicationStartupActivityOutcome> StartRealtimeAnalyticsAsync(ApplicationStartupContext context, CancellationToken token) => Satisfied(token);
    public async ValueTask<ApplicationStartupActivityOutcome> QualifyOperationalStateAsync(ApplicationStartupContext context, CancellationToken token)
    {
        await ActorSystemBootstrap.For(supervisor).ActivateAsync(token);
        foreach (var worker in businessWorkers)
            await worker.ActivateAsync(token);
        return ApplicationStartupActivityOutcome.AlreadySatisfied;
    }

    /// <summary>Functional actor fixtures must complete the persisted Application startup before sending business commands.</summary>
    internal static async Task StartHostAsync(TomasAI.IFM.IntegrationTesting.KestrelWebApplicationFactory<TomasAI.IFM.Application.Api.Server.ApiServerEntryPoint> host)
    {
        _ = host.CreateClient();
        await StartAsync(host.Services);
    }

    internal static async Task StartAsync(IServiceProvider services, Type[]? workerTypes = null)
    {
        var bootstrap = ActorSystemBootstrap.For(services.GetRequiredService<IActorSupervisor>());
        if (!bootstrap.IsComplete) throw new InvalidOperationException("Isolated actor bootstrap has not completed.");
        var container = services.GetRequiredService<SimpleInjector.Container>();
        var actorContext = (TomasAI.IFM.Domain.Application.Event.Actor.IApplicationEventContext)
            container.GetInstance<IEventActorContext<TomasAI.IFM.Domain.Application.Event.Actor.ApplicationEventActor>>();
        if (actorContext.StartupActivities is not IsolatedApplicationStartup)
            throw new InvalidOperationException($"Unexpected isolated startup adapter: {actorContext.StartupActivities.GetType().FullName}");
        ((IsolatedApplicationStartup)actorContext.StartupActivities).businessWorkers = (workerTypes ?? [])
            .Select(type => services.GetServices<Microsoft.Extensions.Hosting.IHostedService>()
                .OfType<TomasAI.IFM.Application.Api.Server.Core.Startup.Application.DeferredBusinessService>()
                .Single(value => value.ServiceName == type.Name)).ToArray();
        if (!ReferenceEquals(actorContext.Supervisor, services.GetRequiredService<IActorSupervisor>())
            || !ReferenceEquals(actorContext.StartupStatusStore, services.GetRequiredService<IApplicationStartupStatusStore>()))
            throw new InvalidOperationException("Isolated Application actor and host must share the supervisor and startup status store.");
        var result = await services.GetRequiredService<IApplicationCommandApi>().StartApplicationAsync(new DateOnly(2026, 12, 4))
            .WaitAsync(TimeSpan.FromSeconds(30));
        if (!result.Success) throw new InvalidOperationException($"Isolated StartApplication failed: {result.ErrorMessage}");
        var store = services.GetRequiredService<IApplicationStartupStatusStore>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (true)
        {
            var status = store.Current;
            if (status.CommandId == result.Value && status.CompletedAtUtc is not null)
            {
                if (status.State != ApplicationLifecycleState.Running || !bootstrap.BusinessIsActive)
                    throw new InvalidOperationException($"Isolated StartApplication did not qualify: {status.Summary}");
                return;
            }
            try { await store.WaitForChangeAsync(status, timeout.Token); }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested)
            { throw new TimeoutException($"Isolated StartApplication {result.Value} timed out. Last status: {System.Text.Json.JsonSerializer.Serialize(store.Current)}"); }
        }
    }
}
