using System.Collections.Concurrent;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.MarketData.Initialization;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Readiness;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Historical;
using TomasAI.IFM.Application.MarketData.MarketOutlook;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Domain.MarketData.Feed.Shared;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using Xunit;

namespace TomasAI.IFM.LivePipeline.IntegrationTests;

public sealed partial class ClosedDailyInitializationTests
{
    static async Task VerifyPendingHostedServiceAsync(StoredSessionIndicatorWarmup indicators, IMarketDataApi market,
        IMarketSessionCalendar calendar, TimeProvider clock, DateOnly date, Action publishCoverage, Action assertNoIndicatorCommands)
    {
        var options = new HistoricalAnalyticsWarmupOptions { Enabled = true };
        var series = MarketSeriesIdentity.ForFuturesSeries(new("ES", "calendar-front", "unadjusted", 1));
        var store = Substitute.For<IHistoricalObservationStore>();
        var observations = Enumerable.Range(0, 365).Select(i => date.AddDays(i - 364)).Where(calendar.IsTradingDate)
            .Select((d, i) =>
            {
                var session = calendar.GetSession(d);
                return new FuturesEodObservationReadModel
                {
                    MarketSeriesIdentity = series, ContractId = "ES20261218", ValueDate = d,
                    SessionStartUtc = session.StartUtc, SessionEndUtc = session.EndUtc,
                    Open = 100, High = 102, Low = 99, Close = 101, Volume = 100,
                    TradeCount = 10, PriceVolumeSum = 10100,
                    ObservationId = FuturesTradeSessionBarId.Create(series, TimeFrameType.Daily, session.EndUtc, i + 1),
                    FirstSourceSequence = i + 1, LastSourceSequence = i + 1,
                    FirstMarketEventUtc = session.StartUtc, LastMarketEventUtc = session.EndUtc.AddTicks(-1),
                    IsComplete = true, IsValid = true
                };
            }).ToArray();
        store.GetRawEodRangeAsync(series, Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(observations);
        var replay = Substitute.For<IHistoricalDailyReplayPublisher>();
        replay.RestoreAsync(series, Arg.Any<DateOnly>(), "ES20261218", date, Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<DateOnly?>(date));
        using var historical = new HistoricalAnalyticsWarmupService(options, new HistoricalDataLoader(market), store, replay, calendar, clock);
        var lifetime = Substitute.For<IHostApplicationLifetime>();
        lifetime.ApplicationStarted.Returns(new CancellationToken(true));
        var readiness = Substitute.For<IApplicationBootstrapReadiness>();
        readiness.IsHealthyAsync(Arg.Any<CancellationToken>()).Returns(true);
        var authority = Substitute.For<IFuturesMarketSessionAuthority>();
        authority.Current.Returns(new MarketSessionReadModel { OperationalValueDate = date });
        market.PrepareSessionAsync(date, Arg.Any<CancellationToken>()).Returns([
            new FuturesContractV3ReadModel { ContractId = "ES20261218", Symbol = "ES", LastTradeDate = new(2026,12,18) }
        ]);
        var outlook = Substitute.For<IMarketOutlookOperations>();
        outlook.WaitForIdleAsync(Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>()).Returns(true);
        var producer = Substitute.For<IJSActorProducer>();
        producer.IsRunning.Returns(true);
        var events = new ConcurrentQueue<DailyAnalyticsInitializationStatusEvent>();
        producer.SendAsync<DailyAnalyticsInitializationStatusEvent,MarketDataFeedId>(Arg.Any<TomasAI.IFM.Shared.EventModelActor.ActorSubject>(),
                Arg.Any<DailyAnalyticsInitializationStatusEvent>(), Arg.Any<CancellationToken>())
            .Returns(call => { events.Enqueue(call.Arg<DailyAnalyticsInitializationStatusEvent>()); return ValueTask.CompletedTask; });
        var timer = new LivePipelineIntegrationTests.ManualTime();
        timer.Advance(clock.GetUtcNow() - timer.GetUtcNow());
        using var service = new HistoricalDailyAnalyticsInitializationService(lifetime, readiness, authority, market, options, historical,
            outlook, timer, NullLogger<HistoricalDailyAnalyticsInitializationService>.Instance, producer, calendar, indicators);
        await service.StartAsync(default);
        try
        {
            await UntilAsync(() => events.Count >= 1 && timer.TimerCount >= 1);
            var pending = Assert.Single(events);
            Assert.False(pending.RefreshFailed);
            Assert.Equal(0, pending.ErrorCode);
            Assert.Equal(date, pending.BaselineValueDate);
            Assert.Contains("waiting for historical data", pending.ErrorMessage);
            Assert.DoesNotContain("completed.", pending.ErrorMessage);
            assertNoIndicatorCommands();

            publishCoverage();
            timer.Advance(TimeSpan.FromMinutes(1));
            await UntilAsync(() => events.Any(e => e.ErrorMessage.Contains("Historical initialization completed.")));
            var completed = events.Last();
            Assert.NotEqual(pending.Id, completed.Id);
            Assert.False(completed.RefreshFailed);
            Assert.Equal(0, completed.ErrorCode);
            Assert.Equal(date, completed.BaselineValueDate);
            Assert.False(completed.BaselineIsStale);
            Assert.DoesNotContain("waiting", completed.ErrorMessage);
            Assert.DoesNotContain(market.ReceivedCalls(), c => c.GetMethodInfo().Name is "AcquireHistoricalAsync" or "EstimateHistoricalAsync");
        }
        finally { await service.StopAsync(default); }
    }

    static async Task UntilAsync(Func<bool> ready)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!ready()) await Task.Delay(10, timeout.Token);
    }
}
