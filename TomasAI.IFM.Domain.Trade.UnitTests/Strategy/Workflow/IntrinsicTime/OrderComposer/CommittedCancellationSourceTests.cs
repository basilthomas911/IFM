using NSubstitute;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Application.MarketData.Subscriptions.Persistence;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Events;
using TomasAI.IFM.Domain.Trade.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model;
using TomasAI.IFM.Shared.EventModelActor;
using Xunit;

public sealed class CommittedCancellationSourceTests
{
    [Theory]
    [InlineData(BusinessSubscriptionSourceKind.TradeOrder,DurableAuthorityStatus.Terminal)]
    [InlineData(BusinessSubscriptionSourceKind.TradePosition,DurableAuthorityStatus.Unknown)]
    public async Task Cancelled_order_retires_working_order_authority_without_claiming_the_position_is_closed(
        BusinessSubscriptionSourceKind kind,DurableAuthorityStatus expected)
    {
        var store = Substitute.For<IDurableSubscriptionIntentStore>();
        store.ReadAsync("IFM","GLBX.MDP3",Arg.Any<CancellationToken>())
            .Returns(new DurableSubscriptionSnapshot(1,"IFM","GLBX.MDP3",12,[]));
        var plans = Substitute.For<ICompositionRoutePlanStore>();
        var source = new CommittedCompositionSubscriptionSource(Substitute.For<IEventSourceActorDbContext>(),
            Substitute.For<ICommittedBusinessEventJournal>(),store,plans);
        var value = new OptionTradeSnapshotEvent {
            Id=Guid.NewGuid(),EventId=99,EntityId=new(4501,4701),
            Subject=new(ActorType.Event,"FuturesOptionTradeEvent","Snapshot","4501.4701"),
            OptionTrade=new OptionTradeReadModel {OrderId=4501,TradeId=4701,TradeState=TradeState.OrderCancelled}
        };
        var fact = await source.ReadCommittedAsync(value,kind,4,1,99,default);
        Assert.NotNull(fact);
        Assert.Equal(expected,fact.Status);
        Assert.Equal(4,fact.SourceVersion);
        Assert.Equal(value.Id,fact.SourceEventId);
        Assert.Empty(fact.Adds);
        Assert.True(fact.CompleteSourceSnapshot);
        await plans.DidNotReceive().ReadAsync(Arg.Any<string>(),Arg.Any<CancellationToken>());
    }
}
