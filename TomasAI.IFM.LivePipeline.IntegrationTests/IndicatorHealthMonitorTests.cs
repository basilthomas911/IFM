using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.HostedServices;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesBbSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.RegimeDiscovery;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Shared.StatusConsole.Events;
using TomasAI.IFM.Shared.StatusConsole.ServiceApi;
using Xunit;

namespace TomasAI.IFM.LivePipeline.IntegrationTests;

public sealed class IndicatorHealthMonitorTests
{
    [Fact]
    public async Task Indicator_audit_waits_for_the_applied_parameter_generation_before_resolving_inputs()
    {
        var parameters = Substitute.For<TomasAI.IFM.Domain.Reference.Shared.ParameterSets.IParameterRuntimeSnapshot>();
        parameters.Enabled.Returns(true);
        var market = Substitute.For<IMarketDataApi>();
        var reader = new IndicatorHealthReader(Substitute.For<IDbContextFactory>(), market,
            new CmeFuturesMarketSessionCalendar(), new ManualClock(),
            Substitute.For<IRegimeDiscoveryMarketSignalSnapshotProvider>(), parameters);
        var row = Assert.Single(await reader.ReadAsync(new(2026,11,27), default));
        Assert.False(row.Ready);
        Assert.Equal("Parameter startup", row.Indicator);
        Assert.Empty(market.ReceivedCalls());
        Assert.DoesNotContain(parameters.ReceivedCalls(), call => call.GetMethodInfo().Name == "Resolve");
    }
    [Fact]
    public async Task Closed_session_does_not_audit_or_alert_on_missing_and_stale_live_data()
    {
        var clock = new ManualClock();
        var reader = Substitute.For<IIndicatorHealthReader>();
        var console = Substitute.For<IStatusConsoleEventProducer>();
        console.IsRunning.Returns(true);
        using var monitor = Create(reader,console,clock,closed:true);
        await monitor.StartAsync(default);
        clock.Advance(TimeSpan.FromHours(2));
        await Until(async () => (await Health(monitor)).Status == HealthStatus.Healthy);
        Assert.Equal("ScheduledStopped",(await Health(monitor)).Data["state"]);
        Assert.Empty(reader.ReceivedCalls());
        Assert.DoesNotContain(console.ReceivedCalls(),x => x.GetMethodInfo().Name == "PublishConsoleAsync");
        await monitor.StopAsync(default);
    }

    [Fact]
    public async Task Reopening_allows_initialization_and_a_large_failure_has_a_bounded_console_message()
    {
        var clock = new ManualClock();
        var sessions = Substitute.For<IFuturesMarketSessionAuthority>();
        var reader = Substitute.For<IIndicatorHealthReader>();
        var rows = Enumerable.Range(0,59).Select(i => new IndicatorHealthEntry("ES20261218",
            TimeFrameType.FiveMinutes,"indicator"+i,true,true,clock.GetUtcNow().AddHours(-1),
            clock.GetUtcNow(),"Stale observation")).ToArray();
        reader.ReadAsync(Arg.Any<DateOnly>(),Arg.Any<CancellationToken>()).Returns(rows);
        var console = Substitute.For<IStatusConsoleEventProducer>();
        console.IsRunning.Returns(true);
        using var monitor = Create(reader,console,clock,closed:true,authority:sessions);
        await monitor.StartAsync(default);
        clock.Advance(TimeSpan.FromHours(2));
        await Until(async () => (await Health(monitor)).Status == HealthStatus.Healthy);
        sessions.Current.Returns(new MarketSessionReadModel { OperationalValueDate = new(2026,11,9),
            ActiveValueDate = new(2026,11,9) });
        clock.Advance(TimeSpan.FromSeconds(5));
        await Until(() => Task.FromResult(reader.ReceivedCalls().Any()));
        clock.Advance(TimeSpan.FromSeconds(5));
        await Until(async () => (await Health(monitor)).Data["entries"] is IndicatorHealthEntry[] { Length:59 });
        Assert.Equal(HealthStatus.Degraded,(await Health(monitor)).Status);
        clock.Advance(TimeSpan.FromMinutes(5));
        await Until(async () => (await Health(monitor)).Status == HealthStatus.Unhealthy);
        await Until(() => Task.FromResult(console.ReceivedCalls().Any(x => x.GetMethodInfo().Name == "PublishConsoleAsync")));
        var notice = (StatusConsoleLoggedEvent)console.ReceivedCalls().Single(x => x.GetMethodInfo().Name == "PublishConsoleAsync").GetArguments()[0]!;
        Assert.Contains("59 stale",notice.StatusConsoleLog.Message);
        Assert.True(notice.StatusConsoleLog.Message.Length < 300);
        Assert.Equal(59,((IndicatorHealthEntry[])(await Health(monitor)).Data["entries"]).Length);
        await monitor.StopAsync(default);
    }

    [Fact]
    public async Task Weekly_strategy_not_ready_is_visible_without_a_global_veto_on_other_horizons()
    {
        var clock = new ManualClock();
        var reader = Substitute.For<IIndicatorHealthReader>();
        reader.ReadAsync(Arg.Any<DateOnly>(), Arg.Any<CancellationToken>()).Returns(new[]
        {
            new IndicatorHealthEntry("ES", TimeFrameType.FiveMinutes, "ATR14", true, true, clock.GetUtcNow(), null, ""),
            new IndicatorHealthEntry("ES", TimeFrameType.Weekly, "RegimeDiscovery inputs", false, false, null, null, "EMA200 unavailable")
                { AffectsGlobalReadiness = false }
        });
        var console = Substitute.For<IStatusConsoleEventProducer>(); console.IsRunning.Returns(true);
        using var monitor = Create(reader, console, clock);
        await monitor.StartAsync(default);
        await Until(() => Task.FromResult(reader.ReceivedCalls().Any()));
        clock.Advance(TimeSpan.FromSeconds(5));
        await Until(async () => (await Health(monitor)).Status == HealthStatus.Healthy);
        await monitor.StopAsync(default);
    }
    [Fact]
    public async Task Incident_storage_failure_is_visible_without_stopping_independent_monitoring()
    {
        var blocked = Path.GetTempFileName();
        try
        {
            var clock = new ManualClock();
            var reader = Substitute.For<IIndicatorHealthReader>();
            reader.ReadAsync(Arg.Any<DateOnly>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<IndicatorHealthEntry>());
            var console = Substitute.For<IStatusConsoleEventProducer>();
            console.IsRunning.Returns(true);
            using var monitor = Create(reader, console, clock, blocked);
            await monitor.StartAsync(default);
            await Until(() => Task.FromResult(reader.ReceivedCalls().Any(call => call.GetMethodInfo().Name == "ReadAsync")));
            var health = await Health(monitor);
            Assert.Equal(HealthStatus.Unhealthy, health.Status);
            Assert.Contains("persist", health.Description);
            await monitor.StopAsync(default);
        }
        finally { File.Delete(blocked); }
    }

    [Theory]
    [InlineData(TimeFrameType.FourHours, false)]
    [InlineData(TimeFrameType.Daily, false)]
    [InlineData(TimeFrameType.FourHours, true)]
    [InlineData(TimeFrameType.Daily, true)]
    public async Task Persisted_same_observation_Bollinger_centerline_qualifies_without_a_volatile_EMA_cache(TimeFrameType frame, bool catalogOnly)
    {
        var clock = new ManualClock();
        var date = new DateOnly(2026, 11, 9);
        var contract = frame == TimeFrameType.Daily ? "ES20991218" : "TEST-" + Guid.NewGuid().ToString("N");
        var series = StoredSessionIndicatorWarmup.LiveIndicatorSeries(contract);
        var market = Substitute.For<IMarketDataApi>();
        market.TryGetOnTheRunFuturesContract("ES", out Arg.Any<FuturesContractV3ReadModel>()).Returns(call =>
        { call[1] = new FuturesContractV3ReadModel { ContractId = contract }; return !catalogOnly; });
        market.PrepareSessionAsync(date, Arg.Any<CancellationToken>()).Returns([
            new FuturesContractV3ReadModel { ContractId = contract, Symbol = "ES", LastTradeDate = new(2099,12,18) }]);
        var databases = Substitute.For<IDbContextFactory>();
        databases.MarketDataDb.GetLatestFuturesBollingerBandSignalForTimeFrameAsync(series, date, frame, Arg.Any<CancellationToken>())
            .Returns(new FuturesBbSignalReadModel
            {
                Metadata = new() { ContractId = contract, SignalKey = new(series, MarketAnalyticsSignalKind.BollingerBand, frame, "test"),
                    MarketDataAsOfUtc = clock.GetUtcNow().AddMinutes(-1), IsValid = true },
                Ema20Center = 100, Width20Ratio = 1, Width20 = 2, Position20 = .5m, IsWarm = true
            });
        var reader = new IndicatorHealthReader(databases, market, new CmeFuturesMarketSessionCalendar(), clock,
            Substitute.For<IRegimeDiscoveryMarketSignalSnapshotProvider>());
        var rows = await reader.ReadAsync(date, default);
        Assert.True(Assert.Single(rows, row => row.TimeFrame == frame && row.Indicator == "Bollinger EMA20 centerline").Ready);
        Assert.DoesNotContain(rows, row => row.TimeFrame == TimeFrameType.Daily && row.Indicator == "TDI");
    }

    [Theory]
    [InlineData(TimeFrameType.FifteenSeconds)]
    [InlineData(TimeFrameType.OneMinute)]
    [InlineData(TimeFrameType.FiveMinutes)]
    [InlineData(TimeFrameType.FifteenMinutes)]
    [InlineData(TimeFrameType.OneHour)]
    [InlineData(TimeFrameType.FourHours)]
    public void Registry_requires_latest_completed_interval_not_a_new_four_hour_bar_every_five_minutes(TimeFrameType frame)
    {
        var at = new DateTimeOffset(2026, 11, 9, 11, 25, 0, TimeSpan.Zero);
        var expected = IndicatorHealthRegistry.MinimumSourceTime(frame, at, new CmeFuturesMarketSessionCalendar());
        Assert.Contains(frame, IndicatorHealthRegistry.IntradayFrames);
        Assert.True(IndicatorHealthRegistry.Evaluate("ES", frame, "ATR", true, true, expected.AddSeconds(1), expected).Ready);
        Assert.False(IndicatorHealthRegistry.Evaluate("ES", frame, "ATR", true, true, expected.AddSeconds(-1), expected).Ready);
        Assert.False(IndicatorHealthRegistry.Evaluate("ES", frame, "ATR", false, true, at, expected).Ready);
    }

    [Fact]
    public async Task Stalled_audit_raises_one_error_at_five_minutes_without_waiting_for_seed_or_feed()
    {
        var clock = new ManualClock();
        var reader = Substitute.For<IIndicatorHealthReader>();
        var pending = new TaskCompletionSource<IndicatorHealthEntry[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        reader.ReadAsync(Arg.Any<DateOnly>(), Arg.Any<CancellationToken>()).Returns(pending.Task);
        var console = Substitute.For<IStatusConsoleEventProducer>();
        console.IsRunning.Returns(true);
        using var monitor = Create(reader, console, clock);
        await monitor.StartAsync(default);
        await Until(() => Task.FromResult(reader.ReceivedCalls().Any(c => c.GetMethodInfo().Name == "ReadAsync")));
        clock.Advance(TimeSpan.FromMinutes(5).Subtract(TimeSpan.FromSeconds(1)));
        await Until(async () => (await Health(monitor)).Data["state"].ToString() == "Initializing");
        await console.DidNotReceive().PublishConsoleAsync(Arg.Any<StatusConsoleLoggedEvent>());
        clock.Advance(TimeSpan.FromSeconds(1));
        await Until(async () => (await Health(monitor)).Status == HealthStatus.Unhealthy);
        await Until(() => Task.FromResult(console.ReceivedCalls().Count(c => c.GetMethodInfo().Name == "PublishConsoleAsync") == 1));
        clock.Advance(TimeSpan.FromMinutes(5));
        await Task.Delay(30);
        await console.Received(1).PublishConsoleAsync(Arg.Is<StatusConsoleLoggedEvent>(e => e.StatusConsoleLog.DataType == "IndicatorHealthFailure.v1"));
        await monitor.StopAsync(default);
        pending.TrySetCanceled();
    }

    [Fact]
    public async Task Warm_indicators_are_reaudited_after_five_minutes_and_regression_fails_without_new_grace_period()
    {
        var clock = new ManualClock();
        var reader = Substitute.For<IIndicatorHealthReader>();
        IndicatorHealthEntry[] rows = [new("ES", TimeFrameType.OneHour, "ATR14", true, true, clock.GetUtcNow(), null, "")];
        reader.ReadAsync(Arg.Any<DateOnly>(), Arg.Any<CancellationToken>()).Returns(_ => rows);
        var console = Substitute.For<IStatusConsoleEventProducer>();
        console.IsRunning.Returns(true);
        using var monitor = Create(reader, console, clock);
        await monitor.StartAsync(default);
        await Until(() => Task.FromResult(reader.ReceivedCalls().Any(c => c.GetMethodInfo().Name == "ReadAsync")));
        clock.Advance(TimeSpan.FromSeconds(5));
        await Until(async () => (await Health(monitor)).Status == HealthStatus.Healthy);
        rows = [rows[0] with { Valid = false, Reason = "Projection stale" }];
        clock.Advance(TimeSpan.FromMinutes(5));
        await Until(() => Task.FromResult(reader.ReceivedCalls().Count(c => c.GetMethodInfo().Name == "ReadAsync") == 2));
        clock.Advance(TimeSpan.FromSeconds(5));
        await Until(async () => (await Health(monitor)).Status == HealthStatus.Unhealthy);
        await monitor.StopAsync(default);
    }

    [Fact]
    public void Restarted_unresolved_incident_keeps_its_original_deadline()
    {
        var started = DateTimeOffset.UtcNow;
        var incident = new IndicatorHealthMonitor.Incident(new(2026, 11, 9), started, Guid.NewGuid(), true, false);
        var encoded = System.Text.Json.JsonSerializer.Serialize(incident);
        var restored = System.Text.Json.JsonSerializer.Deserialize<IndicatorHealthMonitor.Incident>(encoded)!;
        Assert.False(IndicatorHealthMonitor.IsOverdue(restored, started.AddMinutes(5).AddTicks(-1)));
        Assert.True(IndicatorHealthMonitor.IsOverdue(restored, started.AddMinutes(5)));
        Assert.True(restored.Notified);
    }

    static IndicatorHealthMonitor Create(IIndicatorHealthReader reader, IStatusConsoleEventProducer console, ManualClock clock, string? root = null,bool closed=false, IFuturesMarketSessionAuthority? authority = null)
    {
        var sessions = authority ?? Substitute.For<IFuturesMarketSessionAuthority>();
        sessions.Current.Returns(new MarketSessionReadModel { OperationalValueDate=new(2026,11,9),ActiveValueDate = closed?null:new DateOnly(2026,11,9) });
        var environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns("Test");
        environment.ContentRootPath.Returns(root ?? Path.Combine(Path.GetTempPath(), "ifm-indicator-health-" + Guid.NewGuid().ToString("N")));
        return new(reader, sessions, clock, console, environment, NullLogger<IndicatorHealthMonitor>.Instance);
    }

    static Task<HealthCheckResult> Health(IndicatorHealthMonitor monitor) => monitor.CheckHealthAsync(new HealthCheckContext());

    static async Task Until(Func<Task<bool>> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!await condition()) await Task.Delay(10, timeout.Token);
    }

    sealed class ManualClock : TimeProvider
    {
        DateTimeOffset now = new(2026, 11, 9, 11, 0, 0, TimeSpan.Zero);
        readonly List<ManualTimer> timers = [];
        public override DateTimeOffset GetUtcNow() => now;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(callback, state);
            timers.Add(timer);
            return timer;
        }
        public void Advance(TimeSpan elapsed)
        {
            now += elapsed;
            foreach (var timer in timers.ToArray()) timer.Tick();
        }
        sealed class ManualTimer(TimerCallback callback, object? state) : ITimer
        {
            bool disposed;
            public bool Change(TimeSpan dueTime, TimeSpan period) => !disposed;
            public void Dispose() => disposed = true;
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
            public void Tick() { if (!disposed) callback(state); }
        }
    }
}
