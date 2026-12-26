using System.Text.Json;
using NSubstitute;
using TomasAI.IFM.Application.Storage.TradeDb;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.ViewModels;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class HappyWorkflowQualificationTests
{
    [Theory]
    [InlineData("NoTrade","Completed","Stop","Regime Discovery: The published parameter generation is not ready.",true)]
    [InlineData("NoTrade","Completed","Stop","",false)]
    [InlineData("PipelineFailed","Failed","Stop","Calculation failed",false)]
    [InlineData("NoTrade","Processing","None","Pending",false)]
    public async Task Happy_gate_requires_approved_trade_and_only_explained_terminal_rows(string outcome,string processing,string continuation,string reason,bool passes)
    {
        var at=new DateTime(2026,11,4,14,30,0,DateTimeKind.Utc);var date=DateOnly.FromDateTime(at);
        var ids=new[]{Guid.NewGuid(),Guid.NewGuid()};var store=Substitute.For<ITradeDbReadContext>();
        store.ReadStrategyUpdatesQueueAsync(Arg.Any<string>(),Arg.Any<string>(),Arg.Any<string>(),Arg.Any<DateTime>(),Arg.Any<DateTime>(),Arg.Any<DateTime>(),Arg.Any<long>(),Arg.Any<Guid>(),Arg.Any<int>(),Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ICollection<StrategyUpdatesQueueRow>>([new(ids[0],4,at,20,false),new(ids[1],4,at,19,true)]));
        IntrinsicTimeStrategyUpdatesGridRow Row(Guid id,string result,string state,string decision,string text)=>new(new(id),4,at,"Completed",result,
            new FuturesItiSignalV2ReadModel{ContractId="ES20261218",ValueDate=date,TimePeriod=TimeFrameType.Daily},
            [new(state,decision,at,null,null,null,null,null,text)]);
        store.GetIntrinsicTimeStrategyUpdatesGridRowAsync(new(ids[0]),Arg.Any<CancellationToken>()).Returns(Task.FromResult<IntrinsicTimeStrategyUpdatesGridRow?>(Row(ids[0],"Completed","Completed","Proceed","Approved")));
        store.GetIntrinsicTimeStrategyUpdatesGridRowAsync(new(ids[1]),Arg.Any<CancellationToken>()).Returns(Task.FromResult<IntrinsicTimeStrategyUpdatesGridRow?>(Row(ids[1],outcome,processing,continuation,reason)));
        if(!passes) await Assert.ThrowsAsync<InvalidDataException>(()=>ReplayHappyWorkflowQualification.VerifyAsync(store,new(101,701,"Future"),"ES20261218",date,at.AddHours(-1),at,default));
        else {
            var proof=JsonSerializer.SerializeToElement(await ReplayHappyWorkflowQualification.VerifyAsync(store,new(101,701,"Future"),"ES20261218",date,at.AddHours(-1),at,default));
            Assert.True(proof.GetProperty("Passed").GetBoolean());Assert.Equal(1,proof.GetProperty("ExplainedNoTrade").GetInt32());
        }
    }
}
