using MessagePack;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Trade.Shared;

namespace TomasAI.IFM.Domain.Portfolio.UnitTests.Financial;

public sealed class ExecutionCapacityClosureTests
{
    static (OrderExecutionDefinition Open, OrderExecutionDefinition Close) Pair(int direction = 1)
    {
        var component = new TradeOrderComponentDefinition { ComponentId = Guid.NewGuid(), ReservedTradeId = 4,
            StrategyKind = TradeStrategyKind.FuturesOutright, Legs = [new() { TradeLegId = Guid.NewGuid(), ContractId = "ES20261218", SignedQuantity = direction }] };
        var order = new TradeOrderDefinition { Id = new(1, 2, 3), PositionType = TradeOrderPositionType.Opening,
            BrokerEnvironment = BrokerEnvironment.Emulator, StrategyWorkflowId = Guid.NewGuid(), Components = [component] };
        var open = new OrderExecutionDefinition { TradeOrderId = order.Id, ExecutionAttemptId = Guid.NewGuid(),
            Order = order, Components = order.Components, Status = OrderExecutionStatus.Filled, OrderQuantity = 1,
            CumulativeFilledQuantity = 1, PositionType = TradeOrderPositionType.Opening,
            Fills = [new() { ExecutionFillId = Guid.NewGuid(), ContractId = "ES20261218", SignedQuantity = direction }] };
        var position = StrategyPositionId.Create(new(1, 2, 3, 4), TradeStrategyKind.FuturesOutright);
        var closeOrder = order with { Id = new(1, 2, 5), StrategyWorkflowId = null, PositionType = TradeOrderPositionType.Closing, TargetPositionId = position };
        return (open, open with { TradeOrderId = closeOrder.Id, Order = closeOrder, ExecutionAttemptId = Guid.NewGuid(),
            PositionType = TradeOrderPositionType.Closing, TargetPositionId = position,
            Fills = [new() { ExecutionFillId = Guid.NewGuid(), ContractId = "ES20261218", SignedQuantity = -direction }] });
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void Full_long_or_short_close_releases_all_original_position_usage_once(int direction)
    {
        var (open, close) = Pair(direction);
        var outcome = ExecutionCapacityClosure.Create(close, open, Guid.NewGuid())!;
        var prior = new AcceptedExecutionCapacityFacts { SourceEventVersion = 10, Outcome = outcome with { ClosedUnits = 0, ClosingExecutionId = Guid.Empty } };
        var exposures = new[] { (CapacityMeasure.Margin, CapacityUnit.Usd, 5000m),
            (CapacityMeasure.GrossNotional, CapacityUnit.Usd, 300000m), (CapacityMeasure.GrossContracts, CapacityUnit.Contracts, 1m),
            (CapacityMeasure.PositionSlots, CapacityUnit.Positions, 1m) }.Select(value => new CapacityExposure {
                ScopeKind = CapacityScopeKind.Fund, ScopeKey = "2", Measure = value.Item1, Unit = value.Item2, Amount = value.Item3, MethodVersion = 1 }).ToArray();
        var accepted = ExecutionCapacityClosure.Complete(prior, outcome, 20, exposures);
        Assert.Equal(exposures.Select(value => -value.Amount), accepted.UsageDeltas.Select(value => value.Position));
        Assert.All(accepted.UsageDeltas, value => { Assert.Equal(0, value.Held); Assert.Equal(0, value.Working); });
        Assert.Equal(1, accepted.Outcome.ClosedUnits);
        Assert.Empty(ExecutionCapacityClosure.Complete(accepted, outcome, 20, exposures).UsageDeltas);
        Assert.Throws<InvalidOperationException>(() => ExecutionCapacityClosure.Complete(accepted,
            outcome with { ClosingExecutionId = Guid.NewGuid() }, 21, exposures));
        var restored = MessagePackSerializer.Deserialize<AcceptedExecutionCapacityFacts>(MessagePackSerializer.Serialize(accepted));
        Assert.Equal(accepted.Outcome, restored.Outcome); Assert.Equal(accepted.UsageDeltas, restored.UsageDeltas);
    }

    [Theory]
    [InlineData("same side")]
    [InlineData("wrong contract")]
    [InlineData("wrong position")]
    [InlineData("not filled")]
    [InlineData("wrong fund")]
    [InlineData("live broker")]
    public void Unqualified_close_cannot_release_accepted_capacity(string change)
    {
        var (open, close) = Pair();
        close = change switch {
            "same side" => close with { Fills = [close.Fills[0] with { SignedQuantity = 1 }] },
            "wrong contract" => close with { Fills = [close.Fills[0] with { ContractId = "NQ20261218" }] },
            "wrong position" => close with { TargetPositionId = StrategyPositionId.Create(new(1, 2, 3, 9), TradeStrategyKind.FuturesOutright) },
            "not filled" => close with { Status = OrderExecutionStatus.Submitted },
            "wrong fund" => close with { TradeOrderId = new(1, 9, 5) },
            _ => close with { Order = close.Order with { BrokerEnvironment = BrokerEnvironment.Live } }
        };
        Assert.Throws<InvalidOperationException>(() => ExecutionCapacityClosure.Create(close, open, Guid.NewGuid()));
    }

    [Fact]
    public void Historical_opening_outcome_hash_is_unchanged_when_appended_close_fields_are_absent()
    {
        var value = new ExecutionCapacityAdjustment { OrderId = 3, FundId = 2, ExecutionId = Guid.NewGuid(),
            SourceCommandId = Guid.NewGuid(), ExecutionHash = "original", ApprovedUnits = 1, FilledUnits = 1 };
        var historical = new { value.OrderId, value.FundId, value.ExecutionId, value.SourceCommandId, value.ExecutionHash,
            value.ApprovedUnits, value.FilledUnits, value.CancelledUnits, value.UnsubmittedExpiry };
        Assert.Equal(FinancialCanonicalHash.Compute(historical), FinancialCanonicalHash.Compute(value));
        var old = MessagePackSerializer.Serialize(new object[] { value.OrderId, value.FundId, value.ExecutionId,
            value.SourceCommandId, value.ExecutionHash, value.ApprovedUnits, value.FilledUnits, value.CancelledUnits, false });
        var decoded = MessagePackSerializer.Deserialize<ExecutionCapacityAdjustment>(old);
        Assert.Equal(0, decoded.ClosedUnits); Assert.Equal(Guid.Empty, decoded.ClosingExecutionId);
        Assert.Equal(value, decoded);
    }
}
