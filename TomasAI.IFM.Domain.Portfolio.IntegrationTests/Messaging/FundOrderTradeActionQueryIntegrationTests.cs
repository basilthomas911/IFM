using Microsoft.Extensions.Logging.Abstractions;
using NATS.Client.Core;
using NSubstitute;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.PortfolioDb;
using TomasAI.IFM.Domain.Portfolio.Fund.Query.Actor;
using TomasAI.IFM.Domain.Portfolio.Operations;
using TomasAI.IFM.Domain.Portfolio.Shared.Common;
using TomasAI.IFM.Domain.Portfolio.Shared.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.Queries;
using TomasAI.IFM.Domain.Portfolio.Shared.ViewModels;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Serializers;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Portfolio.IntegrationTests.Messaging;

/// <summary>Real NATS/MessagePack, actual query actor and policy; projection inputs are isolated fixtures.</summary>
public sealed class FundOrderTradeActionQueryIntegrationTests
{
    [PortfolioEnvironmentFact("IFM_TRADE_ACTION_TEST_NATS_URL")]
    public async Task Selected_trade_actions_round_trip_through_the_owning_query_actor_and_follow_execution_refresh()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        var url = Environment.GetEnvironmentVariable("IFM_TRADE_ACTION_TEST_NATS_URL")!;
        // Never silently use the application's broker: wildcard production subscribers must not receive fixtures.
        Assert.NotEqual(4222, new Uri(url).Port);
        await using var broker = new NatsConnection(new NatsOpts { Url = url });
        await broker.ConnectAsync();
        var key = Guid.NewGuid().ToString("N");
        var subject = new ActorSubject(ActorType.Query, GetFundOrderTradeActionsQuery.Actor, GetFundOrderTradeActionsQuery.Verb, key);
        await using var subscription = await broker.SubscribeCoreAsync<byte[]>(subject.ToString(), cancellationToken: token);
        await broker.PingAsync(token);
        var db = Substitute.For<IPortfolioDbContext>();
        var factory = Substitute.For<IDbContextFactory>(); factory.PortfolioDb.Returns(db);
        db.GetFundAsync(703, Arg.Any<CancellationToken>()).Returns(new FundMandateReadModel { PortfolioId = 101, FundId = 703 });
        var context = Substitute.For<IQueryActorContext<PortfolioFundQueryActor>>();
        context.ActorId.Returns(new ActorMailboxId(ActorType.Query, PortfolioFundQueryActor.ActorName));
        NatsMsg<byte[]> message = default;
        context.ReplyAsync(Arg.Any<ActorThreadId>(), Arg.Any<string>(), Arg.Any<ServiceResult<FundOrderTradeActionsReadModel>>())
            .Returns(call => message.ReplyAsync(call.Arg<ServiceResult<FundOrderTradeActionsReadModel>>(),
                serializer: NatsMessagePackSerializer<ServiceResult<FundOrderTradeActionsReadModel>>.Default, cancellationToken: token));
        var actor = new PortfolioFundQueryActor(context, factory, new PortfolioOperationalGuard(new()), NullLogger<PortfolioFundQueryActor>.Instance);
        var version = 1;
        foreach (var (state, allowed) in new[] { ("OrderSubmitted", false), ("OrderCancelled", true), ("OrderPartiallyFilled", false), ("Open", false), ("Rejected", true) })
        {
            var order = new FundOrderProjectionReadModel { PortfolioId = 101, FundId = 703, OrderId = 4401,
                Origin = CompositionOrigin.ManualUi, Status = "Cancelled", AggregateVersion = ++version };
            db.GetOrderAsync(4401, Arg.Any<CancellationToken>()).Returns(order);
            db.GetOrderTradesAsync(4401, 3, Arg.Any<CancellationToken>()).Returns(new[] {
                new FundOrderTradeProjectionReadModel { PortfolioId = 101, FundId = 703, OrderId = 4401, TradeId = 4701,
                    PrimaryTrade = true, TradeState = state, AggregateVersion = version } });
            var query = new GetFundOrderTradeActionsQuery { Subject = subject, EntityId = new(key), PortfolioId = 101, FundId = 703,
                OrderId = 4401, TradeId = 4701, CorrelationId = Guid.NewGuid(), RequestedOnUtc = DateTime.UtcNow,
                Access = PortfolioAccessContext.Administrator("integration") };
            var pending = broker.RequestAsync<GetFundOrderTradeActionsQuery, ServiceResult<FundOrderTradeActionsReadModel>>(
                subject.ToString(), query, requestSerializer: NatsMessagePackSerializer<GetFundOrderTradeActionsQuery>.Default,
                replySerializer: NatsMessagePackSerializer<ServiceResult<FundOrderTradeActionsReadModel>>.Default, cancellationToken: token).AsTask();
            message = await subscription.Msgs.ReadAsync(token);
            using var inbound = new NatsActorMessage(message);
            await actor.HandleMessageAsync(inbound, subject.ThreadId, token);
            var result = (await pending).Data!;
            Assert.True(result.Success, result.ErrorMessage);
            Assert.Equal(4701, result.Value!.TradeId); Assert.Equal(version, result.Value.OrderVersion);
            Assert.Equal(allowed, result.Value.Actions["canRemoveTrade"].Enabled);
            Assert.Equal(allowed, result.Value.Actions["canRemoveTrade"].Reason is null);
        }
    }
}
