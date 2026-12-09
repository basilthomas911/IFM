using Microsoft.AspNetCore.Http;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.RunHost;
using TomasAI.IFM.Application.Storage.TradeDb;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.ViewModels;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class ReadonlyStrategyProjectionTests
{
    static readonly DateTime At=new(2026,11,4,14,30,0,DateTimeKind.Utc);
    static readonly DateOnly Date=new(2026,11,4);
    static readonly BacktestingReadonlyScope Scope=new(101,701,"Future");
    static IntrinsicTimeStrategyUpdatesGridRow Row(Guid id,long revision=4,string contract="ES20261218")=>new(new(id),revision,At,"Stopped","NoTrade",
        new FuturesItiSignalV2ReadModel{ContractId=contract,ValueDate=Date,TimePeriod=TimeFrameType.Daily,SequenceId=20,IntrinsicTime=At,IntrinsicPrice=7400},
        [new("Completed","Stop",At,null,null,null,null,null,"Recorded research rejection")]);

    [Fact]
    public async Task Bounded_normal_queue_read_hydrates_only_the_page_and_preserves_its_native_uuid_cursor()
    {
        var store=Substitute.For<ITradeDbReadContext>();var first=Guid.NewGuid();var second=Guid.NewGuid();
        store.ReadStrategyUpdatesQueueAsync("ES20261218","Daily","~101~701~Future",At.AddHours(-15),At,
            Arg.Any<DateTime>(),long.MaxValue,Guid.Empty,2,Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ICollection<StrategyUpdatesQueueRow>>([new(first,4,At,20,false),new(second,2,At.AddSeconds(-1),19,false)]));
        store.GetIntrinsicTimeStrategyUpdatesGridRowAsync(new(first),Arg.Any<CancellationToken>()).Returns(Task.FromResult<IntrinsicTimeStrategyUpdatesGridRow?>(Row(first)));
        var page=await BacktestingReadonlyStrategyProjection.ReadAsync(store,Scope,"ES20261218",Date,At.AddHours(-15),At,1,null,default);
        var row=Assert.Single(page.Rows);Assert.Equal(first.ToString("D"),row.Id);Assert.Equal("7400.00",row.FuturesPrice);Assert.Equal("No Trade",row.EndState);
        Assert.Equal("No Trade",Assert.Single(row.Actors).State);Assert.True(page.HasMore);
        Assert.Equal(first,page.NextCursor!.BeforeWorkflowId);Assert.Equal(20,page.NextCursor.BeforeSequence);
        await store.DidNotReceive().GetIntrinsicTimeStrategyUpdatesGridRowAsync(new(second),Arg.Any<CancellationToken>());
        await store.Received(1).ReadStrategyUpdatesQueueAsync("ES20261218","Daily","~101~701~Future",At.AddHours(-15),At,
            DateTime.SpecifyKind(DateTime.MaxValue,DateTimeKind.Utc),long.MaxValue,Guid.Empty,2,Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(3,"ES20261218")]
    [InlineData(4,"NQ20261218")]
    public async Task Stale_or_foreign_grid_rows_are_reported_without_substituting_a_healthy_empty_page(long revision,string contract)
    {
        var store=Substitute.For<ITradeDbReadContext>();var id=Guid.NewGuid();
        store.ReadStrategyUpdatesQueueAsync(Arg.Any<string>(),Arg.Any<string>(),Arg.Any<string>(),Arg.Any<DateTime>(),Arg.Any<DateTime>(),Arg.Any<DateTime>(),Arg.Any<long>(),Arg.Any<Guid>(),Arg.Any<int>(),Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ICollection<StrategyUpdatesQueueRow>>([new(id,4,At,20,false)]));
        store.GetIntrinsicTimeStrategyUpdatesGridRowAsync(new(id),Arg.Any<CancellationToken>()).Returns(Task.FromResult<IntrinsicTimeStrategyUpdatesGridRow?>(Row(id,revision,contract)));
        await Assert.ThrowsAsync<InvalidDataException>(()=>BacktestingReadonlyStrategyProjection.ReadAsync(store,Scope,"ES20261218",Date,At.AddHours(-15),At,1,null,default));
    }

    [Fact]
    public void Cursor_requires_all_fields_and_a_canonical_native_uuid()
    {
        var id=Guid.NewGuid();var http=new DefaultHttpContext();
        Assert.Null(BacktestingReadonlyPublications.ReadCursor(http));
        http.Request.QueryString=new($"?beforeAt=2026-11-04T14:30:00.0000000Z&beforeSequence=20&beforeWorkflowId={id:D}");
        var cursor=BacktestingReadonlyPublications.ReadCursor(http);Assert.Equal(id,cursor!.BeforeWorkflowId);Assert.Equal(DateTimeKind.Utc,cursor.BeforeAtUtc.Kind);
        http.Request.QueryString=new($"?beforeAt=2026-11-04T14:30:00.0000000Z&beforeSequence=20&beforeWorkflowId={id:N}");
        Assert.Throws<ArgumentException>(()=>BacktestingReadonlyPublications.ReadCursor(http));
        http.Request.QueryString=new("?beforeAt=2026-11-04T14:30:00.0000000Z");Assert.Throws<ArgumentException>(()=>BacktestingReadonlyPublications.ReadCursor(http));
    }
}
