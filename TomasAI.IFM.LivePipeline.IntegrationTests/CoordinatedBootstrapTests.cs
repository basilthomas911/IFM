using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Actors;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Readiness;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Development;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using Xunit;

namespace TomasAI.IFM.LivePipeline.IntegrationTests;

public sealed class CoordinatedBootstrapTests
{
    [Fact]
    public void Strategy_deployment_recovery_is_business_work_even_when_its_actor_lives_in_Reference()
    {
        var classify=typeof(ApplicationBusinessServices).GetMethod("IsInitializationActor",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic)!;
        Assert.False((bool)classify.Invoke(null,[typeof(TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily.EsDailyDeploymentCommandActor)])!);
        Assert.True((bool)classify.Invoke(null,[typeof(TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Actor.FuturesItiSignalCommandActor)])!);
    }
    [Fact]
    public async Task Actual_Application_projector_uses_mailbox_identity_and_is_ready_before_the_start_command()
    {
        var bootstrap = ActorSystemBootstrap.For(Substitute.For<IActorSupervisor>());
        bootstrap.RequireCoordinatedStartup();
        var context = Substitute.For<ICommandActorContext<TomasAI.IFM.Domain.Application.Command.Actor.ApplicationCommandActor>>();
        context.ActorId.Returns(new ActorMailboxId(ActorType.Command, "ApplicationCommand"));
        await using var projector = new TomasAI.IFM.Domain.Application.Command.EventProjector.ApplicationEventProjector(
            Substitute.For<TomasAI.IFM.Shared.EventModelActor.Contracts.IDurableReplayQueue>(),
            Substitute.For<TomasAI.IFM.Application.Storage.IEventSourceActorDbContext>(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<TomasAI.IFM.Domain.Application.Command.EventProjector.ApplicationEventProjector>.Instance);
        Assert.Equal("ApplicationCommandActor", projector.ActorName);
        await bootstrap.InitializeAsync(() => projector.StartAsync(context));
        Assert.False(projector.Readiness.IsReady);
        bootstrap.Complete();
        await bootstrap.ActivateControlPlaneAsync(default);
        Assert.True(projector.Readiness.IsReady);
        using var stop = new CancellationTokenSource();
        var business = bootstrap.WaitForProcessingAsync(new(ActorType.Command, "FuturesTradeCommand", "test"), stop.Token);
        Assert.False(business.IsCompleted);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => business);
    }
    [Fact]
    public async Task Queued_messages_cannot_race_their_actors_Application_recovery()
    {
        var bootstrap = ActorSystemBootstrap.For(Substitute.For<IActorSupervisor>());
        bootstrap.RequireCoordinatedStartup();
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var mailbox = new ActorMailboxId(ActorType.Realtime, "RecoveringPosition");
        await bootstrap.RegisterActorAsync(this, mailbox, 2, async token =>
        { entered.SetResult(); await finish.Task.WaitAsync(token); }, default);
        bootstrap.Complete();
        var activation = bootstrap.ActivateAsync(default);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var processing = bootstrap.WaitForProcessingAsync(new(mailbox.ActorType, mailbox.Name, "test"), default);
        Assert.False(processing.IsCompleted);
        finish.SetResult();
        await activation;
        await processing.WaitAsync(TimeSpan.FromSeconds(2));
    }
    [Fact]
    public async Task Business_actor_messages_wait_for_Application_even_after_bootstrap_while_control_plane_remains_available()
    {
        var bootstrap = ActorSystemBootstrap.For(Substitute.For<IActorSupervisor>());
        bootstrap.RequireCoordinatedStartup();
        using var stop = new CancellationTokenSource();
        var pending = bootstrap.WaitForProcessingAsync(new(ActorType.Command, "FuturesTradeCommand", "test"), stop.Token);
        var application = bootstrap.WaitForProcessingAsync(new(ActorType.Command, "ApplicationCommand", "test"), stop.Token);
        Assert.False(pending.IsCompleted);
        Assert.False(application.IsCompleted);
        bootstrap.Complete();
        await application.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(pending.IsCompleted);
        bootstrap.BeginBusinessStartup();
        await pending.WaitAsync(TimeSpan.FromSeconds(2));
    }
    [Fact]
    public async Task Real_host_start_does_not_activate_registered_business_services_until_Application_handoff()
    {
        var supervisor = Substitute.For<IActorSupervisor>();
        var bootstrap = ActorSystemBootstrap.For(supervisor);
        bootstrap.RequireCoordinatedStartup();
        var actors = new ActorRuntimeStartupSignal();
        var readiness = Substitute.For<IApplicationBootstrapReadiness>();
        readiness.IsHealthyAsync(Arg.Any<CancellationToken>()).Returns(true);
        var operational = Substitute.For<IApplicationOperationalReadiness>();
        var qualified = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        operational.WaitAsync(Arg.Any<CancellationToken>()).Returns(call => qualified.Task.WaitAsync(call.Arg<CancellationToken>()));
        using var inner = new ProbeWorker();
        using var host = Host.CreateDefaultBuilder().UseEnvironment("Production").ConfigureServices(services =>
        {
            services.AddSingleton(supervisor);
            services.AddSingleton<IActorRuntimeStartupSignal>(actors);
            services.AddSingleton(readiness);
            services.AddSingleton(operational);
            services.AddSingleton(new IntrinsicTimeStrategyWorkflowOptions());
            services.AddSingleton(new DevelopmentTradingPortfolioOptions { Enabled = false });
            services.AddSingleton<IHostedService>(inner);
            ApplicationBusinessServices.Coordinate(services);
        }).Build();
        await host.StartAsync();
        Assert.Equal(0, inner.Starts);
        var applicationStart = host.Services.GetRequiredService<ApplicationBusinessServices>().StartAsync(default);
        Assert.False(applicationStart.IsCompleted);
        bootstrap.Complete();
        Assert.Equal(0, inner.Starts);
        actors.Complete();
        await Task.Yield();
        Assert.Equal(0, inner.Starts);
        Assert.False(bootstrap.BusinessIsActive);
        qualified.SetResult();
        await applicationStart.WaitAsync(TimeSpan.FromSeconds(5));
        await inner.Entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(1, inner.Starts);
        await host.StopAsync();
    }
    [Fact]
    public async Task Infrastructure_and_actor_readiness_do_not_activate_business_recovery()
    {
        var bootstrap = ActorSystemBootstrap.For(Substitute.For<IActorSupervisor>());
        bootstrap.RequireCoordinatedStartup();
        var calls = new List<string>();
        await bootstrap.RegisterAsync(new object(), 2, _ => { calls.Add("actor recovery"); return ValueTask.CompletedTask; }, default);
        await bootstrap.RegisterAsync(new object(), 0, _ => { calls.Add("projector replay"); return ValueTask.CompletedTask; }, default);
        Assert.Empty(calls);
        await Assert.ThrowsAsync<InvalidOperationException>(() => bootstrap.ActivateAsync(default));
        Assert.Empty(calls);
        bootstrap.Complete();
        await bootstrap.WaitAsync(default);
        Assert.Empty(calls);
        await bootstrap.ActivateAsync(default);
        Assert.Equal(new[] { "projector replay", "actor recovery" }, calls);
        await bootstrap.ActivateAsync(default);
        Assert.Equal(2, calls.Count);
        await bootstrap.RegisterAsync(new object(), 2, _ => { calls.Add("replacement recovery"); return ValueTask.CompletedTask; }, default);
        Assert.Equal(3, calls.Count);
    }

    [Fact]
    public async Task Failed_bootstrap_never_runs_registered_business_work()
    {
        var bootstrap = ActorSystemBootstrap.For(Substitute.For<IActorSupervisor>());
        bootstrap.RequireCoordinatedStartup();
        var calls = 0;
        await bootstrap.RegisterAsync(this, 1, _ => { calls++; return ValueTask.CompletedTask; }, default);
        bootstrap.Fail(new IOException("subscription acknowledgement failed"));
        await Assert.ThrowsAsync<IOException>(() => bootstrap.WaitAsync(default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => bootstrap.ActivateAsync(default));
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Bootstrap_wait_honors_shutdown_without_releasing_business_work()
    {
        var bootstrap = ActorSystemBootstrap.For(Substitute.For<IActorSupervisor>());
        bootstrap.RequireCoordinatedStartup();
        using var stop = new CancellationTokenSource();
        var wait = bootstrap.WaitAsync(stop.Token);
        Assert.False(wait.IsCompleted);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait);
        Assert.False(bootstrap.IsComplete);
    }

    [Fact]
    public async Task Application_control_plane_can_start_without_activating_business_replay()
    {
        var bootstrap = ActorSystemBootstrap.For(Substitute.For<IActorSupervisor>());
        bootstrap.RequireCoordinatedStartup();
        var calls = new List<int>();
        await bootstrap.RegisterAsync(new object(), 0, _ => { calls.Add(0); return ValueTask.CompletedTask; }, default);
        await bootstrap.RegisterAsync(new object(), -1, _ => { calls.Add(-1); return ValueTask.CompletedTask; }, default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => bootstrap.ActivateControlPlaneAsync(default));
        bootstrap.Complete();
        await bootstrap.ActivateControlPlaneAsync(default);
        Assert.Equal(new[] { -1 }, calls);
        await bootstrap.ActivateAsync(default);
        Assert.Equal(new[] { -1, 0 }, calls);
    }

    [Fact]
    public async Task Hosted_business_worker_does_not_process_until_Application_activation_and_stops_normally()
    {
        using var inner = new ProbeWorker();
        using var deferred = new DeferredBusinessService(inner);
        await deferred.StartAsync(default);
        await Task.Yield();
        Assert.False(inner.Entered.Task.IsCompleted);
        await deferred.ActivateAsync(default);
        await inner.Entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await deferred.ActivateAsync(default);
        Assert.Equal(1, inner.Starts);
        await deferred.StopAsync(default);
        Assert.True(inner.ExecuteTask!.IsCompleted);
    }

    [Fact]
    public async Task Host_shutdown_before_Application_activation_does_not_start_business_worker()
    {
        using var inner = new ProbeWorker();
        using var deferred = new DeferredBusinessService(inner);
        await deferred.StartAsync(default);
        await deferred.StopAsync(default);
        Assert.Equal(0, inner.Starts);
    }

    sealed class ProbeWorker : BackgroundService
    {
        public int Starts;
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            Interlocked.Increment(ref Starts);
            Entered.TrySetResult();
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
    }
}
