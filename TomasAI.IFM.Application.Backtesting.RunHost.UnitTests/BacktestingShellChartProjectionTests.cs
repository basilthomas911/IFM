using System.Text.Json;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.RunHost.Charts;
using TomasAI.IFM.Application.Storage.MarketDataDb;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class BacktestingShellChartProjectionTests
{
    static readonly DateTimeOffset At=DateTimeOffset.Parse("2026-11-04T14:30:00Z");
    static BacktestingChartReadContext Context()=>new(Guid.NewGuid(),1,Guid.NewGuid(),Guid.NewGuid(),"ES20261218",new(2026,11,4),At);
    static FuturesContractV3ReadModel Contract(string id,bool front)=>new(){ContractId=id,Symbol="VX",OnTheRun=front,Rollover=true,LastTradeDate=DateOnly.ParseExact(id[2..],"yyyyMMdd")};
    internal static ICollection<FuturesContractV3ReadModel> Contracts()=>new[]{Contract("VX20261216",false),Contract("VX20261118",true)};
    static CommittedMarketChartObservation Row(string id,string kind,string payload)=>new(At,kind,id,payload);
    internal static IMarketDataDbReadContext Store()
    {
        var store=Substitute.For<IMarketDataDbContext>();
        store.GetEconomicCalendarsAsync(Arg.Any<DateTime>(),Arg.Any<string>(),Arg.Any<CancellationToken>()).Returns([]);
        store.ReadCommittedMarketChartPageAsync(Arg.Any<string>(),Arg.Any<DateOnly>(),Arg.Any<DateTimeOffset>(),Arg.Any<CommittedMarketChartCursor?>(),Arg.Any<int>(),Arg.Any<CancellationToken>())
            .Returns(call=>(ICollection<CommittedMarketChartObservation>)(call.Arg<CommittedMarketChartCursor?>() is not null?[]:call.Arg<string>() switch
            {
                "ES20261218"=>[Row("es-price","price","{\"timeperiod\":\"OneMinute\",\"closeprice\":6000.25}"),
                    Row("es-bands","bollinger","{\"timeperiod\":\"FiveMinutes\",\"price\":6000.25,\"ema10center\":6000,\"upper10\":6002,\"lower10\":5998,\"ema20center\":5999.5,\"upper20\":6003,\"lower20\":5996}")],
                "VX20261118"=>[Row("vx-front","price","{\"contractid\":\"VX20261118\",\"timeperiod\":\"OneMinute\",\"closeprice\":18.25}")],
                "VX20261216"=>[Row("vx-back","price","{\"contractid\":\"VX20261216\",\"timeperiod\":\"OneMinute\",\"closeprice\":19.5}")],_=>[]
            }));
        return store;
    }
    [Fact]
    public async Task ES_bands_and_both_assigned_VX_months_become_real_chart_series_and_are_not_replayed_on_poll()
    {
        var context=Context();var reader=new BacktestingMarketChartProjectionReader(Store(),vxContracts:_=>Task.FromResult(Contracts()));
        var batch=await reader.ReadAsync(context,null,256,default);
        Assert.Equal(2,batch.Points.Count(point=>point.Chart=="vx"));Assert.DoesNotContain(batch.Points,point=>point.Chart=="bollinger");
        Assert.Contains("bollinger",batch.NoCoverage!.Keys);
        Assert.Contains(batch.Points,point=>point.Chart=="vx"&&point.Series=="Front month · VX20261118"&&point.Color=="Fuchsia"&&point.Value==18.25);
        Assert.Contains(batch.Points,point=>point.Chart=="vx"&&point.Series=="Back month · VX20261216"&&point.Color=="LightBlue"&&point.Value==19.5);
        Assert.All(batch.Points,point=>Assert.Equal(At,point.SourceUtc));
        reader.ConfirmPublished(batch);
        var second=await reader.ReadAsync(context,batch.NextCursor,256,default);Assert.DoesNotContain(second.Points,point=>point.Chart=="vx");
        reader.Reset();var reset=await reader.ReadAsync(context,null,256,default);Assert.Equal(2,reset.Points.Count(point=>point.Chart=="vx"));
    }
    [Fact]
    public async Task Ambiguous_front_assignment_does_not_invent_a_VX_chart_from_the_Outlook_price()
    {
        var store=Store();var context=Context();
        store.GetMarketOutlookSnapshotAsync(context.Contract,context.ValueDate,Arg.Any<CancellationToken>()).Returns(new MarketOutlookReadModel
        {ContractId=context.Contract,ValueDate=context.ValueDate,UpdatedAtUtc=At.UtcDateTime,MarketDataAsOfUtc=At.UtcDateTime,VixFuturesPrice=99m});
        var reader=new BacktestingMarketChartProjectionReader(store,vxContracts:_=>Task.FromResult<ICollection<FuturesContractV3ReadModel>>([Contract("VX20261118",true),Contract("VX20261216",true)]));
        var result=await reader.ReadAsync(context,null,256,default);Assert.DoesNotContain(result.Points,point=>point.Chart=="vx");
        Assert.Contains("ambiguous",result.NoCoverage!["vx"]);
    }
    [Fact]
    public async Task Foreign_VX_payload_and_future_VX_source_are_rejected()
    {
        foreach(var future in new[]{false,true})
        {
            var store=Store();var row=Row("bad","price","{\"contractid\":\"NQ20261218\",\"closeprice\":19000}");
            if(future)row=row with{SourceUtc=At.AddTicks(1)};
            store.ReadCommittedMarketChartPageAsync("VX20261118",Arg.Any<DateOnly>(),Arg.Any<DateTimeOffset>(),Arg.Any<CommittedMarketChartCursor?>(),Arg.Any<int>(),Arg.Any<CancellationToken>()).Returns((ICollection<CommittedMarketChartObservation>)[row]);
            var reader=new BacktestingMarketChartProjectionReader(store,vxContracts:_=>Task.FromResult(Contracts()));
            await Assert.ThrowsAsync<InvalidDataException>(()=>reader.ReadAsync(Context(),null,256,default));
        }
    }
}
