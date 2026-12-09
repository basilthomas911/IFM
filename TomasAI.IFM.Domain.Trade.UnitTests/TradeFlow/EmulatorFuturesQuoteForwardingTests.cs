using NSubstitute;
using Xunit;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using TomasAI.IFM.Domain.Trade.Order.Broker.Realtime;
using TomasAI.IFM.Domain.Trade.Order.Broker.Realtime.Actor;

namespace TomasAI.IFM.Domain.Trade.UnitTests.TradeFlow;

public sealed class EmulatorFuturesQuoteForwardingTests
{
    [Fact]
    public async Task NativeReplayOwnsExecutionQuotesAndDomainNotificationsCannotDeliverThemAgain()
    {
        var broker = Substitute.For<ITradeBroker>(); broker.QuoteIngressOwner.Returns(BrokerQuoteIngressOwner.NativeReplay);
        var context = Substitute.For<IBrokerOrderRealtimeContext>(); context.TradeBroker.Returns(broker);
        var at = new DateTime(2026, 11, 6, 18, 0, 22, DateTimeKind.Utc); var ns = (at.Ticks - DateTime.UnixEpoch.Ticks) * 100;
        var source = new FuturesTickQuoteDataChangedEvent { TickDataId = new("ES20261218", DateOnly.FromDateTime(at), 1, at),
            Dataset = "GLBX.MDP3", PublisherId = 1, InstrumentId = 10252, DefinitionDate = DateOnly.FromDateTime(at),
            QuoteData = new([new FuturesTickQuoteData(123, ns, ns, 0, 0, 7410.25m, 3, 1, 0, 7410.50m, 4, 1)], 1) };
        await source.ExecuteAsync(context);
        await broker.DidNotReceive().PublishMarketQuoteAsync(Arg.Any<BrokerMarketQuote>());
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Only_identified_provider_books_forward_original_exchange_time_and_provenance(bool identified)
    {
        var broker=Substitute.For<ITradeBroker>();var context=Substitute.For<IBrokerOrderRealtimeContext>();context.TradeBroker.Returns(broker);
        var at=new DateTime(2026,11,6,18,0,22,DateTimeKind.Utc);var ns=(at.Ticks-DateTime.UnixEpoch.Ticks)*100;
        var source=new FuturesTickQuoteDataChangedEvent { TickDataId=new("ES20261218",DateOnly.FromDateTime(at),1,at),
            Dataset=identified?"GLBX.MDP3":"",PublisherId=1,InstrumentId=10252,DefinitionDate=DateOnly.FromDateTime(at),
            QuoteData=new([new FuturesTickQuoteData(123,ns,ns,0,0,7410.25m,3,1,0,7410.50m,4,1)],1) };
        await source.ExecuteAsync(context);
        if(identified)
            await broker.Received(1).PublishMarketQuoteAsync(Arg.Is<BrokerMarketQuote>(q=>q.ContractId=="ES20261218" && q.MarketTimeUtc==at &&
                q.SourceSequence==123 && q.Bid==7410.25m && q.Ask==7410.50m && q.BidSize==3 && q.AskSize==4 && q.MarketDataSource=="Databento/GLBX.MDP3/1/10252"));
        else await broker.DidNotReceive().PublishMarketQuoteAsync(Arg.Any<BrokerMarketQuote>());
    }
}
