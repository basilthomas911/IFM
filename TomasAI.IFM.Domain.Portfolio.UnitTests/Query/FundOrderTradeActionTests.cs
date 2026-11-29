using NSubstitute;
using TomasAI.IFM.Application.Storage.PortfolioDb;
using TomasAI.IFM.Domain.Portfolio.Fund;
using TomasAI.IFM.Domain.Portfolio.Operations;
using TomasAI.IFM.Domain.Portfolio.Query;
using TomasAI.IFM.Domain.Portfolio.Shared.Common;
using TomasAI.IFM.Domain.Portfolio.Shared.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.ViewModels;
using TomasAI.IFM.Domain.Portfolio.Workflow;

namespace TomasAI.IFM.Domain.Portfolio.UnitTests.Query;

public sealed class FundOrderTradeActionTests
{
    static FundOrderProjectionReadModel Order => new() { PortfolioId = 101, FundId = 703, OrderId = 4401,
        Status = "Cancelled", Origin = CompositionOrigin.ManualUi, AggregateVersion = 9 };
    static FundOrderTradeProjectionReadModel Trade => new() { PortfolioId = 101, FundId = 703, OrderId = 4401,
        TradeId = 4701, TradeState = "OrderCancelled", PrimaryTrade = true, AggregateVersion = 9 };

    [Theory]
    [InlineData("NewTrade", true)] [InlineData("Rejected", true)] [InlineData("OrderCancelled", true)]
    [InlineData("OrderSubmitted", false)] [InlineData("OrderPlaced", false)] [InlineData("OrderPartiallyFilled", false)]
    [InlineData("OrderFilled", false)] [InlineData("Open", false)] [InlineData("Closed", false)]
    public void Removal_requires_settled_no_fill_evidence_even_when_execution_ids_are_zero(string state, bool allowed)
    {
        var trade = Trade with { TradeState = state };
        var result = FundOrderActionPolicy.Evaluate(101, 703, Order, [trade], 4701);
        Assert.Equal(allowed, result.Actions["canRemoveTrade"].Enabled);
        Assert.Equal(allowed, result.Actions["canRemoveTrade"].Reason is null);
    }

    [Theory]
    [InlineData(10, 0, false)] [InlineData(0, 20, false)] [InlineData(0, 0, true)]
    public void Cancellation_label_cannot_hide_active_bindings_or_a_trade_date(int order, int trade, bool dated)
    {
        var row = Trade with { ExecutionOrderId = order, ExecutionTradeId = trade, TradeDate = dated ? new(2026, 11, 27) : null };
        Assert.NotNull(FundOrderActionPolicy.RemoveTradeReason(Order, [row], row));
    }

    [Fact]
    public void Unfilled_closing_draft_can_be_removed_without_removing_its_established_opening()
    {
        var order = Order with { Status = "Opened" };
        var opening = Trade with { TradeState = "Open", ExecutionTradeId = 80, TradeDate = new(2026, 11, 27) };
        var closing = Trade with { TradeId = 4702, PrimaryTrade = false, TradeState = "NewTrade" };
        Assert.Null(FundOrderActionPolicy.RemoveTradeReason(order, [opening, closing], closing));
        Assert.NotNull(FundOrderActionPolicy.RemoveTradeReason(order, [opening, closing], opening));
    }

    [Fact]
    public void Automated_orders_and_unsettled_orders_are_not_mutable()
    {
        Assert.NotNull(FundOrderActionPolicy.RemoveTradeReason(Order with { Origin = CompositionOrigin.StrategyWorkflow }, [Trade], Trade));
        Assert.NotNull(FundOrderActionPolicy.RemoveTradeReason(Order with { Status = "Opening" }, [Trade], Trade));
    }

    static (PortfolioQueryService Service, IPortfolioDbReadContext Db) Service(bool mutations = true)
    {
        var db = Substitute.For<IPortfolioDbReadContext>();
        db.GetFundAsync(703, Arg.Any<CancellationToken>()).Returns(new FundMandateReadModel { PortfolioId = 101, FundId = 703 });
        db.GetOrderAsync(4401, Arg.Any<CancellationToken>()).Returns(Order);
        db.GetOrderTradesAsync(4401, 3, Arg.Any<CancellationToken>()).Returns(new[] { Trade });
        return (new(db, new PortfolioFundStrategyResolver(), operationalGuard: new PortfolioOperationalGuard(new() { MutationsEnabled = mutations })), db);
    }

    [Fact]
    public async Task Cancelled_4701_gets_enabled_remove_and_revision_bound_reasons_for_other_actions()
    {
        var (service, _) = Service();
        var result = await service.GetOrderTradeActionsAsync(101, 703, 4401, 4701, PortfolioAccessContext.Administrator("test"));
        Assert.True(result.Success);
        Assert.True(result.Value!.Actions["canRemoveTrade"].Enabled);
        Assert.False(result.Value.Actions["canChangeTrade"].Enabled);
        Assert.False(result.Value.Actions["canLoadTrade"].Enabled);
        Assert.Equal(9, result.Value.OrderVersion); Assert.Equal(9, result.Value.TradeVersion);
    }

    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task Reader_or_operational_rollback_cannot_enable_mutation(bool reader)
    {
        var (service, _) = Service(mutations: reader);
        var result = await service.GetOrderTradeActionsAsync(101, 703, 4401, 4701,
            reader ? PortfolioAccessContext.Reader("test") : PortfolioAccessContext.Administrator("test"));
        Assert.True(result.Success);
        Assert.All(result.Value!.Actions.Where(x => x.Key != "canLoadTrade"), x => { Assert.False(x.Value.Enabled); Assert.NotEmpty(x.Value.Reason!); });
    }

    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task Future_projection_versions_or_cross_order_trades_fail_closed(bool stale)
    {
        var (service, db) = Service();
        db.GetOrderTradesAsync(4401, 3, Arg.Any<CancellationToken>()).Returns(new[] {
            stale ? Trade with { AggregateVersion = 10 } : Trade with { OrderId = 1 } });
        var result = await service.GetOrderTradeActionsAsync(101, 703, 4401, 4701, PortfolioAccessContext.Administrator("test"));
        Assert.False(result.Success);
    }

    [Fact]
    public async Task Unchanged_trade_can_precede_the_current_order_revision()
    {
        var (service, db) = Service();
        db.GetOrderTradesAsync(4401, 3, Arg.Any<CancellationToken>()).Returns(new[] { Trade with { AggregateVersion = 8 } });
        var result = await service.GetOrderTradeActionsAsync(101, 703, 4401, 4701, PortfolioAccessContext.Administrator("test"));
        Assert.True(result.Success); Assert.Equal(8, result.Value!.TradeVersion); Assert.Equal(9, result.Value.OrderVersion);
        Assert.True(result.Value.Actions["canRemoveTrade"].Enabled);
    }
}
