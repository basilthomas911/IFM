using NSubstitute;
using TomasAI.IFM.Domain.Trade.Futures.Position.Realtime;
using TomasAI.IFM.Domain.Trade.Futures.Option.Position.IronCondor.Realtime;
using TomasAI.IFM.Domain.Trade.Futures.Option.Position.IronCondor.Realtime.Actor;
using TomasAI.IFM.Domain.Trade.Futures.Option.Position.VerticalSpread.Realtime;
using TomasAI.IFM.Domain.Trade.Futures.Option.Position.VerticalSpread.Realtime.Actor;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Futures.Option.Position;

namespace TomasAI.IFM.Domain.Trade.UnitTests.TradeFlow;

public sealed class PositionPlanRoutingTests
{
    [Theory]
    [InlineData(StrategyPositionPhase.EndOfDay)]
    [InlineData(StrategyPositionPhase.Close)]
    public async Task Sealed_position_updates_do_not_request_functions_or_exits(StrategyPositionPhase phase)
    {
        var position = new StrategyPositionSnapshot { Id = StrategyPositionId.Create(new(101,701,2406,2406), TradeStrategyKind.IronCondor),
            IsOpen = true, Phase = phase, AsOfUtc = new(2026,11,27,22,0,2,DateTimeKind.Utc) };
        var iron = Substitute.For<IIronCondorTradePositionRealtimeContext>();
        await new IronCondorPositionChangedEvent { PositionSnapshot = position }.ExecuteAsync(iron);
        await iron.Received(1).PublishRealtimeAsync(position, null);
        Assert.DoesNotContain(iron.ReceivedCalls(), c => c.GetMethodInfo().Name == "RequestFunctionAsync");
        var vertical = Substitute.For<IVerticalSpreadTradePositionRealtimeContext>();
        await new VerticalSpreadPositionChangedEvent { PositionSnapshot = position }.ExecuteAsync(vertical);
        Assert.Empty(vertical.ReceivedCalls());
    }

    [Theory]
    [InlineData(2026,11,27,22,0,false)]
    [InlineData(2026,11,28,14,0,false)]
    [InlineData(2026,11,29,23,1,true)]
    [InlineData(2026,11,30,0,1,true)]
    public void Monitoring_uses_exchange_value_date_and_defers_outside_a_session(int year,int month,int day,int hour,int minute,bool active)
    {
        var position = new StrategyPositionSnapshot { IsOpen=true, Phase=StrategyPositionPhase.MarkToMarket,
            AsOfUtc=new(year,month,day,hour,minute,0,DateTimeKind.Utc) };
        Assert.Equal(active, PositionPlanRouting.TryGetValueDate(position,out var date));
        if(active) Assert.Equal(new DateOnly(2026,11,30),date);
    }

    [Fact]
    public void Malformed_observation_time_remains_an_error()
        => Assert.Throws<ArgumentException>(() => PositionPlanRouting.TryGetValueDate(new(){IsOpen=true,AsOfUtc=DateTime.SpecifyKind(DateTime.Now,DateTimeKind.Unspecified)},out _));
}
