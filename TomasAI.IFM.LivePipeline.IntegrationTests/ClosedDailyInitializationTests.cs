using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.MarketData.Historical;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Framework.MarketData.DataBento;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using Xunit;

namespace TomasAI.IFM.LivePipeline.IntegrationTests;

public sealed partial class ClosedDailyInitializationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Weekend_initialization_seeds_the_completed_daily_oscillators_without_a_live_tick_or_rebuilding_daily_bands(bool publicationLag)
    {
        const string contract="ES20261218";
        var now=new DateTimeOffset(2026,11,28,12,0,0,TimeSpan.Zero); var date=new DateOnly(2026,11,27);
        var calendar=new CmeFuturesMarketSessionCalendar(); var clock=new Clock(now);
        var series=StoredSessionIndicatorWarmup.LiveIndicatorSeries(contract);
        var bars=RsiHistoricalSeedWindowModel.Create(TimeFrameType.Daily,48,now,calendar).Select((w,i)=>new FuturesTradeSessionBarReadModel{
            ContractId=contract,TimeFrame=TimeFrameType.Daily,MarketSeriesIdentity=MarketSeriesIdentity.ForContract(contract),ValueDate=w.ValueDate,
            IntervalStartUtc=w.StartUtc,IntervalEndUtc=w.EndUtc,ObservationId=FuturesTradeSessionBarId.Create(MarketSeriesIdentity.ForContract(contract),TimeFrameType.Daily,w.EndUtc,i+1),
            FirstSourceSequence=i+1,LastSourceSequence=i+1,SchemaVersion=1,
            Open=100,High=102,Low=99,Close=101,Volume=100,FirstMarketEventUtc=w.StartUtc,LastMarketEventUtc=w.EndUtc.AddMinutes(-1),
            CalculatedAtUtc=now,IsComplete=true,IsValid=true,CalculationMethod=MarketSignalCalculationMethod.NormalizedHistoricalAggregate,
            CalculationVersion="databento-historical-minute-seed-v1"}).ToArray();
        Assert.All(bars,b=>Assert.Empty(new FuturesTradeSessionBarReadModelValidationRules().Execute(b)));
        var db=Substitute.For<IDbContextFactory>(); var market=Substitute.For<IMarketDataApi>(); var actors=Substitute.For<IActorService>();
        var coverageReady = !publicationLag;
        db.MarketDataDb.GetQualifiedIndicatorSeedBarsAsync(contract,TimeFrameType.Daily,Arg.Any<DateOnly>(),Arg.Any<DateTimeOffset[]>(),Arg.Any<string>(),Arg.Any<CancellationToken>())
            .Returns(call=>Task.FromResult<IReadOnlyList<FuturesTradeSessionBarReadModel>>(coverageReady ? bars.Where(b=>b.ValueDate==call.Arg<DateOnly>()).ToArray() : []));
        market.ReadIndicatorSeedBarsAsync(contract,TimeFrameType.Daily,Arg.Any<CancellationToken>()).Returns([]);
        var metadata=new MarketAnalyticsSignalMetadata{ContractId=contract,ValueDate=date,MarketDataAsOfUtc=bars[^1].LastMarketEventUtc,IsValid=true,
            SignalKey=new(series,MarketAnalyticsSignalKind.BollingerBand,TimeFrameType.Daily,"test")};
        db.MarketDataDb.GetLastFuturesAtrSignalAsync(contract,date,TimeFrameType.Daily,14,Arg.Any<CancellationToken>())
            .Returns(new TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels.FuturesAtrSignalReadModel{Metadata=metadata,IsWarm=true,AtrRatio=1});
        db.MarketDataDb.GetLatestFuturesBollingerBandSignalForTimeFrameAsync(series,date,TimeFrameType.Daily,Arg.Any<CancellationToken>())
            .Returns(new TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesBbSignal.FuturesBbSignalReadModel{Metadata=metadata,IsWarm=true,Ema20Center=100,Width20=2,Width20Ratio=1,Position20=.5m});
        var accepted=new ServiceOk<Guid>(Guid.NewGuid());
        actors.RequestAsync<StartFuturesRsiSignalCommand,FuturesRsiSignalEntityId>(Arg.Any<StartFuturesRsiSignalCommand>(),Arg.Any<CancellationToken>()).Returns(accepted);
        actors.RequestAsync<StartFuturesAdxSignalCommand,FuturesAdxSignalEntityId>(Arg.Any<StartFuturesAdxSignalCommand>(),Arg.Any<CancellationToken>()).Returns(accepted);
        actors.RequestAsync<StartFuturesMacdSignalCommand,FuturesMacdSignalEntityId>(Arg.Any<StartFuturesMacdSignalCommand>(),Arg.Any<CancellationToken>()).Returns(accepted);
        actors.RequestAsync<GenerateFuturesAtrDailySignalCommand,FuturesAtrDailySignalEntityId>(Arg.Any<GenerateFuturesAtrDailySignalCommand>(),Arg.Any<CancellationToken>()).Returns(accepted);
        var options=new DatabentoMarketDataRuntimeOptions{FeedOptions=DatabentoFeedOptions.ForProfile(FeedDeploymentProfile.Development,"GLBX.MDP3") with{DataSource=FeedDataSourceMode.DatabentoLive},
            Contracts=[new(){DomainContractId=contract,ProviderContractName="ESZ6",AssetTypeId=AssetTypeId.Futures}]};
        var reader=new StoredSessionIndicatorSeedReader(db,calendar,clock,NullLogger<StoredSessionIndicatorSeedReader>.Instance,market,options);
        var warmup=new StoredSessionIndicatorWarmup(reader,actors,market,db,calendar,clock,NullLogger<StoredSessionIndicatorWarmup>.Instance);
        if (publicationLag)
        {
            await VerifyPendingHostedServiceAsync(warmup, market, calendar, clock, date, () => coverageReady = true,
                () => Assert.Empty(actors.ReceivedCalls()));
        }
        else Assert.True(await warmup.WarmCompletedDailyAsync(contract,date,default));
        await actors.Received(2).RequestAsync<StartFuturesRsiSignalCommand,FuturesRsiSignalEntityId>(Arg.Any<StartFuturesRsiSignalCommand>(),Arg.Any<CancellationToken>());
        await actors.Received(48).RequestAsync<GenerateFuturesAtrDailySignalCommand,FuturesAtrDailySignalEntityId>(Arg.Any<GenerateFuturesAtrDailySignalCommand>(),Arg.Any<CancellationToken>());
        Assert.DoesNotContain(actors.ReceivedCalls(),c=>c.GetArguments().Any(a=>a is SeedFuturesEmaSignalsCommand or SeedFuturesBbSignalsCommand));
        if (!publicationLag) Assert.Empty(market.ReceivedCalls());
    }
    sealed class Clock(DateTimeOffset now):TimeProvider{public override DateTimeOffset GetUtcNow()=>now;}
}
