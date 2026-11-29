using Microsoft.Extensions.Logging.Abstractions;
using NATS.Client.Core;
using NSubstitute;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.PortfolioDb;
using TomasAI.IFM.Application.Storage.SecuritiesDb;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.Portfolio.Shared.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Order.Broker.Query.Actor;
using TomasAI.IFM.Domain.Trade.Order.Broker.Query.Model;
using TomasAI.IFM.Domain.Trade.Order.Query.Actor;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Order;
using TomasAI.IFM.Domain.Trade.Shared.Order.Broker;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Serializers;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Portfolio.IntegrationTests.Messaging;

/// <summary>Real actor dispatch and MessagePack over an isolated NATS server, with committed projection fixtures.</summary>
public sealed class TradeExecutionActionQueryIntegrationTests
{
    [PortfolioEnvironmentFact("IFM_TRADE_ACTION_TEST_NATS_URL")]
    public async Task Submit_update_and_cancel_follow_committed_state_across_actual_query_actors()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40)); var token = timeout.Token;
        var url = Environment.GetEnvironmentVariable("IFM_TRADE_ACTION_TEST_NATS_URL")!;
        Assert.NotEqual(4222, new Uri(url).Port);
        await using var connection = new NatsConnection(new NatsOpts { Url = url }); await connection.ConnectAsync();
        var key = Guid.NewGuid().ToString("N");
        var subject = new ActorSubject(ActorType.Query, GetTradeOrderPreviewQuery.Actor, GetTradeOrderPreviewQuery.Verb, key);
        await using var subscription = await connection.SubscribeCoreAsync<byte[]>(subject.ToString(), cancellationToken: token);
        var db = Substitute.For<IDbContextFactory>(); var portfolio = Substitute.For<IPortfolioDbContext>();
        var securities = Substitute.For<ISecuritiesDbContext>(); db.PortfolioDb.Returns(portfolio); db.SecuritiesDb.Returns(securities);
        securities.GetFuturesContractAsync("ESZ6", Arg.Any<CancellationToken>()).Returns(new FuturesContractV3ReadModel(
            "ESZ6", "ESZ6", "ES", "ESZ6", "FUT", "USD", "XCME", "50", new(2026,12,18), true, true) { TickSize = .25m });
        var order = new FundOrderProjectionReadModel { PortfolioId = 101, FundId = 703, OrderId = 4401,
            AggregateVersion = 4, Origin = CompositionOrigin.ManualUi, Status = "Draft" };
        portfolio.GetOrderAsync(4401, Arg.Any<CancellationToken>()).Returns(order);
        var context = Substitute.For<ITradeOrderQueryContext>(); context.DbFactory.Returns(db);
        context.Logger.Returns(NullLogger<TradeOrderQueryActor>.Instance);
        context.ActorId.Returns(new ActorMailboxId(ActorType.Query, TradeOrderQueryActor.ActorName));
        var authority = Substitute.For<IFuturesMarketSessionAuthority>(); context.MarketSessionAuthority.Returns(authority);
        authority.Current.Returns(new MarketSessionReadModel { OperationalValueDate = new(2026,11,27), ActiveValueDate = new(2026,11,27),
            Revision = 1, AsOfUtc = DateTime.UtcNow, SessionStartUtc = DateTime.UtcNow.AddHours(-1), SessionEndUtc = DateTime.UtcNow.AddHours(1),
            NextTransitionUtc = DateTime.UtcNow.AddHours(1), State = FuturesMarketState.LiveTrading });
        NatsMsg<byte[]> message = default;
        context.ReplyAsync(Arg.Any<ActorThreadId>(), Arg.Any<string>(), Arg.Any<ServiceResult<TradeOrderPreview>>())
            .Returns(call => message.ReplyAsync(call.Arg<ServiceResult<TradeOrderPreview>>(),
                serializer: NatsMessagePackSerializer<ServiceResult<TradeOrderPreview>>.Default, cancellationToken: token));
        var actor = new TradeOrderQueryActor(context); await connection.PingAsync(token);
        var request = new TradeOrderPreviewRequest(7, [new("ESZ6",1,1,null,false,true,null,null,null,null,50)], 1, 6050.25m,
            1, 6050, "FuturesOutright",101,703,4401,4701,4,"Emulator");
        foreach (var (state, version, enabled) in new[] { ("NewTrade",4,true), ("OrderSubmitted",4,false), ("NewTrade",5,false), ("NewTrade",4,true) })
        {
            portfolio.GetOrderTradesAsync(4401, 3, Arg.Any<CancellationToken>()).Returns(new[] {
                new FundOrderTradeProjectionReadModel { PortfolioId=101,FundId=703,OrderId=4401,TradeId=4701,AggregateVersion=version,
                    PrimaryTrade=true,TradeState=state,TradeType="FuturesOutright" } });
            var query = new GetTradeOrderPreviewQuery { Subject = subject, TradeOrderPreviewRequest = request };
            var pending = connection.RequestAsync<GetTradeOrderPreviewQuery, ServiceResult<TradeOrderPreview>>(subject.ToString(), query,
                requestSerializer: NatsMessagePackSerializer<GetTradeOrderPreviewQuery>.Default,
                replySerializer: NatsMessagePackSerializer<ServiceResult<TradeOrderPreview>>.Default, cancellationToken: token).AsTask();
            message = await subscription.Msgs.ReadAsync(token); using var inbound = new NatsActorMessage(message);
            await actor.HandleMessageAsync(inbound, subject.ThreadId, token);
            var result = (await pending).Data!; Assert.True(result.Success, result.ErrorMessage);
            Assert.Equal(enabled, result.Value!.CanSubmit); Assert.Equal(enabled, result.Value.SubmitDisabledReason is null);
            Assert.Equal(.25m, result.Value.ResolvedTickIncrement); Assert.Equal(7, result.Value.InputRevision);
        }

        var brokerSubject = new ActorSubject(ActorType.Query, GetBrokerOrderQuery.Actor, GetBrokerOrderQuery.Verb, key);
        await using var brokerSubscription = await connection.SubscribeCoreAsync<byte[]>(brokerSubject.ToString(), cancellationToken: token);
        var store = new BrokerOrderReadStore(); var brokerContext = Substitute.For<IBrokerOrderQueryContext>();
        var tradeDb = Substitute.For<TomasAI.IFM.Application.Storage.TradeDb.ITradeDbContext>(); db.TradeDb.Returns(tradeDb);
        brokerContext.DbFactory.Returns(db);
        brokerContext.Store.Returns(store); brokerContext.Logger.Returns(NullLogger<BrokerOrderQueryActor>.Instance);
        brokerContext.ActorId.Returns(new ActorMailboxId(ActorType.Query, BrokerOrderQueryActor.ActorName));
        brokerContext.ReplyAsync(Arg.Any<ActorThreadId>(), Arg.Any<string>(), Arg.Any<ServiceResult<BrokerOrderDefinition>>())
            .Returns(call => message.ReplyAsync(call.Arg<ServiceResult<BrokerOrderDefinition>>(),
                serializer: NatsMessagePackSerializer<ServiceResult<BrokerOrderDefinition>>.Default, cancellationToken: token));
        var brokerActor = new BrokerOrderQueryActor(brokerContext); var component = Guid.NewGuid();
        var brokerOrder = new BrokerOrderDefinition { Id = new(new(new(101,703,4401),Guid.NewGuid()),component), BrokerRevision = 1,
            Order = new() { Components = [new() { ComponentId=component, TickIncrement=.05m, MinimumSignedNetDebitLimit=-10,MaximumSignedNetDebitLimit=0 }] } };
        await connection.PingAsync(token);
        foreach (var (status, terminal, enabled) in new[] { (BrokerOrderStatus.Dispatched,false,true), (BrokerOrderStatus.Working,false,true),
            (BrokerOrderStatus.CancelPending,false,false), (BrokerOrderStatus.Cancelled,false,false), (BrokerOrderStatus.PartiallyFilled,false,true),
            (BrokerOrderStatus.Working,true,false) })
        {
            store.Set(brokerOrder with { Status=status, CanUpdate=true, CanCancel=true });
            tradeDb.GetOrderExecutionAsync(brokerOrder.Id.Execution.TradeOrder, brokerOrder.Id.Execution.ExecutionAttemptId, Arg.Any<CancellationToken>())
                .Returns(new OrderExecutionDefinition { TradeOrderId=brokerOrder.Id.Execution.TradeOrder,
                    ExecutionAttemptId=brokerOrder.Id.Execution.ExecutionAttemptId, Status=terminal?OrderExecutionStatus.Filled:OrderExecutionStatus.Submitted });
            var query = new GetBrokerOrderQuery { Subject=brokerSubject, BrokerOrderId=brokerOrder.Id };
            var pending = connection.RequestAsync<GetBrokerOrderQuery, ServiceResult<BrokerOrderDefinition>>(brokerSubject.ToString(),query,
                requestSerializer:NatsMessagePackSerializer<GetBrokerOrderQuery>.Default,
                replySerializer:NatsMessagePackSerializer<ServiceResult<BrokerOrderDefinition>>.Default,cancellationToken:token).AsTask();
            message=await brokerSubscription.Msgs.ReadAsync(token); using var inbound=new NatsActorMessage(message);
            await brokerActor.HandleMessageAsync(inbound,brokerSubject.ThreadId,token);
            var result=(await pending).Data!; Assert.True(result.Success,result.ErrorMessage);
            Assert.Equal(enabled,result.Value!.CanUpdate); Assert.Equal(enabled,result.Value.CanCancel);
        }
    }
}
