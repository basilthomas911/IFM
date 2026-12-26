using NSubstitute;
using TomasAI.IFM.Application.Backtesting.RunHost.Charts;
using TomasAI.IFM.Application.Storage.MarketDataDb;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class BacktestingOutlookProjectionTests
{
    [Fact]
    public async Task Hot_cache_outlook_and_frozen_vx_history_are_causal_deduplicated_and_complete_after_reset()
    {
        var at=new DateTime(2026,11,4,14,30,0,DateTimeKind.Utc);var date=DateOnly.FromDateTime(at);
        var store=Substitute.For<IMarketDataDbReadContext>();
        store.ReadCommittedMarketChartPageAsync(Arg.Any<string>(),date,Arg.Any<DateTimeOffset>(),Arg.Any<CommittedMarketChartCursor?>(),Arg.Any<int>(),Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ICollection<CommittedMarketChartObservation>>([]));
        store.GetEconomicCalendarsAsync(Arg.Any<DateTime>(),"US",Arg.Any<CancellationToken>()).Returns(Task.FromResult<ICollection<EconomicCalendarReadModel>>([]));
        MarketOutlookReadModel? snapshot=new(){ContractId="ES20261218",ValueDate=date,MarketDataAsOfUtc=at,UpdatedAtUtc=at,VixFuturesPrice=18.25m};
        var recording=new ReplayVxRecording(1,"SyntheticControlled","VX20261118",date,18.3m,[new(at.AddMinutes(-1),18.3m),new(at,18.25m),new(at.AddMinutes(1),18.2m)]);
        var reader=new BacktestingMarketChartProjectionReader(store,currentOutlook:(_,_)=>snapshot,vxHistory:recording);
        var context=new BacktestingChartReadContext(Guid.NewGuid(),1,Guid.NewGuid(),Guid.NewGuid(),"ES20261218",date,new(at));
        var page=await reader.ReadAsync(context,null,128,default);
        Assert.NotNull(page.Outlook);Assert.Equal(2,page.Points.Length);Assert.All(page.Points,p=>Assert.True(p.SourceUtc<=context.LogicalUtc));
        Assert.Empty((await reader.ReadAsync(context,null,128,default)).Points);
        context=context with {LogicalUtc=context.LogicalUtc.AddMinutes(1)};
        Assert.Single((await reader.ReadAsync(context,null,128,default)).Points);
        reader.Reset();Assert.Equal(3,(await reader.ReadAsync(context,null,128,default)).Points.Length);
        snapshot=snapshot with {UpdatedAtUtc=at.AddMinutes(2)};
        Assert.Null((await reader.ReadAsync(context,null,128,default)).Outlook);
        await store.DidNotReceive().GetMarketOutlookSnapshotAsync(Arg.Any<string>(),Arg.Any<DateOnly>(),Arg.Any<CancellationToken>());
    }
}
