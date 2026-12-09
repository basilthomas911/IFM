using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Subscriptions;

/// <summary>Pure immutable closing-source matching; committed-evidence authentication is qualified separately.</summary>
public sealed class CanonicalSubscriptionClosingDispositionTests
{
    static (OrderExecutionDefinition Creation, StrategyPositionId Target) Fixture()
    {
        var at=new DateTime(2026,11,4,14,34,0,DateTimeKind.Utc);
        var id=new OrderExecutionId(new(101,701,2),Guid.NewGuid());
        var target=StrategyPositionId.Create(new(101,701,1,1),TradeStrategyKind.FuturesOutright);
        var order=new TradeOrderDefinition { Id=id.TradeOrder,Revision=4,Status=TradeOrderStatus.Executing,
            PositionType=TradeOrderPositionType.Closing,TargetPositionId=target,BoundExecutionAttemptId=id.ExecutionAttemptId,
            BoundExecutionChannel=ExecutionChannel.Broker,ExecutionBoundAtUtc=at,RequiredCapital=25000,
            Components=[new() { ComponentId=Guid.NewGuid(),ReservedTradeId=1,StrategyKind=TradeStrategyKind.FuturesOutright,
                Legs=[new() { TradeLegId=Guid.NewGuid(),ContractId="ES20261218",SignedQuantity=-1,CashMultiplier=50 }] }] };
        return (new() { TradeOrderId=id.TradeOrder,ExecutionAttemptId=id.ExecutionAttemptId,OrderRevision=4,
            PositionType=TradeOrderPositionType.Closing,TargetPositionId=target,Channel=ExecutionChannel.Broker,
            Status=OrderExecutionStatus.Pending,StartedAtUtc=at,Order=order,Components=order.Components },target);
    }

    [Theory]
    [InlineData(OrderExecutionStatus.Pending)]
    [InlineData(OrderExecutionStatus.Submitted)]
    [InlineData(OrderExecutionStatus.PartiallyFilled)]
    [InlineData(OrderExecutionStatus.Filled)]
    [InlineData(OrderExecutionStatus.Cancelled)]
    [InlineData(OrderExecutionStatus.Rejected)]
    [InlineData(OrderExecutionStatus.Reconciled)]
    public void Exact_closing_owner_lifecycle_and_retry_keep_the_original_immutable_binding(OrderExecutionStatus status)
    {
        var f=Fixture();var current=f.Creation with { Status=status };
        Assert.True(CanonicalSubscriptionOwnershipVerifier.MatchesClosingExecution(f.Creation,current,f.Target));
        Assert.True(CanonicalSubscriptionOwnershipVerifier.MatchesClosingExecution(f.Creation,current,f.Target));
        Assert.Equal(OrderExecutionStatus.Pending,f.Creation.Status);
    }

    [Fact]
    public void Foreign_target_channel_revision_or_changed_order_components_cannot_claim_the_disposition()
    {
        var f=Fixture();var e=f.Creation;
        var other=StrategyPositionId.Create(new(101,701,1,2),TradeStrategyKind.FuturesOutright);
        foreach(var changed in new[] {
            e with { TargetPositionId=other },e with { ExecutionAttemptId=Guid.NewGuid() },
            e with { PositionType=TradeOrderPositionType.Opening },e with { Channel=ExecutionChannel.Manual },
            e with { StartedAtUtc=e.StartedAtUtc.AddTicks(1) },e with { OrderRevision=5 },
            e with { Order=e.Order with { RequiredCapital=25001 } },
            e with { Order=e.Order with { BoundExecutionAttemptId=Guid.NewGuid() } },
            e with { Order=e.Order with { BoundExecutionChannel=ExecutionChannel.Manual } },
            e with { Order=e.Order with { ExecutionBoundAtUtc=DateTime.SpecifyKind(e.StartedAtUtc,DateTimeKind.Unspecified) } },
            e with { Components=[] },e with { Order=e.Order with { Components=[] } }
        }) Assert.False(CanonicalSubscriptionOwnershipVerifier.MatchesClosingExecution(e,changed,f.Target));
        Assert.False(CanonicalSubscriptionOwnershipVerifier.MatchesClosingExecution(e,e,other));
        Assert.False(CanonicalSubscriptionOwnershipVerifier.MatchesClosingExecution(e with { Status=OrderExecutionStatus.Filled },e,f.Target));
    }
}
