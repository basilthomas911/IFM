using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.HostedServices;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.MarketData.Historical;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesEmaSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RegimeDiscovery.Options;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RegimeDiscovery.Model;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using Xunit;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.LivePipeline.IntegrationTests;

public sealed class EmaRegimeWarmupTests
{
    [Fact]
    public async Task Weekend_startup_restores_each_horizon_from_catalog_and_durable_ema_without_live_attachment()
    {
        var now = new DateTimeOffset(2026,11,28,17,0,0,TimeSpan.Zero);
        var calendar = new CmeFuturesMarketSessionCalendar();
        var market = Substitute.For<IMarketDataApi>();
        var db = Substitute.For<IDbContextFactory>();
        var actors = Substitute.For<IActorService>();
        const string contract = "ES20991218";
        market.PrepareSessionAsync(calendar.GetValueDate(now), Arg.Any<CancellationToken>()).Returns([
            new TomasAI.IFM.Domain.MarketData.Shared.ViewModels.FuturesContractV3ReadModel {
                ContractId=contract,Symbol="ES",LastTradeDate=new(2099,12,18) }]);
        foreach (var horizon in new[]{TimeFrameType.Daily,TimeFrameType.Weekly,TimeFrameType.Monthly})
        {
            var frame=EmaStackRegimePolicy.Frame(horizon);
            var window=RsiHistoricalSeedWindowModel.Create(frame,1,now,calendar)[0];
            db.MarketDataDb.GetLatestFuturesEmaSignalForTimeFrameAsync(StoredSessionIndicatorWarmup.LiveIndicatorSeries(contract),
                calendar.GetValueDate(now),frame,Arg.Any<CancellationToken>()).Returns(new FuturesEmaSignalReadModel {
                    Ema20=100,Ema50=99,Ema200=98,IsWarm=true,Metadata=new(){ContractId=contract,IsValid=true,
                        SignalKey=new(StoredSessionIndicatorWarmup.LiveIndicatorSeries(contract),MarketAnalyticsSignalKind.Ema,frame,"ema"),
                        MarketDataAsOfUtc=window.EndUtc.AddSeconds(-1)}});
        }
        using var service=new EmaRegimeWarmupService(db,market,actors,calendar,new Clock(now),
            new RegimeDiscoveryExecutionOptions{CalculationPolicy=EmaStackRegimePolicy.Version},NullLogger<EmaRegimeWarmupService>.Instance, new TomasAI.IFM.Application.Api.Server.Core.Startup.Actors.ActorRuntimeStartupSignal());
        foreach(var horizon in new[]{TimeFrameType.Daily,TimeFrameType.Weekly,TimeFrameType.Monthly})
            Assert.True(await service.WarmHorizonAsync(horizon,default));
        Assert.Empty(actors.ReceivedCalls());
        Assert.DoesNotContain(market.ReceivedCalls(),call=>call.GetMethodInfo().Name.StartsWith("Read",StringComparison.Ordinal));
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Stale_warm_checkpoint_uses_recent_suffix_without_reinitializing_ema200_and_rejects_uncovered_gaps(bool gap)
    {
        const string contract="ES-SUFFIX";
        var now=new DateTimeOffset(2026,11,19,16,31,0,TimeSpan.Zero);
        var calendar=new CmeFuturesMarketSessionCalendar(); var series=MarketSeriesIdentity.ForContract(contract);
        var windows=RsiHistoricalSeedWindowModel.Create(TimeFrameType.Daily,48,now,calendar);
        var bars=windows.Select(w=>new FuturesTradeSessionBarReadModel{ContractId=contract,TimeFrame=TimeFrameType.Daily,
            MarketSeriesIdentity=series,ValueDate=w.ValueDate,IntervalStartUtc=w.StartUtc,IntervalEndUtc=w.EndUtc,
            FirstMarketEventUtc=w.StartUtc,LastMarketEventUtc=w.EndUtc.AddMinutes(-1),Open=100,High=101,Low=99,Close=100,IsComplete=true,IsValid=true}).ToArray();
        var signal=new FuturesEmaSignalReadModel{Ema20=100,Ema50=99,Ema200=98,IsWarm=true,Metadata=new(){IsValid=true,
            ContractId=contract,SignalKey=new(series,MarketAnalyticsSignalKind.Ema,TimeFrameType.Daily,"ema"),
            MarketDataAsOfUtc=gap?now.AddYears(-2):bars[20].LastMarketEventUtc}};
        var db=Substitute.For<IDbContextFactory>(); var market=Substitute.For<IMarketDataApi>(); var actors=Substitute.For<IActorService>();
        db.MarketDataDb.GetLatestFuturesEmaSignalForTimeFrameAsync(series,calendar.GetValueDate(now),TimeFrameType.Daily,Arg.Any<CancellationToken>())
            .Returns(_=>signal);
        market.ReadIndicatorSeedBarsAsync(contract,TimeFrameType.Daily,Arg.Any<CancellationToken>()).Returns(bars);
        market.ReadEmaSeedBarsAsync(contract,TimeFrameType.Daily,300,Arg.Any<CancellationToken>()).Returns(Array.Empty<FuturesTradeSessionBarReadModel>());
        actors.RequestAsync<SeedFuturesEmaSignalsCommand,FuturesTradeSessionBarEntityId>(Arg.Any<SeedFuturesEmaSignalsCommand>(),Arg.Any<CancellationToken>())
            .Returns(call=>{
                Assert.False(call.Arg<SeedFuturesEmaSignalsCommand>().InitializeEma200);
                Assert.Equal(48,call.Arg<SeedFuturesEmaSignalsCommand>().Observations.Length);
                signal=signal with{Metadata=signal.Metadata with{MarketDataAsOfUtc=bars[^1].LastMarketEventUtc}};
                return new ServiceOk<Guid>(Guid.NewGuid());
            });
        using var service=new EmaRegimeWarmupService(db,market,actors,calendar,new Clock(now),
            new RegimeDiscoveryExecutionOptions{CalculationPolicy=EmaStackRegimePolicy.Version},NullLogger<EmaRegimeWarmupService>.Instance, new TomasAI.IFM.Application.Api.Server.Core.Startup.Actors.ActorRuntimeStartupSignal());
        Assert.Equal(!gap,await service.RestoreOrSeedAsync(contract,TimeFrameType.Monthly,default));
        if(gap){
            await market.Received(1).ReadEmaSeedBarsAsync(contract,TimeFrameType.Daily,300,Arg.Any<CancellationToken>());
            Assert.Empty(actors.ReceivedCalls());
        }else await market.DidNotReceive().ReadEmaSeedBarsAsync(contract,TimeFrameType.Daily,Arg.Any<int>(),Arg.Any<CancellationToken>());
    }
    [Fact]
    public async Task Blocked_weekly_download_does_not_delay_daily_or_monthly_restore_and_restart_reuses_storage()
    {
        var now = new DateTimeOffset(2026, 11, 19, 16, 31, 0, TimeSpan.Zero);
        var clock = new Clock(now);
        var calendar = new CmeFuturesMarketSessionCalendar();
        var db = Substitute.For<IDbContextFactory>();
        var market = Substitute.For<IMarketDataApi>();
        var actors = Substitute.For<IActorService>();
        var contract = "ES-INDEPENDENT-" + Guid.NewGuid().ToString("N");
        var series = MarketSeriesIdentity.ForContract(contract);
        foreach (var frame in new[] { TimeFrameType.FiveMinutes, TimeFrameType.Daily })
        {
            var window = RsiHistoricalSeedWindowModel.Create(frame, 1, now, calendar)[0];
            db.MarketDataDb.GetLatestFuturesEmaSignalForTimeFrameAsync(series, calendar.GetValueDate(now), frame, Arg.Any<CancellationToken>())
                .Returns(new FuturesEmaSignalReadModel { Ema20 = 30, Ema50 = 20, Ema200 = 10, IsWarm = true,
                    Metadata = new() { ContractId = contract, SignalKey = new(series, MarketAnalyticsSignalKind.Ema, frame, "ema"),
                        MarketDataAsOfUtc = window.EndUtc.AddSeconds(-1), IsValid = true } });
        }
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = new TaskCompletionSource<FuturesTradeSessionBarReadModel[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        market.ReadEmaSeedBarsAsync(contract, TimeFrameType.FourHours, 300, Arg.Any<CancellationToken>()).Returns(call =>
        { entered.TrySetResult(); return pending.Task.WaitAsync(call.Arg<CancellationToken>()); });
        EmaRegimeWarmupService Create() => new(db, market, actors, calendar, clock,
            new RegimeDiscoveryExecutionOptions { CalculationPolicy = EmaStackRegimePolicy.Version }, NullLogger<EmaRegimeWarmupService>.Instance, new TomasAI.IFM.Application.Api.Server.Core.Startup.Actors.ActorRuntimeStartupSignal());
        using var stop = new CancellationTokenSource();
        using var worker = Create();
        var weekly = worker.RestoreOrSeedAsync(contract, TimeFrameType.Weekly, stop.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(await worker.RestoreOrSeedAsync(contract, TimeFrameType.Daily, default).WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.True(await worker.RestoreOrSeedAsync(contract, TimeFrameType.Monthly, default).WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.False(weekly.IsCompleted);
        using var restarted = Create();
        Assert.True(await restarted.RestoreOrSeedAsync(contract, TimeFrameType.Daily, default));
        Assert.True(await restarted.RestoreOrSeedAsync(contract, TimeFrameType.Monthly, default));
        await market.DidNotReceive().ReadEmaSeedBarsAsync(contract, TimeFrameType.FiveMinutes, Arg.Any<int>(), Arg.Any<CancellationToken>());
        await market.DidNotReceive().ReadEmaSeedBarsAsync(contract, TimeFrameType.Daily, Arg.Any<int>(), Arg.Any<CancellationToken>());
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => weekly);
    }
    sealed class Clock(DateTimeOffset now) : TimeProvider { public override DateTimeOffset GetUtcNow() => now; }
}
