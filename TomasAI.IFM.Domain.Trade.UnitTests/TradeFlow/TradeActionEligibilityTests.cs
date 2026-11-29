using MessagePack;
using NSubstitute;
using TomasAI.IFM.Domain.Trade.Order.Broker.Command.Model;
using TomasAI.IFM.Domain.Trade.Order.Broker.Query;
using TomasAI.IFM.Domain.Trade.Order.Broker.Query.Actor;
using TomasAI.IFM.Domain.Trade.Order.Broker.Query.Model;
using TomasAI.IFM.Domain.Trade.Order.Query.Model;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Order;
using TomasAI.IFM.Domain.Trade.Shared.Order.Broker;
using TomasAI.IFM.Domain.Portfolio.Shared.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;

namespace TomasAI.IFM.Domain.Trade.UnitTests.TradeFlow;

public sealed class TradeActionEligibilityTests
{
    static readonly Guid Component = Guid.NewGuid();
    static BrokerOrderDefinition Broker(BrokerOrderStatus status) => new()
    {
        Id = new(new(new(101, 703, 4401), Guid.NewGuid()), Component), Status = status, BrokerRevision = 1,
        Order = new() { Components = [new() { ComponentId = Component, TickIncrement = .05m,
            MinimumSignedNetDebitLimit = -10, MaximumSignedNetDebitLimit = 0 }] }
    };

    [Theory]
    [InlineData(BrokerOrderStatus.Dispatched, true)]
    [InlineData(BrokerOrderStatus.Working, true)]
    [InlineData(BrokerOrderStatus.PartiallyFilled, true)]
    [InlineData(BrokerOrderStatus.Filled, false)]
    [InlineData(BrokerOrderStatus.Cancelled, false)]
    [InlineData(BrokerOrderStatus.Rejected, false)]
    [InlineData(BrokerOrderStatus.CancelPending, false)]
    [InlineData(BrokerOrderStatus.UpdatePending, false)]
    [InlineData(BrokerOrderStatus.OutcomeUnknown, false)]
    public void Broker_capabilities_match_authoritative_mutation_guards(BrokerOrderStatus status, bool expected)
    {
        var order = BrokerOrderActionPolicy.ForRead(Broker(status));
        Assert.Equal(expected, order.CanCancel); Assert.Equal(expected, order.CanUpdate);
        Assert.Equal(expected, order.CancelDisabledReason is null);
        Assert.Equal(expected, order.UpdateDisabledReason is null);
        Assert.False(BrokerOrderActionPolicy.ForRead(order with { PendingMutation = BrokerMutationKind.Cancel }).CanCancel);
        Assert.False(BrokerOrderActionPolicy.ForRead(order with { BrokerRevision = 0 }).CanUpdate);
    }

    [Fact]
    public void Cancel_does_not_require_a_price_envelope_and_untrusted_flags_cannot_override_state()
    {
        var order = Broker(BrokerOrderStatus.Working) with { Order = new() };
        var result = BrokerOrderActionPolicy.ForRead(order);
        Assert.True(result.CanCancel); Assert.False(result.CanUpdate);
        Assert.False(BrokerOrderActionPolicy.ForRead(order with { Status = BrokerOrderStatus.Filled, CanCancel = true }).CanCancel);
    }

    [Theory]
    [InlineData(OrderExecutionStatus.Filled)] [InlineData(OrderExecutionStatus.Cancelled)] [InlineData(OrderExecutionStatus.Rejected)]
    public void Terminal_execution_disables_both_actions_even_when_broker_projection_still_says_working(OrderExecutionStatus status)
    {
        var order = Broker(BrokerOrderStatus.Working);
        var result = BrokerOrderActionPolicy.ForRead(order, new() { TradeOrderId = order.Id.Execution.TradeOrder,
            ExecutionAttemptId = order.Id.Execution.ExecutionAttemptId, Status = status });
        Assert.False(result.CanCancel); Assert.False(result.CanUpdate);
        Assert.Equal("The execution attempt is terminal.", result.CancelDisabledReason);
    }

    [Fact]
    public async Task Broker_single_and_list_queries_recompute_flags_after_projection_changes()
    {
        var store = new BrokerOrderReadStore(); var order = Broker(BrokerOrderStatus.Dispatched); store.Set(order);
        var context = Substitute.For<IBrokerOrderQueryContext>(); context.Store.Returns(store);
        foreach (var status in new[] { BrokerOrderStatus.Dispatched, BrokerOrderStatus.Cancelled })
        {
            store.Set(order with { Status = status, CanCancel = true, CanUpdate = true });
            var detail = await new GetBrokerOrderQuery { BrokerOrderId = order.Id }.ExecuteAsync(context, default);
            var list = await new GetBrokerOrdersForTradeOrderQuery { TradeOrderId = order.Id.Execution.TradeOrder }.ExecuteAsync(context, default);
            var expected = status == BrokerOrderStatus.Dispatched;
            Assert.Equal(expected, detail.Value!.CanCancel);
            Assert.Equal(expected, list.Value![0].CanUpdate);
            var wire = MessagePackSerializer.Serialize(detail.Value);
            Assert.Equal(expected, MessagePackSerializer.Deserialize<BrokerOrderDefinition>(wire).CanCancel);
        }
    }

    static TradeOrderPreviewRequest Draft => new(7, [new("ESZ6", 1, 1, null, false, true, null, null, null, null, 50)],
        1, 6050.25m, .25m, 6050, "FuturesOutright", 101, 703, 4401, 4701, 4, "Emulator");
    static FundOrderProjectionReadModel SetupOrder => new() { PortfolioId = 101, FundId = 703, OrderId = 4401,
        AggregateVersion = 4, Origin = CompositionOrigin.ManualUi, Status = "Draft" };
    static FundOrderTradeProjectionReadModel SetupTrade => new() { PortfolioId = 101, FundId = 703, OrderId = 4401, TradeId = 4701,
        AggregateVersion = 4, PrimaryTrade = true, TradeState = "NewTrade", TradeType = "FuturesOutright" };
    static MarketSessionReadModel Session => new() { OperationalValueDate = new(2026, 11, 27), ActiveValueDate = new(2026, 11, 27),
        SessionStartUtc = DateTime.UtcNow.AddHours(-1), SessionEndUtc = DateTime.UtcNow.AddHours(1), NextTransitionUtc = DateTime.UtcNow.AddHours(1),
        Revision = 1, AsOfUtc = DateTime.UtcNow, State = FuturesMarketState.LiveTrading };

    [Theory]
    [InlineData("NewTrade", true)] [InlineData("OrderCancelled", false)] [InlineData("OrderSubmitted", false)]
    [InlineData("Open", false)] [InlineData("Closed", false)]
    public void Submit_uses_committed_setup_state_and_version(string state, bool expected)
    {
        var result = TradeOrderSubmitPolicy.Apply(Draft, TradeOrderPreviewCompute.Create(Draft), SetupOrder,
            SetupTrade with { TradeState = state }, null, Session, false);
        Assert.Equal(expected, result.CanSubmit);
        Assert.Equal(expected, result.SubmitDisabledReason is null);
        Assert.False(TradeOrderSubmitPolicy.Apply(Draft with { SetupTradeVersion = 3 }, result, SetupOrder, SetupTrade, null, Session, false).CanSubmit);
        Assert.False(TradeOrderSubmitPolicy.Apply(Draft with { FundId = 704 }, result, SetupOrder, SetupTrade, null, Session, false).CanSubmit);
    }

    [Fact]
    public void Session_and_draft_rules_are_backend_owned_and_fail_closed()
    {
        var preview = TradeOrderPreviewCompute.Create(Draft);
        Assert.True(preview.CanSubmit);
        Assert.False(TradeOrderPreviewCompute.Create(Draft with { SelectedLegs = [] }).CanSubmit);
        Assert.False(TradeOrderPreviewCompute.Create(Draft with { EnteredOrderPrice = 6050.23m }).CanSubmit);
        Assert.False(TradeOrderPreviewCompute.Create(Draft with { StrategyKind = "Unknown" }).CanSubmit);
        Assert.False(TradeOrderSubmitPolicy.Apply(Draft, preview, SetupOrder, SetupTrade, null, null, true).CanSubmit);
        var closed = Session with { State = FuturesMarketState.Closed, ActiveValueDate = null };
        Assert.False(TradeOrderSubmitPolicy.Apply(Draft, preview, SetupOrder, SetupTrade, null, closed, false).CanSubmit);
        Assert.True(TradeOrderSubmitPolicy.Apply(Draft, preview, SetupOrder, SetupTrade, null, closed, true).CanSubmit);
    }

    [Theory]
    [InlineData(0, 3, false)] [InlineData(1, 3, true)] [InlineData(3, 3, false)]
    public void Only_cancelled_partial_closes_allow_another_submission(int filled, int requested, bool expected)
    {
        var attempt = Guid.NewGuid();
        var trade = SetupTrade with { PrimaryTrade = false, TradeState = "OrderPartiallyFilled", ExecutionAttemptId = attempt, ExecutionOrderId = 9001 };
        var execution = new OrderExecutionDefinition { TradeOrderId = new(101, 703, 9001), ExecutionAttemptId = attempt,
            Status = OrderExecutionStatus.Cancelled, PositionType = TradeOrderPositionType.Closing,
            CumulativeFilledQuantity = filled, OrderQuantity = requested };
        var preview = TradeOrderPreviewCompute.Create(Draft);
        Assert.Equal(expected, TradeOrderSubmitPolicy.Apply(Draft, preview, SetupOrder, trade, execution, Session, false).CanSubmit);
        Assert.False(TradeOrderSubmitPolicy.Apply(Draft, preview, SetupOrder, trade,
            execution with { ExecutionAttemptId = Guid.NewGuid() }, Session, false).CanSubmit);
    }

    [Fact]
    public void Options_require_complete_quotes_multipliers_and_the_selected_strategy_shape()
    {
        var request = Draft with { StrategyKind = "VerticalSpread", TickIncrement = .05m, EnteredOrderPrice = -1.25m,
            SelectedLegs = [new("SC",-1,1,110,true,false,2,2.5m,null,null,50), new("LC",1,1,120,true,false,.5m,.75m,null,null,50)] };
        Assert.True(TradeOrderPreviewCompute.Create(request).CanSubmit);
        foreach (var kind in new[] { "PutCreditSpread", "PutDebitSpread", "CallCreditSpread", "CallDebitSpread" })
            Assert.True(TradeOrderPreviewCompute.Create(request with { StrategyKind = kind, SelectedLegs = request.SelectedLegs.Select(l => l with { IsCall = kind.StartsWith("Call", StringComparison.Ordinal) }).ToArray() }).CanSubmit);
        Assert.False(TradeOrderPreviewCompute.Create(request with { StrategyKind = "ShortIronCondor" }).CanSubmit);
        Assert.False(TradeOrderPreviewCompute.Create(request with { SelectedLegs = [request.SelectedLegs[0]] }).CanSubmit);
        foreach (var leg in new[] { request.SelectedLegs[0] with { Bid = null }, request.SelectedLegs[0] with { Bid = 0 },
            request.SelectedLegs[0] with { CashMultiplier = null }, request.SelectedLegs[0] with { Side = 1 } })
            Assert.False(TradeOrderPreviewCompute.Create(request with { SelectedLegs = [leg, request.SelectedLegs[1]] }).CanSubmit);
    }
}
