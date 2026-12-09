using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Domain.Application.Shared;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.ServiceApi;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.Time;

namespace TomasAI.IFM.Domain.Application.Actor.UnitTests;

public sealed class BacktestingStartupPhysicalWaitTests
{
    static ReplayTimeProvider Clock() => new(new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero), new(Guid.NewGuid(), 1));

    [Fact]
    public async Task MarketReadinessTimesOutPhysicallyWhileBacktestingMarketTimeRemainsFrozen()
    {
        var clock = Clock(); var before = clock.GetUtcNow(); var date = new DateOnly(2026, 11, 4);
        var sessions = Substitute.For<IFuturesMarketSessionAuthority>(); sessions.Current.Returns(new MarketSessionReadModel { ActiveValueDate = date });
        var commands = Substitute.For<IMarketDataFeedCommandApi>();
        commands.StartMarketDataFeedAsync().Returns(new ServiceOk<Guid>(Guid.NewGuid()));
        var queries = Substitute.For<IMarketDataFeedQueryApi>();
        queries.GetRuntimeStatusAsync().Returns(new ServiceOk<MarketDataFeedRuntimeStatusReadModel>(new()
            { IsRunning = false, ActiveValueDate = null, ObservedAtUtc = before }));
        var market = Substitute.For<IMarketDataApi>();
        var activities = new ApiApplicationStartupActivities(sessions, null!, commands, queries, null!, null!, null!,
            market, null!, null!, null!, new(), new(), new() { ParticipantTimeout = TimeSpan.FromMilliseconds(20) },
            clock, NullLogger<ApiApplicationStartupActivities>.Instance);
        var failure = await Assert.ThrowsAsync<TimeoutException>(() => activities.StartMarketDataAsync(new(date, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()), default)
            .AsTask().WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Contains("Market Data did not reach the qualified start state", failure.Message);
        Assert.Equal(before, clock.GetUtcNow());
        await commands.Received(1).StartMarketDataFeedAsync();
    }

    [Fact]
    public void StartupReadinessCannotUseTheBacktestingBusinessClockAsItsPhysicalWatchdog()
    {
        var clock = Clock();
        Assert.Throws<ArgumentException>(() => new ApiApplicationStartupActivities(null!, null!, null!, null!, null!, null!, null!,
            null!, null!, null!, null!, new(), new(), new(), clock, NullLogger<ApiApplicationStartupActivities>.Instance,
            physicalTime: PhysicalTime.FromProvider(clock)));
    }

    [Fact]
    public async Task OnlyExplicitEsDailyReplayScopeAcceptsCommittedEsPreparationWithoutVx()
    {
        var clock = Clock(); var date = new DateOnly(2026, 11, 4);
        var market = Substitute.For<IMarketDataApi>();
        market.PrepareSessionAsync(date, Arg.Any<CancellationToken>()).Returns([
            new FuturesContractV3ReadModel("ES20261218", "ES December", "ES", "ESZ6", "FUT", "USD", "CME", "50", new(2026, 12, 18), true, true)]);
        ApiApplicationStartupActivities Activities(RequiredFuturesContractSet? scope) => new(null!, null!, null!, null!, null!, null!, null!,
            market, null!, null!, null!, new(), new(), new(), clock, NullLogger<ApiApplicationStartupActivities>.Instance, requiredContracts: scope);
        var context = new ApplicationStartupContext(date, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await Assert.ThrowsAsync<InvalidOperationException>(() => Activities(null).ReconcileCurrentContractsAsync(context, default).AsTask());
        Assert.Equal(ApplicationStartupActivityOutcome.Started,
            await Activities(RequiredFuturesContractSet.ReplayEsDaily).ReconcileCurrentContractsAsync(context, default));
        await market.Received(2).PrepareSessionAsync(date, Arg.Any<CancellationToken>());
    }
}
