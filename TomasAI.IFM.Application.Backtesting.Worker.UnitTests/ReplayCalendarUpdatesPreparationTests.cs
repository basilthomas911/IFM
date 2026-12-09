using System.Security.Cryptography;
using System.Text.Json;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.FinancialModelingPrep;
using TomasAI.IFM.Domain.Application.Shared;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Shared.DownloadLog;
using TomasAI.IFM.Domain.MarketData.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

public sealed class ReplayCalendarUpdatesPreparationTests
{
    static readonly DateOnly Date = new(2026, 11, 4);
    static readonly DateTimeOffset Now = new(2026, 11, 4, 0, 0, 0, TimeSpan.Zero);
    static readonly DateTimeOffset Due = Now.AddHours(13);
    sealed class Registration(Func<CancellationToken, ValueTask> callback) : IDisposable
    {
        public bool Disposed { get; private set; }
        public ValueTask Invoke(CancellationToken token = default) => callback(token);
        public void Dispose() => Disposed = true;
    }
    sealed class RecordingScheduler(ReplayTimeProvider clock) : IReplayBusinessScheduler
    {
        public TimeProvider BusinessClock => clock;
        public readonly List<(string Owner, TimeSpan Due, TimeSpan Period, Registration Registration)> Items = [];
        public IDisposable Schedule(string owner, TimeSpan dueTime, TimeSpan period, Func<CancellationToken, ValueTask> execute)
        { var value = new Registration(execute); Items.Add((owner, dueTime, period, value)); return value; }
    }
    sealed class Fixture : IDisposable
    {
        public readonly string DirectoryPath = Path.Combine(Path.GetTempPath(), "ifm-calendar-updates-" + Guid.NewGuid().ToString("N"));
        public readonly ReplayTimeProvider Clock = new(Now, new(Guid.NewGuid(), 1));
        public readonly ReplayCausalBarrier Barrier;
        public readonly ReplayCausalWorkRegistry Registry;
        public readonly RecordingScheduler Scheduler;
        public readonly IActorService Actors = Substitute.For<IActorService>();
        public readonly IDownloadLogCommandApi Downloads = Substitute.For<IDownloadLogCommandApi>();
        public readonly IMarketSessionCalendar Calendar = Substitute.For<IMarketSessionCalendar>();
        public readonly ApplicationStartupContext Context = new(Date, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        long sequence;
        public Fixture()
        {
            Directory.CreateDirectory(DirectoryPath); Barrier = new(Clock.Identity); Registry = new(Clock, Barrier); Scheduler = new(Clock);
            Calendar.GetValueDate(Arg.Any<DateTimeOffset>()).Returns(Date);
            Actors.RequestAsync<ApplyEconomicCalendarsImportCommand, EconomicCalendarId>(Arg.Any<ApplyEconomicCalendarsImportCommand>(), Arg.Any<CancellationToken>())
                .Returns(new ServiceResult<Guid>(Guid.NewGuid()));
            Downloads.RecordAsync(Arg.Any<MarketDataDownloadOutcome>(), Arg.Any<CancellationToken>())
                .Returns(new ServiceResult<GuidResult>(new GuidResult(Guid.NewGuid())));
        }
        public async Task Frame(Func<Task> work)
        {
            var root = Barrier.BeginFrame(Clock.Identity, ++sequence);
            try { using (Registry.EnterRoot(root)) await work(); }
            finally { root.CompleteAfterDurableEffectsRegistered(); }
            Assert.Equal(0, Barrier.OutstandingCount);
        }
        public async Task Dispatch(ReplayBusinessScheduler scheduler, Func<Task, Task>? inspect = null)
        {
            var root = Barrier.BeginFrame(Clock.Identity, ++sequence);
            using (Registry.EnterRoot(root))
            {
                var pending = scheduler.DispatchDueAsync(root, default).AsTask();
                if (inspect is not null) await inspect(pending); else await pending;
            }
            root.CompleteAfterDurableEffectsRegistered();
            Assert.Equal(0, Barrier.OutstandingCount);
        }
        public ReplayCalendarUpdatesPreparation Prepare(IReadOnlyList<ReplayLocalFile> files, IReplayBusinessScheduler? scheduler = null)
            => new(files, Clock, Barrier, scheduler ?? Scheduler, Calendar, Actors, Downloads);
        public ReplayLocalFile Archive(DateTimeOffset? asOf = null, string kind = "OriginalAcceptedEconomicCalendarEvents", bool corruptPayloadHash = false,
            DateOnly? coverageDate = null)
        {
            var at = asOf ?? Due;
            var rows = Enumerable.Range(-1, 3).Select(offset =>
            {
                var date = (coverageDate ?? Date).AddDays(offset); var instant = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
                var fact = new EconomicCalendarsImportedCompleteEvent
                {
                    Id = Guid.NewGuid(), CommandId = Guid.NewGuid(), EntityId = new(instant, "ZZ", "ImportEconomicCalendars"),
                    ImportedDate = instant, CountryCodes = ["US"], EconomicCalendars = [],
                };
                fact = fact with { DownloadOutcome = new()
                {
                    Dataset = MarketDataDownloadDataset.EconomicCalendar, ValueDate = date, Scope = "US", ImportCommandId = fact.CommandId,
                    SourceTerminalEventId = fact.Id, RequestedAtUtc = at.UtcDateTime.AddMinutes(-2), StartedAtUtc = at.UtcDateTime.AddMinutes(-2),
                    FinishedAtUtc = at.UtcDateTime.AddMinutes(-1), Status = MarketDataDownloadStatus.Completed, DownloadedRecordCount = 0, PersistedRecordCount = 0
                }};
                return new ReplayEconomicCalendarImport.CalendarEvent(date, fact.DownloadOutcome.RequestedAtUtc, fact.DownloadOutcome.FinishedAtUtc,
                    fact.CommandId, fact.Id, corruptPayloadHash ? new('0', 64) : fact.DownloadOutcome.ComputeHash(), 42 + offset, 1,
                    $"market-data/economic-calendar/accepted/{fact.CommandId:N}", typeof(EconomicCalendarsImportedCompleteEvent).AssemblyQualifiedName!,
                    Convert.ToBase64String(new EventLogMessagePackCodec(compressed: true).Serialize(fact)));
            }).ToArray();
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new ReplayEconomicCalendarImport.CalendarArchive(1, kind, at, rows));
            var path = Path.Combine(DirectoryPath, Guid.NewGuid().ToString("N") + ".json"); File.WriteAllBytes(path, bytes);
            return new(path, bytes.Length, Convert.ToHexStringLower(SHA256.HashData(bytes)));
        }
        public void NoBusinessCalls() { Assert.Empty(Actors.ReceivedCalls()); Assert.Empty(Downloads.ReceivedCalls()); }
        public void Dispose() => Directory.Delete(DirectoryPath, true);
    }

    [Fact]
    public async Task PreparingOnlySchedulesFrozenAvailabilityAndCopiesTheCallerCollection()
    {
        using var f = new Fixture(); var source = f.Archive(); var inputs = new List<ReplayLocalFile> { source };
        using var preparation = f.Prepare(inputs); inputs.Clear(); inputs.Add(f.Archive(Due.AddHours(1)));
        await f.Frame(() => preparation.PrepareAsync(f.Context, default));
        var timer = Assert.Single(f.Scheduler.Items); Assert.Equal("ReplayCalendarUpdate/" + source.Sha256, timer.Owner);
        Assert.Equal(Due - Now, timer.Due); Assert.Equal(Timeout.InfiniteTimeSpan, timer.Period); f.NoBusinessCalls();
        await f.Frame(() => preparation.PrepareAsync(f.Context, default)); Assert.Single(f.Scheduler.Items);
    }

    [Fact]
    public async Task ActualLogicalSchedulerWaitsForDueFrameAndJoinsNormalActorCommands()
    {
        using var f = new Fixture(); using var scheduler = new ReplayBusinessScheduler(f.Clock, f.Barrier, f.Registry);
        using var preparation = f.Prepare([f.Archive()], scheduler);
        await f.Frame(() => preparation.PrepareAsync(f.Context, default)); f.NoBusinessCalls(); Assert.Equal(Due, f.Clock.NextTimerUtc);
        f.Clock.AdvanceClockTo(Due.AddTicks(-1)); await f.Dispatch(scheduler); f.NoBusinessCalls();
        f.Clock.AdvanceClockTo(Due); var accepted = new TaskCompletionSource<ServiceResult<Guid>>(TaskCreationOptions.RunContinuationsAsynchronously);
        Guid? commandFrame = null;
        var commandStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Actors.RequestAsync<ApplyEconomicCalendarsImportCommand, EconomicCalendarId>(Arg.Any<ApplyEconomicCalendarsImportCommand>(), Arg.Any<CancellationToken>())
            .Returns(_ => { commandFrame = f.Clock.ReplayFrameId; commandStarted.TrySetResult(); return new ValueTask<ServiceResult<Guid>>(accepted.Task); });
        await f.Dispatch(scheduler, async pending =>
        {
            await commandStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(pending.IsCompleted); Assert.Equal(f.Clock.ReplayFrameId, commandFrame); Assert.Empty(f.Downloads.ReceivedCalls());
            accepted.SetResult(new ServiceResult<Guid>(Guid.NewGuid())); await pending.WaitAsync(TimeSpan.FromSeconds(5));
        });
        Assert.Equal(3, f.Actors.ReceivedCalls().Count()); Assert.Equal(3, f.Downloads.ReceivedCalls().Count());
        Assert.Null(f.Clock.NextTimerUtc);
    }

    [Theory]
    [InlineData("empty")][InlineData("too-many")][InlineData("duplicate")][InlineData("order")][InlineData("same-time")]
    [InlineData("other-session")][InlineData("kind")][InlineData("file-hash")][InlineData("oversized")]
    public async Task RejectsInvalidEntireScheduleBeforeInstallingAnyTimer(string fault)
    {
        using var f = new Fixture(); var first = f.Archive(); var second = f.Archive(Due.AddHours(1));
        IReadOnlyList<ReplayLocalFile> inputs = fault switch
        {
            "empty" => [], "too-many" => Enumerable.Range(0, 33).Select(_ => f.Archive()).ToArray(), "duplicate" => [first, first],
            "order" => [second, first], "same-time" => [first, f.Archive()],
            "kind" => [first, f.Archive(Due.AddHours(1), "Invalid")], "file-hash" => [first, second with { Sha256 = new('0', 64) }],
            "oversized" => [first, second with { Bytes = 4 * 1024 * 1024 + 1 }], _ => [first, second]
        };
        if (fault == "other-session") f.Calendar.GetValueDate(Due.AddHours(1)).Returns(Date.AddDays(1));
        using var preparation = f.Prepare(inputs);
        await Assert.ThrowsAnyAsync<Exception>(() => f.Frame(() => preparation.PrepareAsync(f.Context, default)));
        Assert.Empty(f.Scheduler.Items); f.NoBusinessCalls();
    }

    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task CallbackRequiresTheExactAvailabilityTimeAndAnActiveLogicalFrame(bool wrongTime)
    {
        using var f = new Fixture(); using var preparation = f.Prepare([f.Archive()]);
        await f.Frame(() => preparation.PrepareAsync(f.Context, default)); var timer = Assert.Single(f.Scheduler.Items).Registration;
        f.Clock.AdvanceClockTo(wrongTime ? Due.AddTicks(-1) : Due);
        if (wrongTime) await Assert.ThrowsAsync<InvalidOperationException>(() => f.Frame(() => timer.Invoke().AsTask()));
        else await Assert.ThrowsAsync<InvalidOperationException>(() => timer.Invoke().AsTask());
        f.NoBusinessCalls();
    }

    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task DueCallbackRevalidatesImmutableBytesAndOriginalPayloadBeforeActorAdmission(bool corruptFile)
    {
        using var f = new Fixture(); var source = f.Archive(corruptPayloadHash: !corruptFile);
        using var preparation = f.Prepare([source]); await f.Frame(() => preparation.PrepareAsync(f.Context, default));
        if (corruptFile) await File.AppendAllTextAsync(source.Path, " ");
        f.Clock.AdvanceClockTo(Due);
        await Assert.ThrowsAnyAsync<Exception>(() => f.Frame(() => f.Scheduler.Items.Single().Registration.Invoke().AsTask())); f.NoBusinessCalls();
    }

    [Fact]
    public async Task DisposingCancelsEveryRegistrationAndFencesStaleCallbacksAndRepreparation()
    {
        using var f = new Fixture(); var preparation = f.Prepare([f.Archive(), f.Archive(Due.AddHours(1))]);
        await f.Frame(() => preparation.PrepareAsync(f.Context, default)); preparation.Dispose(); preparation.Dispose();
        Assert.All(f.Scheduler.Items, timer => Assert.True(timer.Registration.Disposed));
        f.Clock.AdvanceClockTo(Due);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => f.Frame(() => f.Scheduler.Items[0].Registration.Invoke().AsTask()));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => f.Frame(() => preparation.PrepareAsync(f.Context, default))); f.NoBusinessCalls();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AlreadyAvailableAndExactStartupVersionsDoNotBecomeFakeOverdueTimers(bool exactStartup)
    {
        using var f = new Fixture(); var source = f.Archive(exactStartup ? Now : Now.AddMinutes(-1));
        using var preparation = f.Prepare([source]);
        await f.Frame(() => preparation.PrepareAsync(f.Context, default));
        Assert.Empty(f.Scheduler.Items); f.NoBusinessCalls();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InitialMorningAndAfternoonAdmissionPreserveOriginalVersionsAndOnlyScheduleFutureFacts(bool afternoon)
    {
        using var f = new Fixture(); var original = f.Archive(Now.AddMinutes(-1)); var update = f.Archive(Due);
        var startup = afternoon ? Now.AddHours(17).AddMinutes(55) : Now;
        f.Clock.AdvanceClockTo(startup);
        var coordinator = new ReplayCalendarPreparation(original, f.Clock, f.Barrier, f.Actors, f.Downloads, [update]);
        using var future = f.Prepare([update]);
        await f.Frame(async () =>
        {
            await future.PrepareAsync(f.Context, default);
            await coordinator.ImportAsync(new(Date.AddDays(-1), Date.AddDays(1), false, true, ["US"]));
        });
        var admitted = f.Actors.ReceivedCalls().SelectMany(call => call.GetArguments()).OfType<ApplyEconomicCalendarsImportCommand>().ToArray();
        Assert.Equal(afternoon ? 6 : 3, admitted.Length);
        Assert.All(admitted.Take(3), command => Assert.Equal(Now.AddMinutes(-2).UtcDateTime, command.Accepted.DownloadOutcome!.FinishedAtUtc));
        if (afternoon)
        {
            Assert.Empty(f.Scheduler.Items);
            Assert.All(admitted.Skip(3), command => Assert.Equal(Due.AddMinutes(-1).UtcDateTime, command.Accepted.DownloadOutcome!.FinishedAtUtc));
        }
        else
        {
            var timer = Assert.Single(f.Scheduler.Items); Assert.Equal(Due - Now, timer.Due);
            f.Clock.AdvanceClockTo(Due);
            await f.Frame(() => timer.Registration.Invoke().AsTask());
            Assert.Equal(6, f.Actors.ReceivedCalls().Count());
        }
        Assert.All(admitted, command => Assert.NotEqual(startup.UtcDateTime, command.Accepted.DownloadOutcome!.FinishedAtUtc));
    }

    [Fact]
    public async Task DatedHandoffUsesTheSameAvailableVersusFuturePartitionWithoutReusingPriorDateFacts()
    {
        using var f = new Fixture(); var nextDate = Date.AddDays(1);
        var nextStart = new DateTimeOffset(2026, 11, 5, 17, 55, 0, TimeSpan.Zero);
        var original = f.Archive(nextStart.AddHours(-2), coverageDate: nextDate);
        var available = f.Archive(nextStart.AddMinutes(-5), coverageDate: nextDate);
        var futureSource = f.Archive(nextStart.AddMinutes(5), coverageDate: nextDate);
        f.Clock.AdvanceClockTo(nextStart);
        f.Calendar.GetValueDate(Arg.Any<DateTimeOffset>()).Returns(nextDate);
        var coordinator = new ReplayCalendarPreparation(original, f.Clock, f.Barrier, f.Actors, f.Downloads, [available, futureSource]);
        using var updates = f.Prepare([available, futureSource]);
        await f.Frame(async () =>
        {
            await coordinator.ImportAsync(new(nextDate.AddDays(-1), nextDate.AddDays(1), false, true, ["US"]));
            await updates.PrepareAsync(f.Context with { ValueDate = nextDate }, default);
        });
        Assert.Equal(6, f.Actors.ReceivedCalls().Count());
        Assert.Equal(TimeSpan.FromMinutes(5), Assert.Single(f.Scheduler.Items).Due);
        var dates = f.Downloads.ReceivedCalls().SelectMany(call => call.GetArguments()).OfType<MarketDataDownloadOutcome>().Select(value => value.ValueDate).ToArray();
        Assert.All(dates, date => Assert.InRange(date, nextDate.AddDays(-1), nextDate.AddDays(1)));
        Assert.DoesNotContain(Date.AddDays(-1), dates);
    }

    [Fact]
    public async Task EarlierOriginalVersionRejectionCannotBeMaskedByALaterSuccessfulVersion()
    {
        using var f = new Fixture();
        var original = f.Archive(Now.AddMinutes(-2)); var later = f.Archive(Now.AddMinutes(-1));
        f.Actors.RequestAsync<ApplyEconomicCalendarsImportCommand, EconomicCalendarId>(Arg.Any<ApplyEconomicCalendarsImportCommand>(), Arg.Any<CancellationToken>())
            .Returns(new ServiceFailed<Guid>(999, "Controlled original-version rejection"), new ServiceOk<Guid>(Guid.NewGuid()));
        var preparation = new ReplayCalendarPreparation(original, f.Clock, f.Barrier, f.Actors, f.Downloads, [later]);
        await Assert.ThrowsAsync<IOException>(() => f.Frame(async () =>
        {
            await preparation.ImportAsync(new(Date.AddDays(-1), Date.AddDays(1), false, true, ["US"]));
        }));
        Assert.Single(f.Actors.ReceivedCalls());
        Assert.Empty(f.Downloads.ReceivedCalls());
    }

    [Theory]
    [InlineData("rejected")]
    [InlineData("cancelled")]
    [InlineData("unsubmitted")]
    public async Task EarlierNonthrowingImportFailureStopsTheActualVersionAdmissionLoop(string fault)
    {
        using var f = new Fixture();
        var versions = new[] { new ReplayCalendarSourceTimeline.Version(f.Archive(Now.AddMinutes(-2)), Now.AddMinutes(-2)),
            new ReplayCalendarSourceTimeline.Version(f.Archive(Now.AddMinutes(-1)), Now.AddMinutes(-1)) };
        var success = new FmpMarketDataImportResult(Date, Date, 1, 1, 0, 0, false, []);
        var failed = fault switch { "rejected" => success with { RejectedSubmissions = 1 },
            "cancelled" => success with { Cancelled = true }, _ => success with { RemainingUnsubmittedDates = 1 } };
        var calls = 0;
        await Assert.ThrowsAsync<InvalidOperationException>(() => ReplayCalendarPreparation.ImportVersionsAsync(versions,
            _ => Task.FromResult(++calls == 1 ? failed : success)));
        Assert.Equal(1, calls);
        f.NoBusinessCalls();
    }
}
