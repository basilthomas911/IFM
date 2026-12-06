using NSubstitute;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Shared.MarketData.Contracts.Historical;
using Xunit;

namespace TomasAI.IFM.Application.MarketData.Rust.Host.Tests;

public sealed partial class NativeIndicatorSeedTests
{
    // Exercise the real seed orchestration, calendar, normalization, validation,
    // retained cache and retry. Only the provider and database transports are fake.
    [Theory]
    [InlineData(2026, 12, 1)] // The reported regular-session 17:00 publication race.
    [InlineData(2026, 11, 27)] // Planned early close.
    [InlineData(2026, 3, 9)] // First session after daylight saving time changes.
    public async Task Daily_publication_lag_preserves_baseline_then_retries_full_session_and_restores_after_restart(int year, int month, int day)
    {
        var calendar = new CmeFuturesMarketSessionCalendar();
        var date = new DateOnly(year, month, day);
        var requiredEnd = calendar.GetIndicatorSession(date).EndUtc;
        var now = requiredEnd.AddSeconds(27);
        var (database, saved) = Cache();
        var seed = Provider(0m);
        seed.OpenRangeAsync(Arg.Any<HistoricalProviderRequest>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(call => new Reader(Minutes(call.Arg<HistoricalProviderRequest>())));
        var baseline = await Create(seed, database, now: requiredEnd.AddMinutes(-1)).ReadAsync(Contract, TimeFrameType.Daily, default);
        Assert.Equal(48, baseline.Length);
        var original = saved.ToDictionary();
        database.MarketDataDb.ClearReceivedCalls();

        var provider = Substitute.For<IMarketDataHistoricalProvider, IHistoricalProviderAvailability>();
        var availability = (IHistoricalProviderAvailability)provider;
        var availableEnd = requiredEnd.AddMinutes(-10);
        availability.GetAvailableEndAsync(Arg.Any<HistoricalProviderRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ => ValueTask.FromResult(availableEnd));
        provider.EstimateAsync(Arg.Any<HistoricalProviderRequest>(), Arg.Any<CancellationToken>())
            .Returns(new HistoricalProviderEstimate(0m, 1000, 100, now));
        provider.OpenRangeAsync(Arg.Any<HistoricalProviderRequest>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(call => new Reader(Minutes(call.Arg<HistoricalProviderRequest>())));
        var owner = Create(provider, database, now: now);

        // Both initial attempt and minute retry must wait, without estimating,
        // downloading or qualifying a clipped session as a completed daily bar.
        Assert.Empty(await owner.ReadAsync(Contract, TimeFrameType.Daily, default));
        Assert.Empty(await owner.ReadAsync(Contract, TimeFrameType.Daily, default));
        Assert.Equal(original.OrderBy(x => x.Key.End), saved.OrderBy(x => x.Key.End));
        Assert.DoesNotContain(provider.ReceivedCalls(), c => c.GetMethodInfo().Name != nameof(IHistoricalProviderAvailability.GetAvailableEndAsync));
        Assert.DoesNotContain(database.MarketDataDb.ReceivedCalls(), c => c.GetMethodInfo().Name == "StoreQualifiedIndicatorSeedBarsAsync");
        await availability.Received(2).GetAvailableEndAsync(Arg.Is<HistoricalProviderRequest>(r =>
            r.Dataset == "GLBX.MDP3" && r.Schema == HistoricalDataSchema.OhlcvOneMinute && r.EndUtc == requiredEnd), Arg.Any<CancellationToken>());

        // The exclusive published end equal to the session end is sufficient.
        availableEnd = requiredEnd;
        var complete = await owner.ReadAsync(Contract, TimeFrameType.Daily, default);
        Assert.Equal(48, complete.Length);
        Assert.Equal(baseline.Skip(1), complete.Take(47));
        Assert.Equal(date, complete[^1].ValueDate);
        Assert.Equal(requiredEnd, complete[^1].IntervalEndUtc);
        Assert.All(complete, bar => Assert.Empty(new FuturesTradeSessionBarReadModelValidationRules().Execute(bar)));
        var request = Assert.Single(provider.ReceivedCalls(), c => c.GetMethodInfo().Name == "OpenRangeAsync").GetArguments()[0] as HistoricalProviderRequest;
        Assert.NotNull(request);
        Assert.Equal(calendar.GetIndicatorSession(date).StartUtc, request.StartUtc);
        Assert.Equal(requiredEnd, request.EndUtc);
        Assert.Equal(49, saved.Count);
        Assert.All(original, pair => Assert.Equal(pair.Value, saved[pair.Key]));

        var restartedProvider = Substitute.For<IMarketDataHistoricalProvider, IHistoricalProviderAvailability>();
        Assert.Equal(complete, await Create(restartedProvider, database, now: now).ReadAsync(Contract, TimeFrameType.Daily, default));
        Assert.Empty(restartedProvider.ReceivedCalls());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Daily_availability_transport_failure_or_cancellation_is_not_silently_treated_as_publication_lag(bool cancel)
    {
        var (database, saved) = Cache();
        var provider = Substitute.For<IMarketDataHistoricalProvider, IHistoricalProviderAvailability>();
        using var cancellation = new CancellationTokenSource();
        ((IHistoricalProviderAvailability)provider).GetAvailableEndAsync(Arg.Any<HistoricalProviderRequest>(), Arg.Any<CancellationToken>())
            .Returns<DateTimeOffset>(call =>
            {
                if (cancel) { cancellation.Cancel(); call.Arg<CancellationToken>().ThrowIfCancellationRequested(); }
                throw new IOException("metadata unavailable");
            });
        var read = Create(provider, database).ReadAsync(Contract, TimeFrameType.Daily, cancellation.Token);
        if (cancel) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
        else await Assert.ThrowsAsync<IOException>(() => read);
        Assert.Empty(saved);
        Assert.DoesNotContain(provider.ReceivedCalls(), c => c.GetMethodInfo().Name != nameof(IHistoricalProviderAvailability.GetAvailableEndAsync));
    }

    [Fact]
    public async Task Daily_publication_readiness_does_not_bypass_zero_dollar_acquisition_ceiling()
    {
        var provider = Substitute.For<IMarketDataHistoricalProvider, IHistoricalProviderAvailability>();
        ((IHistoricalProviderAvailability)provider).GetAvailableEndAsync(Arg.Any<HistoricalProviderRequest>(), Arg.Any<CancellationToken>())
            .Returns(Now);
        provider.EstimateAsync(Arg.Any<HistoricalProviderRequest>(), Arg.Any<CancellationToken>())
            .Returns(new HistoricalProviderEstimate(.01m, 1000, 100, Now));
        var (database, saved) = Cache();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Create(provider, database).ReadAsync(Contract, TimeFrameType.Daily, default));
        Assert.Empty(saved);
        Assert.DoesNotContain(provider.ReceivedCalls(), c => c.GetMethodInfo().Name == "OpenRangeAsync");
    }
}
