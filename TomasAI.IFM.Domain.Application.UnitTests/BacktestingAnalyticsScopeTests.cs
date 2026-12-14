using NSubstitute;
using Microsoft.Extensions.Configuration;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.RegimeDiscovery;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RegimeDiscovery.Model;

namespace TomasAI.IFM.Domain.Application.Actor.UnitTests;

public sealed class BacktestingAnalyticsScopeTests
{
    [Fact]
    public void BufferedEodOwnerIsExplicitRunScopedAndCannotFallBackToPackageOrAnotherRun()
    {
        const string key = "MarketData:FuturesEodHistorySpoolPath";
        var root = Path.Combine(Path.GetTempPath(), "eod-owner-scope", "run-one");
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(BacktestingRunStoragePaths.Create(root)).Build();
        var expected = Path.Combine(root, "owners", "MarketData_FuturesEodHistorySpoolPath");
        Assert.Equal(expected, configuration[key]);
        BacktestingRunStoragePaths.Require(configuration, root);
        foreach (var invalid in new string?[] { null, "History/FuturesEod",
            Path.Combine(AppContext.BaseDirectory, "History", "FuturesEod"),
            Path.Combine(root, "..", "run-two", "owners", "eod") })
        {
            configuration[key] = invalid;
            Assert.Equal("BACKTEST.SHARED_OWNER_PATH_FORBIDDEN:" + key,
                Assert.Throws<InvalidOperationException>(() => BacktestingRunStoragePaths.Require(configuration, root)).Message);
        }
    }

    [Fact]
    public void EodCaptureEvidenceReportsActualFallbackAndExplicitPreservableOwnerRoot()
    {
        const string key = "MarketData:FuturesEodHistorySpoolPath";
        var empty = new ConfigurationBuilder().Build();
        var fallback = TomasAI.IFM.Application.Api.Server.Core.Http.Endpoints.SessionCaptureConfiguration.Export(empty);
        Assert.False(fallback.AllOwnerPathsExplicit);
        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "History", "FuturesEod"), fallback.OwnerPaths[key]);
        var root = Path.Combine(Path.GetTempPath(), "eod-owner-scope", "run-one");
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(BacktestingRunStoragePaths.Create(root)).Build();
        var evidence = TomasAI.IFM.Application.Api.Server.Core.Http.Endpoints.SessionCaptureConfiguration.Export(configuration);
        Assert.True(evidence.AllOwnerPathsExplicit);
        Assert.Equal(configuration[key], evidence.OwnerPaths[key]);
        Assert.Equal(configuration[key], evidence.Settings[key]);
        Assert.StartsWith(root + Path.DirectorySeparatorChar, Path.Combine(evidence.OwnerPaths[key], "recovery-v1", "owner.lock"));
        Assert.StartsWith(root + Path.DirectorySeparatorChar, Path.Combine(evidence.OwnerPaths[key], "writer.lock"));
    }

    [Fact]
    public void EveryDurableReplayOwnerMustHaveAnExplicitRunOwnedPathBeforeRegistration()
    {
        var root = Path.Combine(Path.GetTempPath(), "backtesting-owned-path-test", Guid.NewGuid().ToString("N"));
        var settings = BacktestingRunStoragePaths.Create(root);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        BacktestingRunStoragePaths.Require(configuration, root);
        foreach (var key in TomasAI.IFM.Application.Api.Server.Core.Hosting.Modes.HistoricalSessionReplay.OwnerPathKeys)
        {
            var original = configuration[key]; configuration[key] = null;
            Assert.Throws<InvalidOperationException>(() => BacktestingRunStoragePaths.Require(configuration, root));
            configuration[key] = Path.Combine(root, "..", "shared-owner");
            Assert.Throws<InvalidOperationException>(() => BacktestingRunStoragePaths.Require(configuration, root));
            configuration[key] = original;
        }
        Assert.Equal(Path.Combine(root, "emulator-ledger.json"), configuration["TradeBroker:Emulator:LedgerPath"]);
    }
    [Fact]
    public void ReplayIndicatorIncidentsRequireTheirRunDirectoryAndNeverUseSharedDevelopmentState()
    {
        var environment = Substitute.For<Microsoft.Extensions.Hosting.IHostEnvironment>();
        environment.ContentRootPath.Returns("C:/repos/IFM"); environment.EnvironmentName.Returns("Backtesting");
        Assert.Throws<InvalidOperationException>(() => TomasAI.IFM.Application.Api.Server.Core.HostedServices.IndicatorHealthMonitor.ResolveStatePath(environment, Clock(), null));
        var root = Path.Combine(Path.GetTempPath(), "backtesting-test-run-" + Guid.NewGuid().ToString("N"));
        var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Backtesting:MutableDirectory"] = root }).Build();
        Assert.Equal(Path.Combine(root, "health", "indicators.json"),
            TomasAI.IFM.Application.Api.Server.Core.HostedServices.IndicatorHealthMonitor.ResolveStatePath(environment, Clock(), config));
        environment.EnvironmentName.Returns("Development");
        Assert.Equal(Path.Combine(environment.ContentRootPath, ".artifacts", "indicator-health", "Development.json"),
            TomasAI.IFM.Application.Api.Server.Core.HostedServices.IndicatorHealthMonitor.ResolveStatePath(environment, TimeProvider.System, config));
    }
    [Fact]
    public void ReplayInitializationDoesNotActivateDetachedPhysicalWarmupOrRecoveryLoops()
    {
        var scope = ApplicationAnalyticsScope.ForEsDailyReplay(Clock());
        foreach (var type in new[] {
            typeof(TomasAI.IFM.Application.Api.Server.Core.HostedServices.EmaRegimeWarmupService),
            typeof(TomasAI.IFM.Application.Api.Server.Core.HostedServices.SessionAnalyticsStartupService),
            typeof(TomasAI.IFM.Application.Api.Server.Core.HostedServices.TradeFeedRecoveryStartupService) })
        { Assert.False(scope.Initializes(type)); Assert.False(scope.Runs(type)); }
    }
    [Fact]
    public async Task HistoricalPreparationCannotProcessLiveEsFramesOrReleaseOrderActors()
    {
        var clock = Clock(); var scope = ApplicationAnalyticsScope.ForEsDailyReplay(clock);
        var bootstrap = TomasAI.IFM.Shared.EventModelActor.ActorSystemBootstrap.For(Substitute.For<TomasAI.IFM.Shared.EventModelActor.Contracts.IActorSupervisor>());
        bootstrap.RequireCoordinatedStartup(); bootstrap.ConfigurePreparationCommands(scope.PreparationCommands);
        bootstrap.Complete(); await bootstrap.ActivateStartupAsync(default);
        bootstrap.DemandPreparationCommand(
            TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.ActivateEsDailySessionCommand.Actor,
            TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.ImportEsDailyArchiveSessionCommand.Verb);
        Assert.Throws<InvalidOperationException>(() => bootstrap.DemandPreparationCommand(
            TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.ObserveEsDailyFramesCommand.Actor,
            TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.ObserveEsDailyFramesCommand.Verb));
        using var cancel = new CancellationTokenSource();
        var waiting = bootstrap.WaitForBusinessAsync("BrokerOrderCommand", cancel.Token);
        Assert.False(waiting.IsCompleted); Assert.False(bootstrap.BusinessIsActive);
        cancel.Cancel(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
    }
    static ReplayTimeProvider Clock() => new(new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero), new(Guid.NewGuid(), 1));
    static IndicatorHealthReader Reader(ReplayTimeProvider clock, ApplicationAnalyticsScope? scope)
    {
        var databases = Substitute.For<IDbContextFactory>();
        var market = Substitute.For<IMarketDataApi>();
        market.TryGetOnTheRunFuturesContract("ES", out Arg.Any<FuturesContractV3ReadModel>()).Returns(call =>
        {
            call[1] = new FuturesContractV3ReadModel("ES20261218", "Synthetic ES", "ES", "ESZ6", "FUT", "USD", "CME", "50", new(2026, 12, 18), true, true);
            return true;
        });
        return new(databases, market, new CmeFuturesMarketSessionCalendar(), clock,
            Substitute.For<IRegimeDiscoveryMarketSignalSnapshotProvider>(), scope: scope);
    }
    [Fact]
    public async Task SelectedReplayWorkloadStillFailsForEveryMissingRequiredProducerAndDailyIti()
    {
        var clock = Clock(); var scope = ApplicationAnalyticsScope.ForEsDailyReplay(clock);
        var rows = await Reader(clock, scope).ReadAsync(new(2026, 11, 4), default);
        Assert.NotEmpty(rows); Assert.All(rows, row => Assert.False(row.Ready));
        foreach (var frame in IndicatorHealthRegistry.IntradayFrames)
        {
            Assert.Contains(rows, row => row.TimeFrame == frame && row.Indicator == "ADX14/DI");
            Assert.Contains(rows, row => row.TimeFrame == frame && row.Indicator == "ATR14/Baseline");
        }
        Assert.Contains(rows, row => row.TimeFrame == TimeFrameType.FiveMinutes && row.Indicator == "EMA20/50/200/Slopes");
        Assert.Contains(rows, row => row.TimeFrame == TimeFrameType.Daily && row.Indicator == "ITI state");
        Assert.Contains(rows, row => row.Indicator == "Session VWAP");
        Assert.DoesNotContain(rows, row => row.Indicator == "RegimeDiscovery inputs");
        Assert.DoesNotContain(rows, row => row.ContractId == "VX" || row.TimeFrame is TimeFrameType.Weekly or TimeFrameType.Monthly);
        Assert.NotEmpty(ApplicationOperationalReadiness.Missing(new(false, new(2026, 11, 4), []), rows, new(2026, 11, 4), false,
            TomasAI.IFM.Application.MarketData.Databento.Resiliency.RequiredFuturesContractSet.ReplayEsDaily));
    }
    [Fact]
    public async Task UnselectedDevelopmentAuditKeepsDailyVxAndAllThreeHorizons()
    {
        var rows = await Reader(Clock(), null).ReadAsync(new(2026, 11, 4), default);
        Assert.Contains(rows, row => row.TimeFrame == TimeFrameType.Daily && row.Indicator == "ADX14/DI");
        Assert.Contains(rows, row => row.TimeFrame == TimeFrameType.Daily && row.Indicator == "EMA20/50/200/Slopes");
        Assert.Contains(rows, row => row.ContractId == "VX");
        Assert.Contains(rows, row => row.TimeFrame == TimeFrameType.Weekly && row.Indicator == "ITI state");
        Assert.Contains(rows, row => row.TimeFrame == TimeFrameType.Monthly && row.Indicator == "ITI state");
        Assert.Contains(rows, row => row.Indicator == "RegimeDiscovery inputs");
    }
    [Fact]
    public async Task WorkloadSelectionCannotRelaxPhysicalOrForeignRunStartup()
    {
        Assert.Throws<InvalidOperationException>(() => ApplicationAnalyticsScope.ForEsDailyReplay(TimeProvider.System));
        var scope = ApplicationAnalyticsScope.ForEsDailyReplay(Clock());
        await Assert.ThrowsAsync<InvalidOperationException>(() => Reader(Clock(), scope).ReadAsync(new(2026, 11, 4), default));
    }
}
