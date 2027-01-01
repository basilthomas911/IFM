using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.Application.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class ReplayStoredIndicatorPreparationTests
{
    [Theory]
    [InlineData(true,true)]
    [InlineData(false,true)]
    [InlineData(true,false)]
    public async Task Normal_owner_success_and_complete_actual_projection_readback_are_both_required(bool warmed,bool projections)
    {
        var cut=DateTimeOffset.Parse("2026-11-04T14:25:00.1Z");var clock=new ReplayTimeProvider(cut,new(Guid.NewGuid(),1));
        var barrier=new ReplayCausalBarrier(clock.Identity);var work=new ReplayCausalWorkRegistry(clock,barrier);
        var rows=IndicatorHealthRegistry.IntradayFrames.Append(TimeFrameType.Daily).SelectMany(frame=>ReplayStoredIndicatorPreparation.RequiredNames.Select(name=>
            new IndicatorHealthEntry("ES20261218",frame,name,true,true,cut,null,string.Empty))).ToArray();
        var reader=Substitute.For<IIndicatorHealthReader>();reader.ReadAsync(Arg.Any<DateOnly>(),Arg.Any<CancellationToken>()).Returns(projections?rows:rows[1..]);
        var owner=new ReplayStoredIndicatorPreparation((date,token)=>Task.FromResult(warmed),reader,clock,barrier,"ES20261218");
        var root=barrier.BeginFrame(clock.Identity,1);
        using(work.EnterRoot(root))
        {
            var context=new ApplicationStartupContext(new(2026,11,4),Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid());
            if(warmed&&projections){await owner.PrepareAsync(context,default);Assert.NotNull(owner.Receipt);}
            else{await Assert.ThrowsAsync<InvalidOperationException>(()=>owner.PrepareAsync(context,default));Assert.Null(owner.Receipt);}
            if(!warmed)await reader.DidNotReceive().ReadAsync(Arg.Any<DateOnly>(),Arg.Any<CancellationToken>());
        }
        root.CompleteAfterDurableEffectsRegistered();await barrier.WaitForQuiescenceAsync(default);
    }
}
