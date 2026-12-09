using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.HostedServices;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.StatusConsole.Events;
using TomasAI.IFM.Shared.StatusConsole.ServiceApi;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class IndicatorHealthReplaySchedulerTests
{
    sealed class Fixture : IDisposable
    {
        internal readonly string Root = Path.Combine(Path.GetTempPath(), "ifm-health-replay-unit-" + Guid.NewGuid().ToString("N"));
        internal readonly ReplayTimeProvider Clock = new(new(2026, 11, 4, 14, 30, 0, TimeSpan.Zero), new(Guid.NewGuid(), 1));
        internal readonly ReplayCausalBarrier Barrier;
        internal readonly ReplayCausalWorkRegistry Registry;
        internal readonly ReplayBusinessScheduler Scheduler;
        internal readonly IIndicatorHealthReader Reader = Substitute.For<IIndicatorHealthReader>();
        internal readonly IStatusConsoleEventProducer Console = Substitute.For<IStatusConsoleEventProducer>();
        internal Fixture()
        { Barrier = new(Clock.Identity); Registry = new(Clock, Barrier); Scheduler = new(Clock, Barrier, Registry); Console.IsRunning.Returns(true); }
        internal IndicatorHealthMonitor Monitor()
        {
            var session = Substitute.For<IFuturesMarketSessionAuthority>();
            session.Current.Returns(new MarketSessionReadModel { OperationalValueDate = new(2026, 11, 4), ActiveValueDate = new(2026, 11, 4) });
            var host = Substitute.For<IHostEnvironment>(); host.EnvironmentName.Returns("Backtesting"); host.ContentRootPath.Returns(Root);
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Backtesting:MutableDirectory"] = Root }).Build();
            return new(Reader, session, Clock, Console, host, NullLogger<IndicatorHealthMonitor>.Instance, config, Scheduler);
        }
        public void Dispose() { Scheduler.Dispose(); if (Directory.Exists(Root)) Directory.Delete(Root, true); }
    }
    [Fact]
    public async Task ReplayAuditDoesNoBusinessReadBeforeItsTimerFrameAndJoinsTheActualRead()
    {
        using var f = new Fixture();
        var read = new TaskCompletionSource<IndicatorHealthEntry[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        Guid? captured = null;
        f.Reader.ReadAsync(Arg.Any<DateOnly>(), Arg.Any<CancellationToken>()).Returns(_ => { captured = f.Clock.ReplayFrameId; return read.Task; });
        using var monitor = f.Monitor(); await monitor.StartAsync(default);
        try
        {
            await Until(() => f.Clock.NextTimerUtc is not null);
            Assert.Empty(f.Reader.ReceivedCalls());
            var root = f.Barrier.BeginFrame(f.Clock.Identity, 1);
            using (f.Registry.EnterRoot(root))
            {
                var pending = f.Scheduler.DispatchDueAsync(root, default).AsTask();
                Assert.False(pending.IsCompleted); Assert.Equal(root.FrameId, captured);
                read.SetResult([new("ES20261218", TimeFrameType.FiveMinutes, "ATR14", true, true, f.Clock.GetUtcNow(), null, "")]);
                await pending.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Equal(HealthStatus.Healthy, (await monitor.CheckHealthAsync(new())).Status);
            }
            root.CompleteAfterDurableEffectsRegistered(); Assert.Equal(0, f.Barrier.OutstandingCount);
        }
        finally { await monitor.StopAsync(default); }
        Assert.Null(f.Clock.NextTimerUtc);
    }
    [Fact]
    public async Task OverdueIncidentKeepsItsHistoryAndJoinsNotificationPublicationUnderTheSameFrame()
    {
        using var f = new Fixture();
        var original = new IndicatorHealthMonitor.Incident(new(2026, 11, 4), f.Clock.GetUtcNow().AddMinutes(-6), Guid.NewGuid(), false, false);
        var path = Path.Combine(f.Root, "health", "indicators.json"); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(original));
        f.Reader.ReadAsync(Arg.Any<DateOnly>(), Arg.Any<CancellationToken>()).Returns([new("ES20261218", TimeFrameType.FiveMinutes, "ATR14", false, false, null, null, "Missing projection")]);
        var publish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); StatusConsoleLoggedEvent? notice = null;
        f.Console.PublishConsoleAsync(Arg.Any<StatusConsoleLoggedEvent>()).Returns(call => { notice = call.Arg<StatusConsoleLoggedEvent>(); return new ValueTask(publish.Task); });
        using var monitor = f.Monitor(); await monitor.StartAsync(default);
        try
        {
            await Until(() => f.Clock.NextTimerUtc is not null);
            var root = f.Barrier.BeginFrame(f.Clock.Identity, 1);
            using (f.Registry.EnterRoot(root))
            {
                var pending = f.Scheduler.DispatchDueAsync(root, default).AsTask();
                Assert.False(pending.IsCompleted); Assert.NotNull(notice);
                Assert.Equal(root.FrameId, MessageOrigins.Get(notice!)!.ReplayFrameId);
                Assert.Equal(original.Id, notice!.Id); publish.SetResult(); await pending.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Equal(HealthStatus.Unhealthy, (await monitor.CheckHealthAsync(new())).Status);
            }
            root.CompleteAfterDurableEffectsRegistered(); Assert.Equal(0, f.Barrier.OutstandingCount);
            var saved = JsonSerializer.Deserialize<IndicatorHealthMonitor.Incident>(await File.ReadAllTextAsync(path))!;
            Assert.Equal(original.StartedAtUtc, saved.StartedAtUtc); Assert.True(saved.Notified);
        }
        finally { publish.TrySetResult(); await monitor.StopAsync(default); }
    }
    static async Task Until(Func<bool> complete)
    { using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5)); while (!complete()) await Task.Delay(10, deadline.Token); }
}
