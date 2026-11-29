using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using NSubstitute;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.MarketData.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Shared.MarketData.Contracts.Historical;

namespace TomasAI.IFM.Application.MarketData.UnitTests;

public sealed class HistoricalAnalyticsWarmupServiceTests
{
    [Theory]
    [InlineData(26,18,30)] [InlineData(27,19,0)]
    public async Task Early_close_daily_baseline_uses_the_completed_indicator_session_instead_of_waiting_for_clearing(int day,int hour,int minute)
    {
        var calendar=new CmeFuturesMarketSessionCalendar(); var date=new DateOnly(2026,11,day);
        var clock=new CompletedSessionClock(new(2026,11,day,hour,minute,0,TimeSpan.Zero));
        var api=new FillingHistoricalApi(calendar){AvailableEnd=calendar.GetIndicatorSession(date).EndUtc};
        var store=new MemoryObservationStore(); var replay=new RecordingDailyReplayPublisher();
        var loader=new HistoricalDataLoader(api,new MemoryDataLoaderStore(),store,new NullHistoricalReplayPublisher(),calendar,clock);
        using var warmup=new HistoricalAnalyticsWarmupService(new(){Enabled=true},loader,store,replay,calendar,clock);
        await warmup.EnsureAsync(new(){DataLoadAttemptId=Guid.NewGuid(),Series=[new(){SeriesIdentity=Es,Schema=HistoricalDataSchema.OhlcvDaily}],
            StartDate=date.AddYears(-1),EndDate=date,MaximumCostUsd=10,MaximumBytes=1_073_741_824,NormalizationVersion="early-close",RequestedBy="test",AnalyticsTargetContractId="ES-ACTIVE"},default);
        Assert.Equal(date,warmup.BaselineValueDate);
        Assert.Equal(date,Assert.Single(api.Requests).EndDate); Assert.False(warmup.BaselineIsStale);
    }
    static readonly MarketSeriesIdentity Es = MarketSeriesIdentity.ForFuturesSeries(
        new FuturesSeriesId("ES", "calendar-front", "unadjusted", 1));

    [Fact]
    public async Task ProviderFailureDoesNotPreventStoredBaselineOrRepeatReplayOnRetry()
    {
        var fixture = new Fixture(enabled: true, seedCoverage: true);
        var dates = fixture.ObservationStore.Raw.Select(value => value.ValueDate).Order().ToArray();
        fixture.ObservationStore.Raw.RemoveAll(value => value.ValueDate >= dates[^5]);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.EnsureAsync(fixture.Request, default).AsTask());
            Assert.Equal(dates[^6], fixture.Service.BaselineValueDate);
            Assert.True(fixture.Service.BaselineIsStale);
            Assert.Equal(1, fixture.DailyReplay.PublishCount);
        }
    }

    [Fact]
    public async Task MissingHistoryAndProviderFailureLeavesBaselineUnavailable()
    {
        var fixture = new Fixture(enabled: true, seedCoverage: false);
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.EnsureAsync(fixture.Request, default).AsTask());
        Assert.Null(fixture.Service.BaselineValueDate);
        Assert.Equal(0, fixture.DailyReplay.PublishCount);
    }

    [Fact]
    public async Task SavedCheckpointIsRestoredBeforeAcquisitionEvenWithoutRawHistory()
    {
        var fixture = new Fixture(enabled: true, seedCoverage: false);
        fixture.DailyReplay.RestoredDate = fixture.Request.EndDate.AddDays(-1);
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.EnsureAsync(fixture.Request, default).AsTask());
        Assert.Equal(fixture.DailyReplay.RestoredDate, fixture.Service.BaselineValueDate);
        Assert.Equal(1, fixture.DailyReplay.RestoreCount);
        Assert.Equal(0, fixture.DailyReplay.PublishCount);
    }

    [Fact]
    public async Task FailedCheckpointReadFallsBackToStoredHistory()
    {
        var fixture = new Fixture(enabled: true, seedCoverage: true);
        fixture.DailyReplay.RestoreError = new IOException("checkpoint unavailable");
        var result = await fixture.Service.EnsureAsync(fixture.Request, default);
        Assert.Equal(HistoricalAnalyticsWarmupOutcome.ReplayedFromStorage, result.Outcome);
        Assert.Equal(fixture.Request.EndDate, fixture.Service.BaselineValueDate);
        Assert.Equal(1, fixture.DailyReplay.PublishCount);
    }

    [Fact]
    public async Task MatchingSavedCheckpointIsNotRebuiltFromAShorterHistoryWindow()
    {
        var fixture = new Fixture(enabled: true, seedCoverage: true);
        fixture.DailyReplay.RestoredDate = fixture.Request.EndDate;
        var result = await fixture.Service.EnsureAsync(fixture.Request, default);
        Assert.Equal(HistoricalAnalyticsWarmupOutcome.AlreadyCurrent, result.Outcome);
        Assert.Equal(0, fixture.DailyReplay.PublishCount);
        Assert.Equal(fixture.Request.EndDate, fixture.Service.BaselineValueDate);
    }

    [Fact]
    public async Task StaleTrailingHistoryAcquiresMissingDatesEvenWithTwoHundredSessions()
    {
        var calendar = new CmeFuturesMarketSessionCalendar();
        var store = new MemoryObservationStore();
        var end = new DateOnly(2024, 12, 31);
        var start = end.AddDays(-364);
        var tradingDates = Enumerable.Range(0, 365)
            .Select(offset => start.AddDays(offset))
            .Where(calendar.IsTradingDate)
            .ToArray();
        long sequence = 1;
        foreach (var date in tradingDates.Take(tradingDates.Length - 5))
            store.Raw.Add(Session(calendar, date, sequence++));
        var api = new FillingHistoricalApi(calendar);
        var loader = new HistoricalDataLoader(
            api,
            new MemoryDataLoaderStore(),
            store,
            new NullHistoricalReplayPublisher(),
            calendar,
            TimeProvider.System);
        var replay = new RecordingDailyReplayPublisher();
        var service = new HistoricalAnalyticsWarmupService(
            new HistoricalAnalyticsWarmupOptions
            {
                Enabled = true
            },
            loader,
            store,
            replay,
            calendar,
            TimeProvider.System);
        var request = new MarketDataHistoricalRequest
        {
            DataLoadAttemptId = Guid.NewGuid(),
            Series = [new() { SeriesIdentity = Es, Schema = HistoricalDataSchema.OhlcvDaily }],
            StartDate = start,
            EndDate = end,
            MaximumCostUsd = 10,
            MaximumBytes = 1_073_741_824,
            NormalizationVersion = "historical-daily-v1",
            RequestedBy = "test",
            AnalyticsTargetContractId = "ES-ACTIVE"
        };

        var result = await service.EnsureAsync(request, CancellationToken.None);

        Assert.Equal(HistoricalAnalyticsWarmupOutcome.AcquiredAndReplayed, result.Outcome);
        var acquisition = Assert.Single(api.Requests);
        Assert.Equal(tradingDates[^5], acquisition.StartDate);
        Assert.Equal(0, result.MissingSessionCount);
        Assert.Equal(end, acquisition.EndDate);
        Assert.True(result.ValidSessionCount >= 200);
        Assert.Equal(2, replay.PublishCount); // Stored baseline first, then refreshed history.
    }

    [Fact]
    public async Task ProductionReplaysQualifiedStoredHistoryWithoutProviderAccess()
    {
        var fixture = new Fixture(enabled: true, seedCoverage: true);

        var result = await fixture.Service.EnsureAsync(fixture.Request, CancellationToken.None);

        Assert.Equal(HistoricalAnalyticsWarmupOutcome.ReplayedFromStorage, result.Outcome);
        Assert.True(fixture.ObservationStore.RangeReads > 0);
        Assert.Equal(0, fixture.Api.AcquireCount);
        Assert.Equal(1, fixture.DailyReplay.PublishCount);
    }

    [Fact]
    public async Task CompleteStoredYearReplaysOnceAndRepeatedStartupIsAlreadyCurrent()
    {
        var fixture = new Fixture(enabled: true, seedCoverage: true);

        var first = await fixture.Service.EnsureAsync(fixture.Request, CancellationToken.None);
        var second = await fixture.Service.EnsureAsync(
            fixture.Request with { DataLoadAttemptId = Guid.NewGuid() }, CancellationToken.None);

        Assert.Equal(HistoricalAnalyticsWarmupOutcome.ReplayedFromStorage, first.Outcome);
        Assert.Equal(HistoricalAnalyticsWarmupOutcome.AlreadyCurrent, second.Outcome);
        Assert.True(first.ValidSessionCount >= 200);
        Assert.Equal(0, fixture.Api.AcquireCount);
        Assert.Equal(1, fixture.DailyReplay.PublishCount);
        Assert.Equal(first.ValidSessionCount, fixture.DailyReplay.LastObservations.Count);
        Assert.Equal("ES-ACTIVE", fixture.DailyReplay.LastTargetContractId);
    }

    [Fact]
    public async Task ConcurrentSameDayStartsReplayOnceWithoutProviderAcquisition()
    {
        var fixture = new Fixture(enabled: true, seedCoverage: true);

        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ =>
            fixture.Service.EnsureAsync(
                fixture.Request with { DataLoadAttemptId = Guid.NewGuid() },
                CancellationToken.None).AsTask()));

        Assert.Single(results, value => value.Outcome == HistoricalAnalyticsWarmupOutcome.ReplayedFromStorage);
        Assert.Equal(9, results.Count(value => value.Outcome == HistoricalAnalyticsWarmupOutcome.AlreadyCurrent));
        Assert.Equal(0, fixture.Api.AcquireCount);
        Assert.Equal(1, fixture.DailyReplay.PublishCount);
    }

    [Fact]
    public async Task OneTrailingUnpublishedSessionReplaysQualifiedHistoryWithoutProviderAcquisition()
    {
        var fixture = new Fixture(enabled: true, seedCoverage: true);
        var trailingDate = fixture.ObservationStore.Raw.Max(static value => value.ValueDate);
        fixture.ObservationStore.Raw.RemoveAll(value => value.ValueDate == trailingDate);

        var result = await fixture.Service.EnsureAsync(fixture.Request, CancellationToken.None);

        Assert.Equal(HistoricalAnalyticsWarmupOutcome.ReplayedFromStorage, result.Outcome);
        Assert.Equal(1, result.MissingSessionCount);
        Assert.True(result.ValidSessionCount >= 200);
        Assert.Equal(0, fixture.Api.AcquireCount);
        Assert.Equal(1, fixture.DailyReplay.PublishCount);
    }

    [Fact]
    public async Task Completed_session_repair_runs_before_baseline_publication_and_avoids_provider_acquisition()
    {
        var fixture = new Fixture(enabled: true, seedCoverage: true);
        var latest = fixture.ObservationStore.Raw.MaxBy(value => value.ValueDate)!;
        fixture.ObservationStore.Raw.Remove(latest);
        var repair = NSubstitute.Substitute.For<ICompletedDailyObservationRepair>();
        repair.RepairAsync(Es, "ES-ACTIVE", latest.ValueDate, NSubstitute.Arg.Any<CancellationToken>())
            .Returns(_ => { fixture.ObservationStore.Raw.Add(latest); return Task.CompletedTask; });
        var loader = new HistoricalDataLoader(fixture.Api, new MemoryDataLoaderStore(), fixture.ObservationStore,
            new NullHistoricalReplayPublisher(), fixture.Calendar, TimeProvider.System);
        using var service = new HistoricalAnalyticsWarmupService(new() { Enabled = true }, loader, fixture.ObservationStore,
            fixture.DailyReplay, fixture.Calendar, TimeProvider.System, completedDailyRepair: repair);

        var result = await service.EnsureAsync(fixture.Request, default);

        Assert.Equal(0, result.MissingSessionCount);
        Assert.Equal(latest.ValueDate, service.BaselineValueDate);
        Assert.Equal(latest.ValueDate, fixture.DailyReplay.LastObservations.Max(value => value.ValueDate));
        Assert.Equal(0, fixture.Api.AcquireCount);
    }

    [Fact]
    public async Task MoreThanTwoHundredValidSessionsDoNotAcquireIndividualGaps()
    {
        var calendar = new CmeFuturesMarketSessionCalendar();
        var store = new MemoryObservationStore();
        var end = new DateOnly(2024, 12, 31);
        var start = end.AddDays(-364);
        var tradingDates = Enumerable.Range(0, 365)
            .Select(offset => start.AddDays(offset))
            .Where(calendar.IsTradingDate)
            .ToArray();
        var missing = new[] { tradingDates[40], tradingDates[120] };
        long sequence = 1;
        foreach (var date in tradingDates.Except(missing))
            store.Raw.Add(Session(calendar, date, sequence++));
        var api = new FillingHistoricalApi(calendar);
        var loader = new HistoricalDataLoader(
            api,
            new MemoryDataLoaderStore(),
            store,
            new NullHistoricalReplayPublisher(),
            calendar,
            TimeProvider.System);
        var replay = new RecordingDailyReplayPublisher();
        var service = new HistoricalAnalyticsWarmupService(
            new HistoricalAnalyticsWarmupOptions
            {
                Enabled = true
            },
            loader,
            store,
            replay,
            calendar,
            TimeProvider.System);
        var request = new MarketDataHistoricalRequest
        {
            DataLoadAttemptId = Guid.NewGuid(),
            Series = [new() { SeriesIdentity = Es, Schema = HistoricalDataSchema.OhlcvOneMinute }],
            StartDate = start,
            EndDate = end,
            MaximumCostUsd = 10,
            MaximumBytes = 1_073_741_824,
            NormalizationVersion = "historical-daily-v1",
            RequestedBy = "test",
            AnalyticsTargetContractId = "ES-ACTIVE"
        };

        var result = await service.EnsureAsync(request, CancellationToken.None);

        Assert.Equal(HistoricalAnalyticsWarmupOutcome.ReplayedFromStorage, result.Outcome);
        Assert.Empty(api.Requests);
        Assert.Equal(tradingDates.Length - missing.Length, result.ValidSessionCount);
        Assert.Equal(1, replay.PublishCount);
    }

    [Fact]
    public async Task FewerThanTwoHundredValidSessionsAcquireFullOneYear()
    {
        var calendar = new CmeFuturesMarketSessionCalendar();
        var store = new MemoryObservationStore();
        var end = new DateOnly(2024, 12, 31);
        var start = end.AddDays(-364);
        var tradingDates = Enumerable.Range(0, 365)
            .Select(offset => start.AddDays(offset))
            .Where(calendar.IsTradingDate)
            .ToArray();
        long sequence = 1;
        foreach (var date in tradingDates.Take(199))
            store.Raw.Add(Session(calendar, date, sequence++));
        var api = new FillingHistoricalApi(calendar);
        var loader = new HistoricalDataLoader(
            api,
            new MemoryDataLoaderStore(),
            store,
            new NullHistoricalReplayPublisher(),
            calendar,
            TimeProvider.System);
        var replay = new RecordingDailyReplayPublisher();
        var service = new HistoricalAnalyticsWarmupService(
            new HistoricalAnalyticsWarmupOptions
            {
                Enabled = true
            },
            loader,
            store,
            replay,
            calendar,
            TimeProvider.System);
        var request = new MarketDataHistoricalRequest
        {
            DataLoadAttemptId = Guid.NewGuid(),
            Series = [new() { SeriesIdentity = Es, Schema = HistoricalDataSchema.OhlcvDaily }],
            StartDate = start,
            EndDate = end,
            MaximumCostUsd = 10,
            MaximumBytes = 1_073_741_824,
            NormalizationVersion = "historical-daily-v1",
            RequestedBy = "test",
            AnalyticsTargetContractId = "ES-ACTIVE"
        };

        var result = await service.EnsureAsync(request, CancellationToken.None);

        Assert.Equal(HistoricalAnalyticsWarmupOutcome.AcquiredAndReplayed, result.Outcome);
        var acquisition = Assert.Single(api.Requests);
        Assert.Equal(start, acquisition.StartDate);
        Assert.Equal(end, acquisition.EndDate);
        Assert.True(result.ValidSessionCount >= 200);
        Assert.Equal(1, replay.PublishCount);
    }

    [Theory]
    [InlineData(2026, 10, 28, 2026, 10, 28, 2026, 10, 27)]
    [InlineData(2024, 10, 28, 2024, 10, 27, 2024, 10, 25)]
    [InlineData(2024, 11, 4, 2024, 11, 4, 2024, 11, 1)]
    [InlineData(2024, 3, 11, 2024, 3, 11, 2024, 3, 8)]
    [InlineData(2024, 12, 31, 2024, 12, 31, 2024, 12, 30)]
    public async Task AcquisitionStopsAtPublishedSchemaBoundaryIncludingWeekendsAndDst(
        int y, int m, int d, int py, int pm, int pd, int ey, int em, int ed)
    {
        var calendar = new CmeFuturesMarketSessionCalendar();
        var store = new MemoryObservationStore();
        var target = new DateOnly(y, m, d);
        var expected = new DateOnly(ey, em, ed);
        var clock = new CompletedSessionClock(calendar.GetSession(target).EndUtc.AddHours(1));
        var api = new FillingHistoricalApi(calendar) { AvailableEnd = new DateTimeOffset(py, pm, pd, 0, 0, 0, TimeSpan.Zero) };
        var loader = new HistoricalDataLoader(api, new MemoryDataLoaderStore(), store,
            new NullHistoricalReplayPublisher(), calendar, clock);
        var replay = new RecordingDailyReplayPublisher();
        using var service = new HistoricalAnalyticsWarmupService(new() { Enabled = true }, loader, store, replay, calendar, clock);
        var request = new MarketDataHistoricalRequest {
            DataLoadAttemptId = Guid.NewGuid(), Series = [new() { SeriesIdentity = Es, Schema = HistoricalDataSchema.OhlcvDaily }],
            StartDate = target.AddYears(-1), EndDate = target, MaximumCostUsd = 10, MaximumBytes = 1_073_741_824,
            NormalizationVersion = "availability-test", RequestedBy = "test", AnalyticsTargetContractId = "ES-ACTIVE" };
        var result = await service.EnsureAsync(request, default);
        var actual = Assert.Single(api.Requests);
        Assert.Equal(expected, actual.EndDate);
        Assert.Equal(expected.AddDays(-364), actual.StartDate);
        Assert.True(calendar.GetSession(actual.EndDate).EndUtc <= api.AvailableEnd);
        Assert.True(result.ValidSessionCount >= 200);
        Assert.False(service.BaselineIsStale);
        Assert.Equal(target, request.EndDate);
        Assert.True(store.RangeReads >= 2);
        Assert.Equal(1, api.AvailabilityReads);
        // Same published range is immutable; retry cannot resubmit paid work.
        await service.EnsureAsync(request, default);
        Assert.Single(api.Requests);
        // Once publication advances, load only the missing completed session;
        // never reuse the immutable cache entry for the older bounded request.
        api.AvailableEnd = calendar.GetSession(target).EndUtc;
        await service.EnsureAsync(request, default);
        Assert.Equal(2, api.Requests.Count);
        Assert.Equal(target, api.Requests[1].StartDate);
        Assert.Equal(target, api.Requests[1].EndDate);
        Assert.Equal(target, service.BaselineValueDate);
    }

    [Fact]
    public void OptionsRequireOneYearAndExactlyEma200WarmupDepth()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new HistoricalAnalyticsWarmupOptions
        {
            Enabled = true,
            LookbackCalendarDays = 364
        }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new HistoricalAnalyticsWarmupOptions
        {
            Enabled = true,
            MinimumValidDailySessions = 199
        }.Validate());
        Assert.Equal(200, new HistoricalAnalyticsWarmupOptions
        {
            Enabled = true,
            MinimumValidDailySessions = 200
        }.Validate().MinimumValidDailySessions);
    }

    sealed class CompletedSessionClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    sealed class Fixture
    {
        internal Fixture(bool enabled, bool seedCoverage)
        {
            Calendar = new CmeFuturesMarketSessionCalendar();
            ObservationStore = new MemoryObservationStore();
            var end = new DateOnly(2024, 12, 31);
            var start = end.AddDays(-364);
            if (seedCoverage)
            {
                long sequence = 1;
                for (var date = start; date <= end; date = date.AddDays(1))
                    if (Calendar.IsTradingDate(date))
                        ObservationStore.Raw.Add(Session(Calendar, date, sequence++));
            }
            Api = new NeverAcquireApi();
            var loader = new HistoricalDataLoader(
                Api,
                new MemoryDataLoaderStore(),
                ObservationStore,
                new NullHistoricalReplayPublisher(),
                Calendar,
                TimeProvider.System);
            DailyReplay = new RecordingDailyReplayPublisher();
            Service = new HistoricalAnalyticsWarmupService(
                new HistoricalAnalyticsWarmupOptions
                {
                    Enabled = enabled
                },
                loader,
                ObservationStore,
                DailyReplay,
                Calendar,
                TimeProvider.System);
            Request = new MarketDataHistoricalRequest
            {
                DataLoadAttemptId = Guid.NewGuid(),
                Series = [new() { SeriesIdentity = Es, Schema = HistoricalDataSchema.OhlcvOneMinute }],
                StartDate = start,
                EndDate = end,
                MaximumCostUsd = 10,
                MaximumBytes = 1_073_741_824,
                NormalizationVersion = "historical-daily-v1",
                RequestedBy = "test",
                AnalyticsTargetContractId = "ES-ACTIVE"
            };
        }

        internal CmeFuturesMarketSessionCalendar Calendar { get; }
        internal MemoryObservationStore ObservationStore { get; }
        internal NeverAcquireApi Api { get; }
        internal RecordingDailyReplayPublisher DailyReplay { get; }
        internal HistoricalAnalyticsWarmupService Service { get; }
        internal MarketDataHistoricalRequest Request { get; }
    }

    static FuturesEodObservationReadModel Session(IMarketSessionCalendar calendar, DateOnly date, long sequence)
    {
        var bounds = calendar.GetSession(date);
        return new()
        {
            MarketSeriesIdentity = Es,
            ContractId = "ESZ24",
            ValueDate = date,
            SessionStartUtc = bounds.StartUtc,
            SessionEndUtc = bounds.EndUtc,
            Open = 5000,
            High = 5010,
            Low = 4990,
            Close = 5005,
            Volume = 100,
            TradeCount = 10,
            PriceVolumeSum = 500_500,
            ObservationId = FuturesTradeSessionBarId.Create(Es, TimeFrameType.Daily, bounds.EndUtc, sequence),
            FirstSourceSequence = sequence,
            LastSourceSequence = sequence,
            FirstMarketEventUtc = bounds.StartUtc,
            LastMarketEventUtc = bounds.EndUtc.AddTicks(-1),
            IsComplete = true,
            IsValid = true
        };
    }

    sealed class MemoryObservationStore : IHistoricalObservationStore
    {
        internal List<FuturesEodObservationReadModel> Raw { get; } = [];
        internal int RangeReads { get; private set; }
        public ValueTask<bool> TryWriteObservationAsync(FuturesTradeSessionBarReadModel observation, CancellationToken token)
            => ValueTask.FromResult(true);
        public ValueTask<bool> TryWriteRawEodAsync(FuturesEodObservationReadModel observation, CancellationToken token)
        {
            Raw.Add(observation);
            return ValueTask.FromResult(true);
        }
        public ValueTask<FuturesEodObservationReadModel?> GetRawEodAsync(MarketSeriesIdentity series, DateOnly date, CancellationToken token)
            => ValueTask.FromResult(Raw.FirstOrDefault(value => value.MarketSeriesIdentity == series && value.ValueDate == date));
        public ValueTask<IReadOnlyList<FuturesEodObservationReadModel>> GetRawEodRangeAsync(
            MarketSeriesIdentity series, DateOnly start, DateOnly end, CancellationToken token)
        {
            RangeReads++;
            return ValueTask.FromResult<IReadOnlyList<FuturesEodObservationReadModel>>(
                Raw.Where(value => value.MarketSeriesIdentity == series && value.ValueDate >= start && value.ValueDate <= end).ToArray());
        }
    }

    sealed class RecordingDailyReplayPublisher : IHistoricalDailyReplayPublisher
    {
        internal DateOnly? RestoredDate { get; set; }
        internal Exception? RestoreError { get; set; }
        internal int RestoreCount { get; private set; }
        public ValueTask<DateOnly?> RestoreAsync(MarketSeriesIdentity series, DateOnly targetValueDate,
            string targetContractId, DateOnly lastCompletedDate, CancellationToken token)
        {
            RestoreCount++;
            if (RestoreError is not null) throw RestoreError;
            return ValueTask.FromResult(RestoredDate);
        }
        internal int PublishCount { get; private set; }
        internal IReadOnlyList<FuturesEodObservationReadModel> LastObservations { get; private set; } = [];
        internal string LastTargetContractId { get; private set; } = string.Empty;
        public ValueTask PublishAsync(
            IReadOnlyList<FuturesEodObservationReadModel> observations,
            DateOnly targetValueDate,
            string targetContractId,
            CancellationToken token)
        {
            PublishCount++;
            LastObservations = observations;
            LastTargetContractId = targetContractId;
            return ValueTask.CompletedTask;
        }
    }

    sealed class NeverAcquireApi : IMarketDataHistoricalApi
    {
        internal int AcquireCount { get; private set; }
        public ValueTask<MarketDataHistoricalEstimate> EstimateAsync(MarketDataHistoricalRequest request, CancellationToken token)
            => throw new InvalidOperationException("Provider access was not expected.");
        public ValueTask<MarketDataHistoricalManifest> AcquireAsync(
            MarketDataHistoricalRequest request, HistoricalAcquisitionCheckpoint checkpoint,
            IHistoricalObservationSink sink, CancellationToken token)
        {
            AcquireCount++;
            throw new InvalidOperationException("Provider access was not expected.");
        }
    }

    sealed class FillingHistoricalApi(IMarketSessionCalendar calendar) : IMarketDataHistoricalApi
    {
        internal DateTimeOffset? AvailableEnd { get; set; }
        internal int AvailabilityReads { get; private set; }
        public ValueTask<DateTimeOffset?> GetAvailableEndAsync(MarketDataHistoricalRequest request, CancellationToken token)
        { AvailabilityReads++; token.ThrowIfCancellationRequested(); return ValueTask.FromResult(AvailableEnd); }
        internal List<MarketDataHistoricalRequest> Requests { get; } = [];

        public ValueTask<MarketDataHistoricalEstimate> EstimateAsync(
            MarketDataHistoricalRequest request,
            CancellationToken token) => ValueTask.FromResult(new MarketDataHistoricalEstimate(
                request.DataLoadAttemptId,
                0,
                1_000,
                1,
                $"{request.Series[0].SeriesIdentity.Format()}|{request.StartDate:O}|{request.EndDate:O}",
                DateTimeOffset.UtcNow));

        public async ValueTask<MarketDataHistoricalManifest> AcquireAsync(
            MarketDataHistoricalRequest request,
            HistoricalAcquisitionCheckpoint checkpoint,
            IHistoricalObservationSink sink,
            CancellationToken token)
        {
            Requests.Add(request);
            long ordinal = 1;
            foreach (var series in request.Series)
                for (var date = request.StartDate; date <= request.EndDate; date = date.AddDays(1))
                {
                    if (!calendar.IsTradingDate(date))
                        continue;
                    var bounds = calendar.GetSession(date);
                    var observation = new FuturesTradeSessionBarReadModel
                    {
                        MarketSeriesIdentity = series.SeriesIdentity,
                        ObservationId = FuturesTradeSessionBarId.Create(
                            series.SeriesIdentity,
                            TimeFrameType.OneMinute,
                            bounds.StartUtc.AddMinutes(1),
                            ordinal),
                        ContractId = "ESZ24",
                        ValueDate = date,
                        TimeFrame = TimeFrameType.OneMinute,
                        IntervalStartUtc = bounds.StartUtc,
                        IntervalEndUtc = bounds.StartUtc.AddMinutes(1),
                        Open = 5000,
                        High = 5010,
                        Low = 4990,
                        Close = 5005,
                        Volume = 100,
                        TradeCount = 10,
                        PriceVolumeSum = 500_500,
                        FirstSourceSequence = ordinal,
                        LastSourceSequence = ordinal,
                        FirstMarketEventUtc = bounds.StartUtc,
                        LastMarketEventUtc = bounds.StartUtc.AddMinutes(1).AddTicks(-1),
                        CalculatedAtUtc = bounds.EndUtc,
                        CalculationVersion = "historical-daily-v1",
                        IsComplete = true,
                        IsValid = true,
                        CalculationMethod = MarketSignalCalculationMethod.NormalizedHistoricalAggregate
                    };
                    await sink.AcceptAsync(new NormalizedHistoricalBatch(
                        request.DataLoadAttemptId,
                        "fixture",
                        ordinal,
                        ordinal.ToString(),
                        [observation],
                        [],
                        $"{ordinal:X64}",
                        true), token);
                    ordinal++;
                }
            return new MarketDataHistoricalManifest
            {
                ManifestId = Guid.NewGuid(),
                DataLoadAttemptId = request.DataLoadAttemptId,
                ProviderJobId = "fixture",
                RequestSha256 = $"{request.Series[0].SeriesIdentity.Format()}|{request.StartDate:O}|{request.EndDate:O}",
                NormalizedSha256 = "fixture",
                ObservationCount = ordinal - 1,
                FirstValueDate = request.StartDate,
                LastValueDate = request.EndDate,
                CompletedAtUtc = DateTimeOffset.UtcNow
            };
        }
    }

    sealed class MemoryDataLoaderStore : IHistoricalDataLoaderStore
    {
        public ValueTask<HistoricalDataLoaderState?> GetAsync(Guid id, CancellationToken token) => ValueTask.FromResult<HistoricalDataLoaderState?>(null);
        public ValueTask<HistoricalDataLoaderState?> GetCompletedByRequestHashAsync(string hash, CancellationToken token) => ValueTask.FromResult<HistoricalDataLoaderState?>(null);
        public ValueTask SaveAsync(HistoricalDataLoaderState state, CancellationToken token) => ValueTask.CompletedTask;
    }
}
