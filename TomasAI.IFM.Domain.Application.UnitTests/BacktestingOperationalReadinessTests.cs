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
    [Fact]
    public void Live_es_only_accepts_only_actual_es_and_rejects_running_disabled_lanes()
    {
        var policy=TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy.EsOnly;
        var backend=Backend() with { RecoveryOwnership=MarketDataRecoveryOwnership.TokioDatasetOwner };
        Assert.Empty(ApplicationOperationalReadiness.Missing(backend,Indicators(),Date,true,RequiredFuturesContractSet.LiveEsOnly,policy));
        var idle=backend.Datasets[0] with { Dataset="XCBF.PITCH",Running=false,Healthy=false,Lifecycle="Disabled" };
        var options=idle with { Dataset="GLBX.MDP3",Role="Options" };
        Assert.Empty(ApplicationOperationalReadiness.Missing(backend with { Datasets=[..backend.Datasets,idle,options] },Indicators(),Date,true,RequiredFuturesContractSet.LiveEsOnly,policy));
        Assert.Contains("VX owner is outside the explicit ES-only workload",ApplicationOperationalReadiness.Missing(backend with { Datasets=[..backend.Datasets,idle with { Running=true }] },Indicators(),Date,true,RequiredFuturesContractSet.LiveEsOnly,policy));
        Assert.Contains("Options owner is outside the explicit Daily futures workload",ApplicationOperationalReadiness.Missing(backend with { Datasets=[..backend.Datasets,options with { Running=true }] },Indicators(),Date,true,RequiredFuturesContractSet.LiveEsOnly,policy));
        Assert.Contains("Futures/GLBX.MDP3",ApplicationOperationalReadiness.Missing(backend with { Datasets=[] },Indicators(),Date,true,RequiredFuturesContractSet.LiveEsOnly,policy));
        Assert.Contains("Required indicator observations absent",ApplicationOperationalReadiness.Missing(backend,[],Date,true,RequiredFuturesContractSet.LiveEsOnly,policy));
        Assert.NotEmpty(ApplicationOperationalReadiness.Missing(backend,Indicators(),Date,false,RequiredFuturesContractSet.LiveEsOnly,policy));
    }
    [Fact]
    public void Explicit_daily_futures_keeps_real_es_vx_indicators_and_ordered_input_gates_without_options()
    {
        var workload=TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy.DailyFutures;
        var backend=Backend();backend=backend with{Datasets=[backend.Datasets[0],backend.Datasets[0] with{Dataset="XCBF.PITCH"}]};
        Assert.Empty(ApplicationOperationalReadiness.Missing(backend,Indicators(),Date,true,RequiredFuturesContractSet.EsAndVx,workload));
        Assert.Contains("Futures/XCBF.PITCH",ApplicationOperationalReadiness.Missing(Backend(),Indicators(),Date,true,RequiredFuturesContractSet.EsAndVx,workload));
        Assert.Contains("Required indicator observations absent",ApplicationOperationalReadiness.Missing(backend,[],Date,true,RequiredFuturesContractSet.EsAndVx,workload));
        Assert.NotEmpty(ApplicationOperationalReadiness.Missing(backend,Indicators(),Date,false,RequiredFuturesContractSet.EsAndVx,workload));
        var unexpected=backend with{Datasets=[..backend.Datasets,backend.Datasets[0] with{Role="Options"}]};
        Assert.Contains("Options owner is outside the explicit Daily futures workload",ApplicationOperationalReadiness.Missing(unexpected,Indicators(),Date,true,RequiredFuturesContractSet.EsAndVx,workload));
    }
    [Fact]
    public void Explicit_workload_excludes_option_workers_and_preserves_financial_and_ordinary_analytics_services()
    {
        var workload=TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy.Parse("DailyFutures.v1");
        Assert.False(workload.IncludesOptions);Assert.False(workload.RunsService("OptionChainBackgroundUpdater"));
        Assert.False(workload.RunsService("LiveOptionChainIvCollector"));
        foreach(var required in new[]{"WorkflowInputPreparationService","SessionAnalyticsStartupService","EmaRegimeWarmupService",
            "MarketOutlookConsolePublisher","PositionEndOfDayRecoveryWorker","TradeFeedRecoveryStartupService","InstrumentDefinitionMaintenance"})
            Assert.True(workload.RunsService(required));
        Assert.True(TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy.Parse(null).IncludesOptions);
        Assert.Throws<ArgumentException>(()=>TomasAI.IFM.Shared.Workloads.TradingWorkloadPolicy.Parse("Unknown"));
    }
    [Fact]
    public void Normal_es_vx_scope_still_requires_the_actual_options_owner()
    {
        var backend=Backend();
        var vx=backend.Datasets[0] with {Dataset="XCBF.PITCH"};
        backend=backend with {Datasets=[backend.Datasets[0],vx]};
        Assert.Equal(new[]{"Options/GLBX.MDP3"},ApplicationOperationalReadiness.Missing(backend,Indicators(),Date,true,RequiredFuturesContractSet.EsAndVx));
        var options=backend.Datasets[0] with {Role="Options"};
        Assert.Empty(ApplicationOperationalReadiness.Missing(backend with {Datasets=[..backend.Datasets,options]},Indicators(),Date,true,RequiredFuturesContractSet.EsAndVx));
        Assert.Contains("Options/GLBX.MDP3",ApplicationOperationalReadiness.Missing(backend with {Datasets=[..backend.Datasets,options with {Healthy=false}]},Indicators(),Date,true,RequiredFuturesContractSet.EsAndVx));
    }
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
