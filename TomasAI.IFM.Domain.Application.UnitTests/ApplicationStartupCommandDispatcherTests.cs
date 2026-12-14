using TomasAI.IFM.Application.Api.Server.Core.Startup.Actors;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Readiness;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Domain.Application.Shared.ServiceApi;
using TomasAI.IFM.Domain.Application.Event;
using TomasAI.IFM.Domain.Application.Shared;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.StatusConsole;
using TomasAI.IFM.Shared.StatusConsole.ServiceApi;

namespace TomasAI.IFM.Domain.Application.Actor.UnitTests;

public sealed class ApplicationStartupCommandDispatcherTests
{
    [Fact]
    public async Task FailedCurrentSessionRetriesAutomaticallyThenStopsRetryingOnceRunning()
    {
        var lifetime = new TestLifetime();
        var status = new ApplicationStartupStatusStore();
        var calls = 0;
        var api = new RecordingCommandApi { OnAccepted = (id,date) => status.Set(new()
        {
            CommandId = id,ValueDate = date,StartedAtUtc = DateTime.UtcNow,
            State = Interlocked.Increment(ref calls) == 1 ? ApplicationLifecycleState.Failed : ApplicationLifecycleState.Running
        }) };
        using var dispatcher = Create(lifetime,new ConstantReadiness(true),api,true,statusStore:status);
        await dispatcher.StartAsync(default);
        lifetime.SignalStarted();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        while(status.Current.State != ApplicationLifecycleState.Running) await Task.Delay(50,deadline.Token);
        Assert.Equal(2,api.Count);
        await Task.Delay(1200,deadline.Token);
        Assert.Equal(2,api.Count);
        await dispatcher.StopAsync(default);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Weekend_host_reconciles_reopening_once_through_StartApplication(bool valueDateChanges)
    {
        var lifetime = new TestLifetime();
        var authority = new TestAuthority();
        var initial = authority.Current.OperationalValueDate;
        var reopenedDate = valueDateChanges ? initial.AddDays(1) : initial;
        authority.Current = authority.Current with { ActiveValueDate = null };
        var status = new ApplicationStartupStatusStore();
        var api = new RecordingCommandApi { OnAccepted = (id, date) => status.Set(new()
        {
            State = authority.Current.ActiveValueDate is null ? ApplicationLifecycleState.ScheduledStopped : ApplicationLifecycleState.Running,
            ValueDate = date, CommandId = id, StartedAtUtc = DateTime.UtcNow
        }) };
        var readiness = new MutableReadiness { Healthy = true };
        using var dispatcher = Create(lifetime, readiness, api, true, statusStore: status, authority: authority);
        await dispatcher.StartAsync(default);
        lifetime.SignalStarted();
        await api.Accepted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        authority.Current = authority.Current with { OperationalValueDate = reopenedDate, ActiveValueDate = null };
        await Task.Delay(1100);
        Assert.Equal(1, api.Count);
        readiness.Healthy = false;
        authority.Current = authority.Current with { ActiveValueDate = reopenedDate };
        await Task.Delay(1100);
        Assert.Equal(1, api.Count);
        readiness.Healthy = true;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        while (api.Count < 2 || status.Current.ValueDate != reopenedDate
            || status.Current.State != ApplicationLifecycleState.Running)
            await Task.Delay(20, deadline.Token);
        Assert.Equal(reopenedDate, status.Current.ValueDate);
        Assert.Equal(ApplicationLifecycleState.Running, status.Current.State);
        await Task.Delay(1100);
        Assert.Equal(2, api.Count);
        await dispatcher.StopAsync(default);
    }

    [Fact]
    public async Task Healthy_bootstrap_dispatches_exactly_once_after_application_started()
    {
        var lifetime = new TestLifetime();
        var statusStore = new ApplicationStartupStatusStore();
        var commandApi = new RecordingCommandApi
        {
            OnAccepted = (commandId, valueDate) => statusStore.Set(new()
            {
                State = ApplicationLifecycleState.Starting,
                ValueDate = valueDate,
                CommandId = commandId,
                StartedAtUtc = DateTime.UtcNow,
                Summary = "Application startup activities are executing."
            })
        };
        var dispatcher = Create(
            lifetime, new ConstantReadiness(true), commandApi, enabled: true, statusStore: statusStore);

        await dispatcher.StartAsync(CancellationToken.None);
        Assert.Equal(0, commandApi.Count);

        lifetime.SignalStarted();
        await commandApi.Accepted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        lifetime.SignalStarted();
        await Task.Delay(50);

        Assert.Equal(1, commandApi.Count);
        await dispatcher.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Dispatcher_waits_for_actor_runtime_completion_without_polling()
    {
        var lifetime = new TestLifetime();
        var actorStartup = new ActorRuntimeStartupSignal();
        var commandApi = new RecordingCommandApi();
        var dispatcher = Create(
            lifetime,
            new ConstantReadiness(true),
            commandApi,
            enabled: true,
            actorStartup: actorStartup);

        await dispatcher.StartAsync(CancellationToken.None);
        lifetime.SignalStarted();
        await Task.Delay(50);
        Assert.Equal(0, commandApi.Count);

        actorStartup.Complete();
        await commandApi.Accepted.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(1, commandApi.Count);
        await dispatcher.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Disabled_dispatcher_never_posts_a_command()
    {
        var lifetime = new TestLifetime();
        var commandApi = new RecordingCommandApi();
        var dispatcher = Create(lifetime, new ConstantReadiness(true), commandApi, enabled: false);

        await dispatcher.StartAsync(CancellationToken.None);
        lifetime.SignalStarted();
        await Task.Delay(50);

        Assert.Equal(0, commandApi.Count);
        await dispatcher.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Dispatch_exception_is_reported_without_terminating_the_hosted_service()
    {
        var lifetime = new TestLifetime();
        var console = new TestConsole();
        var dispatcher = Create(
            lifetime,
            new ConstantReadiness(true),
            new ThrowingCommandApi(),
            enabled: true,
            statusConsole: console);

        await dispatcher.StartAsync(CancellationToken.None);
        lifetime.SignalStarted();

        Assert.Equal(10013, await console.ErrorCode.Task.WaitAsync(TimeSpan.FromSeconds(2)));
        await dispatcher.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Shutdown_before_application_started_completes_without_cancellation()
    {
        var dispatcher = Create(
            new TestLifetime(),
            new ConstantReadiness(true),
            new RecordingCommandApi(),
            enabled: true);

        await dispatcher.StartAsync(CancellationToken.None);
        await Task.Delay(50);
        await dispatcher.StopAsync(CancellationToken.None);
        await dispatcher.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.True(dispatcher.ExecuteTask.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task Accepted_but_unobserved_handoff_retries_to_the_configured_limit()
    {
        var lifetime = new TestLifetime();
        var commandApi = new RecordingCommandApi();
        var handoffStore = new ApplicationStartupHandoffStatusStore();
        var dispatcher = Create(
            lifetime,
            new ConstantReadiness(true),
            commandApi,
            enabled: true,
            handoffStore: handoffStore,
            handoffMaximumAttempts: 2,
            handoffObservationTimeout: TimeSpan.FromMilliseconds(100));

        await dispatcher.StartAsync(CancellationToken.None);
        lifetime.SignalStarted();
        await WaitForHandoffAsync(handoffStore, ApplicationStartupHandoffState.TimedOut, 2);

        Assert.Equal(2, commandApi.Count);
        Assert.Equal(ApplicationStartupHandoffState.TimedOut, handoffStore.Current.State);
        Assert.Equal(2, handoffStore.Current.AttemptCount);
        await dispatcher.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Rejected_command_is_reported_and_is_not_retried()
    {
        var lifetime = new TestLifetime();
        var handoffStore = new ApplicationStartupHandoffStatusStore();
        var commandApi = new RejectedCommandApi();
        var dispatcher = Create(
            lifetime,
            new ConstantReadiness(true),
            commandApi,
            enabled: true,
            handoffStore: handoffStore,
            handoffMaximumAttempts: 3);

        await dispatcher.StartAsync(CancellationToken.None);
        lifetime.SignalStarted();
        await WaitForHandoffAsync(handoffStore, ApplicationStartupHandoffState.CommandRejected);

        Assert.Equal(1, commandApi.Count);
        Assert.Equal(ApplicationStartupHandoffState.CommandRejected, handoffStore.Current.State);
        Assert.Equal(1, handoffStore.Current.AttemptCount);
        Assert.Contains("rejected", handoffStore.Current.Summary, StringComparison.OrdinalIgnoreCase);
        await dispatcher.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Stale_lifecycle_status_cannot_satisfy_a_new_command_handoff()
    {
        var lifetime = new TestLifetime();
        var valueDate = new DateOnly(2026, 9, 2);
        var startupStore = new ApplicationStartupStatusStore();
        startupStore.Set(new()
        {
            State = ApplicationLifecycleState.Running,
            ValueDate = valueDate,
            CommandId = Guid.NewGuid(),
            StartedAtUtc = DateTime.UtcNow.AddMinutes(-5),
            CompletedAtUtc = DateTime.UtcNow.AddMinutes(-4),
            Summary = "A previous startup completed."
        });
        var handoffStore = new ApplicationStartupHandoffStatusStore();
        var commandApi = new RecordingCommandApi();
        var dispatcher = Create(
            lifetime,
            new ConstantReadiness(true),
            commandApi,
            enabled: true,
            statusStore: startupStore,
            handoffStore: handoffStore,
            handoffObservationTimeout: TimeSpan.FromMilliseconds(100));

        await dispatcher.StartAsync(CancellationToken.None);
        lifetime.SignalStarted();
        await WaitForHandoffAsync(handoffStore, ApplicationStartupHandoffState.TimedOut);

        Assert.Equal(1, commandApi.Count);
        Assert.Equal(ApplicationStartupHandoffState.TimedOut, handoffStore.Current.State);
        Assert.NotEqual(startupStore.Current.CommandId, handoffStore.Current.CommandId);
        await dispatcher.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Queued_command_observed_after_handoff_satisfies_current_process_startup()
    {
        var lifetime = new TestLifetime();
        var valueDate = new DateOnly(2026, 9, 2);
        var queuedCommandId = Guid.NewGuid();
        var startupStore = new ApplicationStartupStatusStore();
        var handoffStore = new ApplicationStartupHandoffStatusStore();
        var commandApi = new RecordingCommandApi
        {
            OnAccepted = (acceptedCommandId, acceptedValueDate) => _ = Task.Run(async () =>
            {
                await Task.Delay(20);
                startupStore.Set(new()
                {
                    State = ApplicationLifecycleState.Starting,
                    ValueDate = acceptedValueDate,
                    ProcessBootId = Guid.NewGuid(),
                    CommandId = queuedCommandId,
                    StartedAtUtc = DateTime.UtcNow,
                    Summary = "A previously accepted command started in this process."
                });
            })
        };
        var dispatcher = Create(
            lifetime,
            new ConstantReadiness(true),
            commandApi,
            enabled: true,
            statusStore: startupStore,
            handoffStore: handoffStore,
            handoffObservationTimeout: TimeSpan.FromSeconds(1));

        await dispatcher.StartAsync(CancellationToken.None);
        lifetime.SignalStarted();
        await WaitForHandoffAsync(handoffStore, ApplicationStartupHandoffState.LifecycleObserved);

        Assert.Equal(1, commandApi.Count);
        Assert.Equal(ApplicationStartupHandoffState.LifecycleObserved, handoffStore.Current.State);
        Assert.Equal(queuedCommandId, handoffStore.Current.CommandId);
        await dispatcher.StopAsync(CancellationToken.None);
    }

    static async Task WaitForHandoffAsync(IApplicationStartupHandoffStatusStore store, ApplicationStartupHandoffState state, int attempts = 1)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        while (store.Current.State != state || store.Current.AttemptCount != attempts)
            await Task.Delay(10, deadline.Token);
    }

    static ApplicationStartupCommandDispatcher Create(
        IHostApplicationLifetime lifetime,
        IApplicationBootstrapReadiness readiness,
        IApplicationCommandApi commandApi,
        bool enabled,
        IStatusConsoleWriter? statusConsole = null,
        IApplicationStartupStatusStore? statusStore = null,
        IApplicationStartupHandoffStatusStore? handoffStore = null,
        int handoffMaximumAttempts = 1,
        TimeSpan? handoffObservationTimeout = null,
        ActorRuntimeStartupSignal? actorStartup = null,
        IFuturesMarketSessionAuthority? authority = null)
    {
        var startupSignal = actorStartup ?? new ActorRuntimeStartupSignal();
        if (actorStartup is null)
            startupSignal.Complete();
        return new(
            lifetime,
            startupSignal,
            readiness,
            authority ?? new TestAuthority(),
            commandApi,
            statusStore ?? new ApplicationStartupStatusStore(),
            handoffStore ?? new ApplicationStartupHandoffStatusStore(),
            statusConsole ?? new TestConsole(),
            new ApplicationStartupOptions
            {
                AutoStartAfterBootstrap = enabled,
                BootstrapTimeout = TimeSpan.FromSeconds(2),
                ParticipantTimeout = TimeSpan.FromSeconds(2),
                HandoffObservationTimeout = handoffObservationTimeout ?? TimeSpan.FromMilliseconds(500),
                HandoffRetryDelay = TimeSpan.Zero,
                HandoffMaximumAttempts = handoffMaximumAttempts
            },
            TimeProvider.System,
            NullLogger<ApplicationStartupCommandDispatcher>.Instance);
    }

    sealed class MutableReadiness : IApplicationBootstrapReadiness
    {
        public bool Healthy { get; set; }
        public Task<bool> IsHealthyAsync(CancellationToken cancellationToken) => Task.FromResult(Healthy);
    }

    sealed class ConstantReadiness(bool healthy) : IApplicationBootstrapReadiness
    {
        public Task<bool> IsHealthyAsync(CancellationToken cancellationToken) => Task.FromResult(healthy);
    }

    sealed class RecordingCommandApi : IApplicationCommandApi
    {
        int count;
        public int Count => Volatile.Read(ref count);
        public TaskCompletionSource Accepted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Action<Guid, DateOnly>? OnAccepted { get; init; }

        public Task<ServiceResult<Guid>> StartApplicationAsync(DateOnly valueDate)
        {
            Interlocked.Increment(ref count);
            var commandId = Guid.NewGuid();
            OnAccepted?.Invoke(commandId, valueDate);
            Accepted.TrySetResult();
            return Task.FromResult<ServiceResult<Guid>>(new ServiceOk<Guid>(commandId));
        }

        public Task<ServiceResult<Guid>> ShutdownApplicationAsync(DateOnly valueDate) => throw new NotSupportedException();
    }

    sealed class ThrowingCommandApi : IApplicationCommandApi
    {
        public Task<ServiceResult<Guid>> StartApplicationAsync(DateOnly valueDate) =>
            throw new InvalidOperationException("NATS command transport unavailable.");

        public Task<ServiceResult<Guid>> ShutdownApplicationAsync(DateOnly valueDate) =>
            throw new NotSupportedException();
    }

    sealed class RejectedCommandApi : IApplicationCommandApi
    {
        int count;
        public int Count => Volatile.Read(ref count);

        public Task<ServiceResult<Guid>> StartApplicationAsync(DateOnly valueDate)
        {
            Interlocked.Increment(ref count);
            return Task.FromResult(new ServiceResult<Guid>(409, "startup already rejected"));
        }

        public Task<ServiceResult<Guid>> ShutdownApplicationAsync(DateOnly valueDate) =>
            throw new NotSupportedException();
    }

    sealed class TestAuthority : IFuturesMarketSessionAuthority
    {
        public MarketSessionReadModel Current { get; set; } = new()
        {
            OperationalValueDate = new(2026, 9, 2),
            ActiveValueDate = new(2026, 9, 2),
            MarketTime = new(2026, 9, 2, 9, 0, 0),
            SessionStartUtc = new(2026, 9, 1, 22, 0, 0, DateTimeKind.Utc),
            SessionEndUtc = new(2026, 9, 2, 21, 0, 0, DateTimeKind.Utc),
            NextTransitionUtc = new(2026, 9, 2, 20, 0, 0, DateTimeKind.Utc),
            Revision = 1,
            AsOfUtc = DateTime.UtcNow,
            State = FuturesMarketState.LiveTrading
        };
    }

    sealed class TestConsole : IStatusConsoleWriter
    {
        public TaskCompletionSource<int> ErrorCode { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task WriteConsoleAsync(LogSourceType logSourceType, string statusMsg) => Task.CompletedTask;
        public Task WriteConsoleAsync(LogSourceType logSourceType, int errorCode, string errorMsg, string dataType = "", string data = "")
        {
            ErrorCode.TrySetResult(errorCode);
            return Task.CompletedTask;
        }
    }

    sealed class TestLifetime : IHostApplicationLifetime
    {
        readonly CancellationTokenSource started = new();
        readonly CancellationTokenSource stopping = new();
        readonly CancellationTokenSource stopped = new();
        public CancellationToken ApplicationStarted => started.Token;
        public CancellationToken ApplicationStopping => stopping.Token;
        public CancellationToken ApplicationStopped => stopped.Token;
        public void StopApplication() => stopping.Cancel();
        public void SignalStarted()
        {
            if (!started.IsCancellationRequested)
                started.Cancel();
        }
    }
}
