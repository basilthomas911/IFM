using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesVxTermStructureSignal.Realtime.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesVxTermStructureSignal;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.MarketData.Analytics.UnitTests.FuturesVxTermStructureSignal;

public sealed class FuturesVxStartupRoutingTests
{
    static readonly DateOnly Date=new(2026,11,27);
    static readonly DateTimeOffset At=new(2026,11,27,15,0,0,TimeSpan.Zero);
    static FuturesMarketPriceUpdatedRealtimeEvent Update(string contract="VX20261216",FuturesMarketPriceUpdateSource source=FuturesMarketPriceUpdateSource.Trade,
        NormalizedTradeAction action=NormalizedTradeAction.New,decimal price=24,AssetTypeId asset=AssetTypeId.Futures) => new() {
        Id=Guid.NewGuid(),CommandId=Guid.NewGuid(),EntityId=new(contract,Date,asset),UpdateSource=source,
        Price=new(contract,42,7,asset,Date,null,new FuturesMarketTradeSnapshot(price,1,99,At,At,action,
            NormalizedTradeSide.Buy,NormalizedTradeConditionFlags.None,Guid.NewGuid(),1))
    };
    static (FuturesVxTermStructureSignalRealtimeActor Actor,IFuturesVxTermStructureSignalRealtimeContext Context,IMarketDataApi Api) Setup()
    {
        var api=Substitute.For<IMarketDataApi>(); var context=Substitute.For<IFuturesVxTermStructureSignalRealtimeContext>();
        context.ActorId.Returns(new ActorMailboxId(ActorType.Realtime,FuturesVxTermStructureSignalRealtimeActor.ActorName));
        context.MarketDataApi.Returns(api); context.Logger.Returns(NullLogger<FuturesVxTermStructureSignalRealtimeActor>.Instance);
        return(new(context),context,api);
    }
    static ValueTask Receive(FuturesVxTermStructureSignalRealtimeActor actor,IFuturesVxTermStructureSignalRealtimeContext context,FuturesMarketPriceUpdatedRealtimeEvent value)
        =>((IEventActor<FuturesVxTermStructureSignalRealtimeActor>)actor).ReceiveAsync(context,value);
    static FuturesContractV3ReadModel Contract(string id,DateOnly expiry) => new(id,id,"VX",id,"FUT","USD","CFE","1000",expiry,true);
    static FuturesTermStructureContracts Pair()=>new(Contract("VX20261216",new(2026,12,16)),Contract("VX20270120",new(2027,1,20)));

    [Theory]
    [InlineData("ES20261218",FuturesMarketPriceUpdateSource.Trade,NormalizedTradeAction.New,24,AssetTypeId.Futures)]
    [InlineData("VX20261216",FuturesMarketPriceUpdateSource.Quote,NormalizedTradeAction.New,24,AssetTypeId.Futures)]
    [InlineData("VX20261216",FuturesMarketPriceUpdateSource.Trade,NormalizedTradeAction.Cancel,24,AssetTypeId.Futures)]
    [InlineData("VX20261216",FuturesMarketPriceUpdateSource.Trade,NormalizedTradeAction.Clear,24,AssetTypeId.Futures)]
    [InlineData("VX20261216",FuturesMarketPriceUpdateSource.Trade,NormalizedTradeAction.None,24,AssetTypeId.Futures)]
    [InlineData("VX20261216",FuturesMarketPriceUpdateSource.Trade,NormalizedTradeAction.New,0,AssetTypeId.Futures)]
    [InlineData("VX20261216",FuturesMarketPriceUpdateSource.Trade,NormalizedTradeAction.New,24,AssetTypeId.FuturesOption)]
    public async Task Irrelevant_updates_do_not_require_the_VX_registry_during_startup(string contract,FuturesMarketPriceUpdateSource source,
        NormalizedTradeAction action,int price,AssetTypeId asset)
    {
        var (actor,context,api)=Setup(); await Receive(actor,context,Update(contract,source,action,price,asset));
        api.DidNotReceive().TryGetFuturesTermStructureContracts(Arg.Any<string>(),out Arg.Any<FuturesTermStructureContracts>());
        await context.DidNotReceive().RequestAsync<UpdateFuturesVxTermStructureSignalCommand,FuturesVxTermStructureSignalEntityId>(Arg.Any<UpdateFuturesVxTermStructureSignalCommand>());
    }

    [Fact]
    public async Task Missing_pair_for_a_real_VX_trade_still_fails_closed()
    {
        var (actor,context,_)=Setup();
        await Assert.ThrowsAsync<FuturesContractRolloverConfigurationException>(()=>Receive(actor,context,Update()).AsTask());
    }

    [Theory]
    [InlineData("VX20261216",FuturesVxTermStructureLeg.Front)]
    [InlineData("VX20270120",FuturesVxTermStructureLeg.Back)]
    public async Task VX_trades_forward_normally_when_the_pair_arrives_after_ES_started(string id,FuturesVxTermStructureLeg leg)
    {
        var (actor,context,api)=Setup(); await Receive(actor,context,Update("ES20261218"));
        var pair=Pair(); api.TryGetFuturesTermStructureContracts("VX",out Arg.Any<FuturesTermStructureContracts>()).Returns(call=>{call[1]=pair;return true;});
        context.RequestAsync<UpdateFuturesVxTermStructureSignalCommand,FuturesVxTermStructureSignalEntityId>(Arg.Any<UpdateFuturesVxTermStructureSignalCommand>())
            .Returns(new ServiceOk<GuidResult>(new(Guid.NewGuid())));
        await Receive(actor,context,Update(id));
        await context.Received(1).RequestAsync<UpdateFuturesVxTermStructureSignalCommand,FuturesVxTermStructureSignalEntityId>(
            Arg.Is<UpdateFuturesVxTermStructureSignalCommand>(value=>value.Observation.Leg==leg&&value.Observation.ContractId==id&&value.Observation.SourceSequence==99));
    }

    [Fact]
    public async Task Required_downstream_command_failure_is_propagated()
    {
        var (actor,context,api)=Setup();var pair=Pair();api.TryGetFuturesTermStructureContracts("VX",out Arg.Any<FuturesTermStructureContracts>()).Returns(call=>{call[1]=pair;return true;});
        context.RequestAsync<UpdateFuturesVxTermStructureSignalCommand,FuturesVxTermStructureSignalEntityId>(Arg.Any<UpdateFuturesVxTermStructureSignalCommand>())
            .Returns(new ServiceFailed<GuidResult>(503,"Injected downstream refusal"));
        await Assert.ThrowsAsync<IOException>(()=>Receive(actor,context,Update()).AsTask());
    }
}
