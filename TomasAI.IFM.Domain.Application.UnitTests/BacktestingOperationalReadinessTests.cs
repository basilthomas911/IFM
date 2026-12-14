using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Shared.Time;

namespace TomasAI.IFM.Domain.Application.Actor.UnitTests;

public sealed class BacktestingOperationalReadinessTests
{
    static readonly DateOnly Date = new(2026, 11, 4);
    static ReplayTimeProvider Clock() => new(new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero), new(Guid.NewGuid(), 1));
    static MarketDataBackendStatus Backend() => new(true, Date,
        [new("Futures", "GLBX.MDP3", Guid.NewGuid(), Guid.NewGuid(), 1, true, true, "Healthy", null, Date)],
        RecoveryOwnership: MarketDataRecoveryOwnership.FileReplay);
    static IndicatorHealthEntry[] Indicators() => [new("ES20261218", TimeFrameType.FiveMinutes, "ATR14", true, true,
        new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero), null, "")];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LiveQualificationWaitsBeyondOneProbeTimeoutAndRetriesTransientReads(bool transient)
    {
        var market = Substitute.For<IMarketDataApi>();
        var calls = 0;
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        market.GetBackendStatusAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            if (Interlocked.Increment(ref calls) == 1 && transient)
                throw new IOException("Temporary connection failure");
            if (calls == 2) stop.Cancel();
            return Task.FromResult(Backend() with { Ready = false });
        });
        var indicators = Substitute.For<IIndicatorHealthReader>();
        indicators.ReadAsync(Date,Arg.Any<CancellationToken>()).Returns(Indicators());
        var sessions = Substitute.For<IFuturesMarketSessionAuthority>();
        sessions.Current.Returns(new MarketSessionReadModel { ActiveValueDate = Date });
        var readiness = new ApplicationOperationalReadiness(market,indicators,sessions,
            new() { ParticipantTimeout = TimeSpan.FromMilliseconds(50) },TimeProvider.System,
            NullLogger<ApplicationOperationalReadiness>.Instance);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => readiness.WaitAsync(stop.Token));
        Assert.True(calls >= 2);
    }

    [Fact]
    public void EsOnlyReplayScopeDoesNotRelaxDevelopmentFeedRequirements()
    {
        var missing = ApplicationOperationalReadiness.Missing(Backend(), Indicators(), Date, true);
        Assert.Contains("Futures/XCBF.PITCH", missing); Assert.Contains("Options/GLBX.MDP3", missing);
        Assert.Empty(ApplicationOperationalReadiness.Missing(Backend(), Indicators(), Date, true, RequiredFuturesContractSet.ReplayEsDaily));
    }

    [Fact]
    public void ScopedReplayStillRequiresRealFeedSeedsOrderedInputsAndFileOwnership()
    {
        var scope = RequiredFuturesContractSet.ReplayEsDaily;
        Assert.Contains("Required indicator observations absent", ApplicationOperationalReadiness.Missing(Backend(), [], Date, true, scope));
        Assert.NotEmpty(ApplicationOperationalReadiness.Missing(Backend(), [Indicators()[0] with { Warm = false }], Date, true, scope));
        Assert.NotEmpty(ApplicationOperationalReadiness.Missing(Backend(), Indicators(), Date, false, scope));
        Assert.NotEmpty(ApplicationOperationalReadiness.Missing(Backend() with { RecoveryOwnership = MarketDataRecoveryOwnership.Process }, Indicators(), Date, true, scope));
        Assert.NotEmpty(ApplicationOperationalReadiness.Missing(Backend() with { Datasets = [] }, Indicators(), Date, true, scope));
    }

    [Fact]
    public async Task ReadinessRechecksWhileTheBusinessClockIsFrozen()
    {
        var clock = Clock(); var before = clock.GetUtcNow(); var market = Substitute.For<IMarketDataApi>();
        using var stop = new CancellationTokenSource(); var repeated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); var calls = 0;
        market.GetBackendStatusAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            if (Interlocked.Increment(ref calls) == 2) { repeated.SetResult(); stop.Cancel(); }
            return Task.FromResult(Backend() with { Ready = false });
        });
        var indicators = Substitute.For<IIndicatorHealthReader>(); indicators.ReadAsync(Date, Arg.Any<CancellationToken>()).Returns(Indicators());
        var sessions = Substitute.For<IFuturesMarketSessionAuthority>(); sessions.Current.Returns(new MarketSessionReadModel { ActiveValueDate = Date });
        var readiness = new ApplicationOperationalReadiness(market, indicators, sessions, new() { ParticipantTimeout = TimeSpan.FromSeconds(10) },
            clock, NullLogger<ApplicationOperationalReadiness>.Instance, requiredContracts: RequiredFuturesContractSet.ReplayEsDaily);
        var waiting = readiness.WaitAsync(stop.Token);
        try { await repeated.Task.WaitAsync(TimeSpan.FromSeconds(5)); }
        finally { stop.Cancel(); }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        Assert.Equal(before, clock.GetUtcNow()); Assert.True(calls >= 2);
    }

    [Fact]
    public void PhysicalReadinessWatchdogCannotBeBoundToTheRunClock()
    {
        var clock = Clock();
        Assert.Throws<ArgumentException>(() => new ApplicationOperationalReadiness(null!, null!, null!, new(), clock,
            NullLogger<ApplicationOperationalReadiness>.Instance, physicalTime: PhysicalTime.FromProvider(clock)));
    }
}
