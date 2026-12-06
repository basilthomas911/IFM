using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using Xunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Actors;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Readiness;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;

namespace TomasAI.IFM.LivePipeline.IntegrationTests;

public sealed class OperationalStartupTests
{
    static readonly DateOnly Date = new(2026,12,4);
    static MarketDataDatasetStatus Feed(string role, string dataset) => new(role, dataset, Guid.NewGuid(), Guid.NewGuid(), 1, true, true, "Healthy", null, Date);
    static MarketDataBackendStatus Backend => new(true, Date, [Feed("Futures", "GLBX.MDP3"), Feed("Futures", "XCBF.PITCH"), Feed("Options", "GLBX.MDP3")]);
    static IndicatorHealthEntry Indicator => new("ES20261218", TimeFrameType.FiveMinutes, "ATR14", true, true, DateTimeOffset.UtcNow, null, "");

    [Fact]
    public async Task Application_initialization_uses_real_generic_registry_identities_without_releasing_trading()
    {
        var supervisor = Substitute.For<IActorSupervisor>();
        var bootstrap = ActorSystemBootstrap.For(supervisor);
        bootstrap.RequireCoordinatedStartup();
        bootstrap.Complete();
        var registry = Substitute.For<IActorRegistry>();
        registry.ActorTypes.Returns([typeof(IActor<TomasAI.IFM.Domain.MarketData.Analytics.FuturesAtrSignal.Command.Actor.FuturesAtrSignalCommandActor>)]);
        var actors = new ActorRuntimeStartupSignal();
        actors.Complete();
        var infrastructure = Substitute.For<IApplicationBootstrapReadiness>();
        infrastructure.IsHealthyAsync(Arg.Any<CancellationToken>()).Returns(true);
        var seeded = false;
        await bootstrap.RegisterActorAsync(this, new(ActorType.Command, "FuturesAtrSignalCommand"), 1,
            _ => { seeded = true; return ValueTask.CompletedTask; }, default);
        using var provider = new ServiceCollection().AddSingleton(registry).BuildServiceProvider();
        var application = new ApplicationBusinessServices(provider, supervisor, actors, infrastructure, NullLogger<ApplicationBusinessServices>.Instance);
        await application.PrepareAsync(default);
        Assert.True(seeded);
        Assert.False(bootstrap.BusinessIsActive);
    }

    [Fact]
    public async Task Actual_readiness_timeout_prevents_Application_business_activation()
    {
        var market = Substitute.For<IMarketDataApi>();
        market.GetBackendStatusAsync(Arg.Any<CancellationToken>()).Returns(new MarketDataBackendStatus(false, Date, []));
        var indicators = Substitute.For<IIndicatorHealthReader>();
        indicators.ReadAsync(Date, Arg.Any<CancellationToken>()).Returns([Indicator]);
        var sessions = Substitute.For<IFuturesMarketSessionAuthority>();
        sessions.Current.Returns(new MarketSessionReadModel { OperationalValueDate = Date, ActiveValueDate = Date, Revision = 1 });
        var operational = new ApplicationOperationalReadiness(market, indicators, sessions,
            new() { ParticipantTimeout = TimeSpan.FromMilliseconds(50) }, TimeProvider.System, NullLogger<ApplicationOperationalReadiness>.Instance);
        using var provider = new ServiceCollection().AddSingleton<IApplicationOperationalReadiness>(operational).BuildServiceProvider();
        var supervisor = Substitute.For<IActorSupervisor>();
        var bootstrap = ActorSystemBootstrap.For(supervisor);
        bootstrap.RequireCoordinatedStartup();
        bootstrap.Complete();
        var callbacks = 0;
        await bootstrap.RegisterActorAsync(this, new(ActorType.Realtime, "FuturesTradeRealtime"), 2,
            _ => { callbacks++; return ValueTask.CompletedTask; }, default);
        var actors = new ActorRuntimeStartupSignal();
        actors.Complete();
        var infrastructure = Substitute.For<IApplicationBootstrapReadiness>();
        infrastructure.IsHealthyAsync(Arg.Any<CancellationToken>()).Returns(true);
        var business = new ApplicationBusinessServices(provider, supervisor, actors, infrastructure, NullLogger<ApplicationBusinessServices>.Instance);
        await Assert.ThrowsAsync<TimeoutException>(() => business.StartAsync(default));
        Assert.False(bootstrap.BusinessIsActive);
        Assert.Equal(0, callbacks);
    }

    [Fact]
    public async Task Startup_actors_and_their_projectors_run_while_business_callbacks_and_mailboxes_remain_held()
    {
        var bootstrap = ActorSystemBootstrap.For(Substitute.For<IActorSupervisor>());
        bootstrap.RequireCoordinatedStartup();
        bootstrap.ConfigureStartupActors(["FuturesAtrSignalCommand"]);
        var calls = new List<string>();
        await bootstrap.RegisterAsync(new object(), 0, _ => { calls.Add("seed projector"); return ValueTask.CompletedTask; }, default, "FuturesAtrSignalCommand");
        await bootstrap.RegisterActorAsync(new object(), new(ActorType.Command, "FuturesAtrSignalCommand"), 1,
            _ => { calls.Add("seed actor"); return ValueTask.CompletedTask; }, default);
        await bootstrap.RegisterActorAsync(new object(), new(ActorType.Command, "FuturesTradeCommand"), 1,
            _ => { calls.Add("trade actor"); return ValueTask.CompletedTask; }, default);
        await bootstrap.RegisterAsync(new object(), 0, _ => { calls.Add("trade projector"); return ValueTask.CompletedTask; }, default, "FuturesTradeCommand");
        using var stop = new CancellationTokenSource();
        var seedMessage = bootstrap.WaitForProcessingAsync(new(ActorType.Command, "FuturesAtrSignalCommand", "seed"), stop.Token);
        var tradeMessage = bootstrap.WaitForProcessingAsync(new(ActorType.Command, "FuturesTradeCommand", "open"), stop.Token);
        var tradeReplay = bootstrap.WaitForBusinessAsync("FuturesTradeCommand", stop.Token);
        bootstrap.Complete();
        await bootstrap.ActivateStartupAsync(default);
        await seedMessage.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(new[] { "seed projector", "seed actor" }, calls);
        Assert.False(tradeMessage.IsCompleted);
        Assert.False(tradeReplay.IsCompleted);
        Assert.False(bootstrap.BusinessIsActive);
        await bootstrap.ActivateAsync(default);
        await tradeMessage.WaitAsync(TimeSpan.FromSeconds(2));
        await tradeReplay.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(bootstrap.BusinessIsActive);
        Assert.Contains("trade actor", calls);
    }

    [Theory]
    [InlineData("missing feed")]
    [InlineData("recovering options")]
    [InlineData("missing options")]
    [InlineData("idle options")]
    [InlineData("wrong session")]
    [InlineData("missing indicator")]
    [InlineData("cold indicator")]
    [InlineData("stale indicator")]
    [InlineData("horizon input")]
    [InlineData("ordered input")]
    public void Every_required_dependency_must_positively_qualify(string failure)
    {
        var backend = Backend;
        IndicatorHealthEntry[] rows = [Indicator];
        var ordered = true;
        switch (failure)
        {
            case "missing feed": backend = backend with { Datasets = backend.Datasets.Where(item => item.Dataset != "XCBF.PITCH").ToArray() }; break;
            case "recovering options": backend = backend with { Datasets = backend.Datasets.Select(item => item.Role == "Options" ? item with { Healthy = false, Lifecycle = "Recovering" } : item).ToArray() }; break;
            case "missing options": backend = backend with { Datasets = backend.Datasets.Where(item => item.Role != "Options").ToArray() }; break;
            case "idle options": backend = backend with { Datasets = backend.Datasets.Select(item => item.Role == "Options" ? item with { Running = false } : item).ToArray() }; break;
            case "wrong session": backend = backend with { ValueDate = Date.AddDays(-1) }; break;
            case "missing indicator": rows = []; break;
            case "cold indicator": rows = [Indicator with { Warm = false }]; break;
            case "stale indicator": rows = [Indicator with { SourceAsOfUtc = DateTimeOffset.UtcNow.AddMinutes(-10), ExpectedAsOfUtc = DateTimeOffset.UtcNow }]; break;
            case "horizon input": rows = [Indicator with { Warm = false, AffectsGlobalReadiness = false }]; break;
            case "ordered input": ordered = false; break;
        }
        Assert.NotEmpty(ApplicationOperationalReadiness.Missing(backend, rows, Date, ordered));
        Assert.Empty(ApplicationOperationalReadiness.Missing(Backend, [Indicator], Date, true));
    }

    [Fact]
    public async Task Cancelled_operational_initialization_never_releases_business_messages()
    {
        var bootstrap = ActorSystemBootstrap.For(Substitute.For<IActorSupervisor>());
        bootstrap.RequireCoordinatedStartup();
        bootstrap.ConfigureStartupActors(["FuturesAtrSignalCommand"]);
        bootstrap.Complete();
        await bootstrap.ActivateStartupAsync(default);
        using var stop = new CancellationTokenSource();
        var message = bootstrap.WaitForProcessingAsync(new(ActorType.Command, "FuturesTradeCommand", "open"), stop.Token);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => message);
        Assert.False(bootstrap.BusinessIsActive);
    }
}
