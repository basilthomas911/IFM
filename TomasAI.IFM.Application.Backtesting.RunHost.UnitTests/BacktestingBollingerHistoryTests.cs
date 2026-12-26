using System.Text.Json;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.RunHost.Charts;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.MarketOutlookSnapshot.Query.Model;
using TomasAI.IFM.Application.MarketData.Databento.Historical;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class BacktestingBollingerHistoryTests
{
    internal static FuturesEodObservationReadModel[] Raw(DateOnly current)
    {
        var calendar=new CmeFuturesMarketSessionCalendar();
        var series=MarketSeriesIdentity.ForFuturesSeries(new FuturesSeriesId("ES","calendar-front","unadjusted",1));
        var raw=Enumerable.Range(1,365).Select(n=>current.AddDays(-n)).Where(calendar.IsTradingDate).Order().Select((day,index)=>
        {
            var session=calendar.GetSession(day);var close=6000m+index%17;
            return new FuturesEodObservationReadModel {MarketSeriesIdentity=series,ContractId="ES20261218",ValueDate=day,
                SessionStartUtc=session.StartUtc,SessionEndUtc=session.EndUtc,Open=close,High=close+1,Low=close-1,Close=close,
                Volume=100,TradeCount=10,PriceVolumeSum=close*100,FirstSourceSequence=index*10+1,LastSourceSequence=index*10+10,
                FirstMarketEventUtc=session.StartUtc,LastMarketEventUtc=session.EndUtc.AddTicks(-1),IsComplete=true,IsValid=true};
        }).ToArray();
        // Controlled original EOD facts go through the actual ordinary EMA/Bollinger calculator.
        return raw;
    }
    internal static TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesBbSignal.FuturesBbSignalReadModel[] History(DateOnly current)
        =>FuturesBollingerBandHistoryCalculator.Calculate(Raw(current),current,40);
    internal static TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesBbSignal.FuturesBbSignalReadModel Preview(TimeProvider clock,string contract="ES20261218")
    {
        var date=DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesEmaSignal.FuturesEmaAccumulatorCheckpoint? ema=null;
        TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesBbSignal.FuturesBbAccumulatorCheckpoint? bb=null;
        TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesEmaSignal.FuturesEmaSignalReadModel? lastEma=null;
        TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesBbSignal.FuturesBbSignalReadModel? lastBb=null;
        foreach(var raw in Raw(date))
        {
            var bar=TomasAI.IFM.Domain.MarketData.Analytics.HistoricalDataLoader.Model.FuturesEodObservationMapper.ToDailyBar(raw);
            var e=TomasAI.IFM.Domain.MarketData.Analytics.FuturesEmaSignal.Command.Model.FuturesEmaAccumulator.Apply(ema,bar);ema=e.FuturesEmaCheckpoint;
            if(e.FuturesEmaSignal is not {} signal)continue;lastEma=signal;
            var b=TomasAI.IFM.Domain.MarketData.Analytics.FuturesBbSignal.Command.Model.FuturesBbAccumulator.Apply(bb,bar,signal);bb=b.FuturesBbCheckpoint;lastBb=b.FuturesBbSignal;
        }
        TomasAI.IFM.Domain.MarketData.Analytics.RegimeDiscovery.RegimeDiscoverySignalCacheAdapter.PublishDailyBaseline(contract,lastEma!,ema!,lastBb!,bb!);
        var now=clock.GetUtcNow();
        var source=new TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events.FuturesMarketPriceUpdatedRealtimeEvent {
            UpdateSource=TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events.FuturesMarketPriceUpdateSource.Trade,
            Price=new(contract,42,1,TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.AssetTypeId.Futures,date,null,
                new(6001.25m,1,99999,now,now,TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events.NormalizedTradeAction.New))};
        // Invoke the existing clock-aware normal implementation; do not duplicate preview arithmetic or alter Development code.
        var method=typeof(TomasAI.IFM.Domain.MarketData.Analytics.MarketOutlookSnapshot.Realtime.MarketOutlookDailyPreviewCalculator)
            .GetMethods(System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).Single(m=>m.Name=="TryCalculate"&&m.GetParameters().Length==5);
        object?[] args=[source,null,null,null,clock];Assert.True((bool)method.Invoke(null,args)!);
        var result=Assert.IsType<TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesBbSignal.FuturesBbSignalReadModel>(args[2]);
        Assert.True(result.IsProvisional);return result;
    }
    static BacktestingChartReadContext Context()=>new(Guid.NewGuid(),1,Guid.NewGuid(),Guid.NewGuid(),"ES20261218",new(2026,11,4),DateTimeOffset.Parse("2026-11-04T14:30:00Z"));
    [Fact]
    public async Task Complete_ordinary_prior_daily_history_is_cached_without_rendering_intraday_bollinger_rows()
    {
        var context=Context();var calls=0;var values=History(context.ValueDate);Assert.Equal(40,values.Length);
        var reader=new BacktestingMarketChartProjectionReader(BacktestingShellChartProjectionTests.Store(),dailyBands:(_,_)=>{calls++;return Task.FromResult(values);});
        var first=await reader.ReadAsync(context,null,256,default);var second=await reader.ReadAsync(context,null,256,default);
        Assert.Equal(1,calls);Assert.DoesNotContain(first.Points,p=>p.Chart=="bollinger");
        var wire=Assert.IsType<JsonElement>(first.BollingerHistory);Assert.Equal(40,wire.GetArrayLength());
        Assert.Equal(JsonValueKind.String,wire[0].GetProperty("price").ValueKind);
        Assert.All(values,value=>Assert.True(value.Metadata.ValueDate<context.ValueDate));
        reader.Reset();await reader.ReadAsync(context,null,256,default);Assert.Equal(2,calls);
    }
    [Fact]
    public async Task Empty_history_is_retried_after_prepared_eod_data_arrives()
    {
        var context=Context();var calls=0;var reader=new BacktestingMarketChartProjectionReader(BacktestingShellChartProjectionTests.Store(),dailyBands:(_,_)=>Task.FromResult(++calls==1?[]:History(context.ValueDate)));
        var first=await reader.ReadAsync(context,null,256,default);Assert.Contains("bollingerHistory",first.NoCoverage!.Keys);
        var next=await reader.ReadAsync(context,null,256,default);Assert.Equal(40,Assert.IsType<JsonElement>(next.BollingerHistory).GetArrayLength());
        await reader.ReadAsync(context,null,256,default);Assert.Equal(2,calls);
    }
    [Fact]
    public async Task A_failed_band_query_preserves_independent_ES_and_VX_delivery()
    {
        var reader=new BacktestingMarketChartProjectionReader(BacktestingShellChartProjectionTests.Store(),vxContracts:_=>Task.FromResult(BacktestingShellChartProjectionTests.Contracts()),dailyBands:(_,_)=>throw new IOException("Controlled source unavailable"));
        var batch=await reader.ReadAsync(Context(),null,256,default);Assert.Contains("bollinger",batch.NoCoverage!.Keys);Assert.Contains(batch.Points,p=>p.Chart=="vx");
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Current_ordinary_provisional_point_requires_the_authoritative_open_session(bool open)
    {
        var context=Context();var clock=new TomasAI.IFM.Application.Backtesting.Replay.ReplayTimeProvider(context.LogicalUtc,new(context.RunId,context.Generation));
        var store=(TomasAI.IFM.Application.Storage.MarketDataDb.IMarketDataDbContext)BacktestingShellChartProjectionTests.Store();
        store.GetMarketOutlookSnapshotAsync(Arg.Any<string>(),Arg.Any<DateOnly>(),Arg.Any<CancellationToken>()).Returns(new TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels.MarketOutlookReadModel {
            ContractId=context.Contract,ValueDate=context.ValueDate,UpdatedAtUtc=context.LogicalUtc.UtcDateTime,MarketDataAsOfUtc=context.LogicalUtc.UtcDateTime,FuturesBbSignal=Preview(clock)});
        var reader=new BacktestingMarketChartProjectionReader(store,dailyBands:(_,_)=>Task.FromResult(History(context.ValueDate)),marketOpen:_=>open);
        var batch=await reader.ReadAsync(context,null,256,default);var wire=Assert.IsType<JsonElement>(batch.BollingerHistory);
        Assert.Equal(open?41:40,wire.GetArrayLength());
        if(open)Assert.True(wire[40].GetProperty("isProvisional").GetBoolean());
    }
}
