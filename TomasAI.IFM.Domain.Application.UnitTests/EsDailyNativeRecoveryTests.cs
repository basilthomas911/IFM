using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.State;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;

namespace TomasAI.IFM.Domain.Application.UnitTests;

public sealed partial class EsDailyNativeInputQueueTests
{
    [Fact]
    public void A_historical_failure_remains_visible_without_misreporting_today_as_unhealthy()
    {
        var result = EsDailyNativeIntakeHealthCheck.Result(null, "Historical source gap", "2026-12-09", "2026-12-07");
        Assert.Equal(Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Degraded, result.Status);
        Assert.Contains("Historical source gap", result.Description);
        Assert.Equal("2026-12-07", result.Data["historicalSessionDate"]);
        var current = EsDailyNativeIntakeHealthCheck.Result("Today's history is incomplete", "Historical source gap", "2026-12-09", "2026-12-07");
        Assert.Equal(Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Unhealthy, current.Status);
        Assert.Equal("Today's history is incomplete", current.Description);
        Assert.Equal("Historical source gap", current.Data["historicalRecovery"]);
        Assert.Equal(Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Healthy,
            EsDailyNativeIntakeHealthCheck.Result(null, null, "2026-12-09", "2026-12-07").Status);
    }
    sealed class RecoveryClock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 9, 15, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
    static GenerateFuturesItiSignalCommand DatedSource(int day, long ordinal)
    {
        var at = new DateTime(2026, 12, day, 14, 30, 0, DateTimeKind.Utc);
        var date = new DateOnly(2026, 12, day);
        var cursor = new FuturesItiSourceCursor("GLBX.MDP3", 1, 123, Epoch, ordinal, ordinal, at, at);
        return new("ES20261218", date, TimeFrameType.Daily, at, 6000.25, 0)
        {
            InputsFrozen = true, SourceCursor = cursor,
            CommandId = EsDailyNativeCommandFactory.SourceIdentity("ES20261218", date, cursor)
        };
    }

    [Fact]
    public async Task A_stalled_historical_consumer_does_not_hold_todays_batch_and_originals_survive_restart()
    {
        var old = new[] { DatedSource(7, 1), DatedSource(7, 2) };
        var yesterday = DatedSource(8, 1); var today = DatedSource(9, 1);
        await using (var live = new EsDailyNativeInputQueue(directory))
        await using (var routing = new EsDailyNativeRecovery(live, new RecoveryClock(), new CmeFuturesMarketSessionCalendar()))
        {
            await live.AppendAsync(old, default); await live.AppendAsync([yesterday], default);
            await live.AppendAsync([today], default);
            var current = (await routing.PeekCurrentAsync(default))!;
            await routing.MigratePendingAsync(default);
            var stalled = (await routing.Historical!.PeekAsync(default))!;
            Assert.Equal(today.CommandId, Assert.Single(current.Sources).CommandId);
            Assert.Equal(old.Select(FuturesItiJournalEnvelope.Encode), stalled.Sources.Select(FuturesItiJournalEnvelope.Encode), ByteArrayComparer.Instance);
            // Deliberately never acknowledge the historical actor's lease.
            await routing.AcknowledgeCurrentAsync(current, default);
            Assert.Null(await routing.PeekCurrentAsync(default));
            Assert.Same(stalled, await routing.Historical.PeekAsync(default));
            Assert.False(routing.AllowsEntries(old[0].ValueDate, historical: true));
            Assert.False(routing.AllowsEntries(old[0].ValueDate, historical: false));
            Assert.False(routing.AllowsEntries(today.ValueDate, historical: true));
            Assert.True(routing.AllowsEntries(today.ValueDate, historical: false));
            Assert.False(routing.AllowsEntries(today.ValueDate.AddDays(1), historical: false));
        }
        await using var reopened = new EsDailyNativeInputQueue(directory);
        await using var recovered = new EsDailyNativeRecovery(reopened, new RecoveryClock(), new CmeFuturesMarketSessionCalendar());
        Assert.Null(await recovered.PeekCurrentAsync(default));
        var first = (await recovered.Historical!.PeekAsync(default))!;
        Assert.Equal(old.Select(value => value.CommandId), first.Sources.Select(value => value.CommandId));
        await recovered.Historical.AcknowledgeAsync(first, default);
        Assert.Equal(yesterday.CommandId, Assert.Single((await recovered.Historical.PeekAsync(default))!.Sources).CommandId);
    }

    sealed class ByteArrayComparer : IEqualityComparer<byte[]>
    {
        public static readonly ByteArrayComparer Instance = new();
        public bool Equals(byte[]? x, byte[]? y) => x is not null && y is not null && x.AsSpan().SequenceEqual(y);
        public int GetHashCode(byte[] value) => value.Length;
    }

    [Fact]
    public async Task Crash_after_recovery_commit_before_live_ack_is_idempotent_and_retains_batch_boundary()
    {
        await using (var live = new EsDailyNativeInputQueue(directory))
        await using (var recovery = new EsDailyNativeRecovery(live, new RecoveryClock(), new CmeFuturesMarketSessionCalendar()))
        {
            await live.AppendAsync([DatedSource(7, 1), DatedSource(7, 2)], default);
            var pending = (await live.PeekAsync(default))!;
            await recovery.Historical!.AppendAsync(pending.Sources, default);
            // Simulates process death before acknowledging the source outbox.
        }
        await using var restored = new EsDailyNativeInputQueue(directory);
        await using var routing = new EsDailyNativeRecovery(restored, new RecoveryClock(), new CmeFuturesMarketSessionCalendar());
        await routing.MigratePendingAsync(default);
        Assert.Null(await routing.PeekCurrentAsync(default));
        var only = (await routing.Historical!.PeekAsync(default))!;
        Assert.Equal(2, only.Sources.Length);
        await routing.Historical.AcknowledgeAsync(only, default);
        Assert.Null(await routing.Historical.PeekAsync(default));
    }

    [Fact]
    public async Task A_failed_destination_commit_cannot_acknowledge_or_lose_original_inputs()
    {
        await using var live = new EsDailyNativeInputQueue(directory);
        await live.AppendAsync([DatedSource(7, 1)], default);
        File.WriteAllText(Path.Combine(directory, "historical-recovery"), "blocked destination");
        await using var routing = new EsDailyNativeRecovery(live, new RecoveryClock(), new CmeFuturesMarketSessionCalendar());
        var error = await Record.ExceptionAsync(() => routing.MigratePendingAsync(default));
        Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString());
        Assert.Equal(DatedSource(7, 1).CommandId, Assert.Single((await live.PeekAsync(default))!.Sources).CommandId);
        await routing.AppendAsync([DatedSource(9, 1)], default);
        var current = (await routing.PeekCurrentAsync(default))!;
        Assert.Equal(DatedSource(9, 1).CommandId, Assert.Single(current.Sources).CommandId);
        await routing.AcknowledgeCurrentAsync(current, default);
        File.Delete(Path.Combine(directory, "historical-recovery"));
        await routing.MigratePendingAsync(default);
        Assert.Null(await routing.PeekCurrentAsync(default));
        Assert.Single((await routing.Historical!.PeekAsync(default))!.Sources);
    }

    [Fact]
    public async Task Replay_keeps_the_original_frame_bound_FIFO_instead_of_using_calendar_recovery()
    {
        var (clock, barrier, registry) = ReplayOwner();
        await using var live = new EsDailyNativeInputQueue(directory, registry, clock);
        await using var routing = new EsDailyNativeRecovery(live, new RecoveryClock(), new CmeFuturesMarketSessionCalendar());
        var root = barrier.BeginFrame(clock.Identity, 1);
        using (registry.EnterRoot(root)) await live.AppendAsync([DatedSource(7, 1)], default);
        root.CompleteAfterDurableEffectsRegistered();
        Assert.Null(routing.Historical);
        Assert.True(routing.AllowsEntries(new(2026, 12, 7), historical: false));
        Assert.False(routing.AllowsEntries(new(2026, 12, 7), historical: true));
        var original = (await routing.PeekCurrentAsync(default))!;
        Assert.NotNull(original.ReplayEffect); Assert.True(barrier.OutstandingCount > 0);
        await routing.AcknowledgeCurrentAsync(original, default); Assert.Equal(0, barrier.OutstandingCount);
    }

    [Fact]
    public async Task Globex_rollover_moves_pending_work_to_recovery_without_waiting_until_midnight_or_retimestamping_it()
    {
        var clock = new RecoveryClock { Now = new(2026, 12, 9, 22, 59, 0, TimeSpan.Zero) };
        var calendar = new CmeFuturesMarketSessionCalendar();
        await using var live = new EsDailyNativeInputQueue(directory);
        await using var routing = new EsDailyNativeRecovery(live, clock, calendar);
        var original = DatedSource(9, 1);
        await live.AppendAsync([original], default);
        Assert.True(EsDailyNativeRecovery.IsCurrentSession(original.ValueDate, clock, calendar));
        Assert.NotNull(await routing.PeekCurrentAsync(default));
        clock.Now = clock.Now.AddMinutes(2);
        Assert.False(EsDailyNativeRecovery.IsCurrentSession(original.ValueDate, clock, calendar));
        Assert.Null(await routing.PeekCurrentAsync(default));
        await routing.MigratePendingAsync(default);
        var recovered = Assert.Single((await routing.Historical!.PeekAsync(default))!.Sources);
        Assert.Equal(original.Timestamp, recovered.Timestamp); Assert.Equal(original.CommandId, recovered.CommandId);
    }

    [Fact]
    public async Task Fresh_capture_preserves_same_day_legacy_order_without_waiting_for_old_day_migration()
    {
        await using var live = new EsDailyNativeInputQueue(directory);
        await live.AppendAsync([DatedSource(7, 1)], default);
        await live.AppendAsync([DatedSource(9, 1)], default);
        await using var routing = new EsDailyNativeRecovery(live, new RecoveryClock(), new CmeFuturesMarketSessionCalendar());
        await routing.AppendAsync([DatedSource(9, 2)], default);
        Assert.Equal(DatedSource(7, 1).CommandId, Assert.Single((await live.PeekAsync(default))!.Sources).CommandId);
        var first = (await routing.PeekCurrentAsync(default))!;
        Assert.Equal(DatedSource(9, 1).CommandId, Assert.Single(first.Sources).CommandId);
        await routing.AcknowledgeCurrentAsync(first, default);
        Assert.Equal(DatedSource(9, 2).CommandId, Assert.Single((await routing.PeekCurrentAsync(default))!.Sources).CommandId);
    }
}
