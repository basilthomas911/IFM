using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Execution;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Subscriptions;

public sealed class CanonicalSubscriptionBoundOrderTests
{
    static readonly DateTime At=new(2026,11,4,14,33,0,DateTimeKind.Utc);
    static (StrategyExecutionHandoffDefinition Accepted,OrderExecutionDefinition Execution) Fixture()
    {
        var id=new OrderExecutionId(new(101,701,1),Guid.NewGuid());
        var order=new TradeOrderDefinition { Id=id.TradeOrder,Revision=7,Status=TradeOrderStatus.Approved,
            RequiredCapital=25000,MaximumLoss=527,BrokerEnvironment=BrokerEnvironment.Emulator,
            BrokerAccountAlias="SYNTHETIC-COMPONENT",PositionType=TradeOrderPositionType.Opening,
            Components=[new() { ComponentId=Guid.NewGuid(),ReservedTradeId=1,StrategyKind=TradeStrategyKind.FuturesOutright,
                SignedNetDebitLimit=6002.25m,TickIncrement=.25m,Legs=[new() { TradeLegId=Guid.NewGuid(),ContractId="ES20261218",SignedQuantity=1,CashMultiplier=50 }] }] };
        var accepted=new StrategyExecutionHandoffDefinition { Id=id,Order=order,ExecutionRequestedAtUtc=At };
        var bound=order with { Status=TradeOrderStatus.Executing,BoundExecutionAttemptId=id.ExecutionAttemptId,
            BoundExecutionChannel=ExecutionChannel.Broker,ExecutionBoundAtUtc=At };
        return (accepted,new() { TradeOrderId=id.TradeOrder,ExecutionAttemptId=id.ExecutionAttemptId,
            Channel=ExecutionChannel.Broker,OrderRevision=7,StartedAtUtc=At,Order=bound,Components=bound.Components });
    }

    [Fact]
    public void Normal_bound_order_matches_without_equating_approved_and_executing_hashes()
    {
        var f=Fixture();Assert.True(CanonicalSubscriptionOwnershipVerifier.MatchesBoundOrder(f.Accepted,f.Execution));
        Assert.Equal(TradeOrderStatus.Approved,f.Accepted.Order.Status);Assert.Null(f.Accepted.Order.BoundExecutionAttemptId);
        Assert.True(CanonicalSubscriptionOwnershipVerifier.MatchesBoundOrder(f.Accepted,f.Execution with { StartedAtUtc=At.AddTicks(1) }));
        Assert.True(CanonicalSubscriptionOwnershipVerifier.MatchesBoundOrder(f.Accepted with {
            ExecutionRequestedAtUtc=null,Authorization=new() { UpdatedAtUtc=At } },f.Execution));
    }

    [Fact]
    public void Foreign_binding_revision_time_and_immutable_fields_are_rejected()
    {
        var f=Fixture();var execution=f.Execution;
        var bad=new[] {
            execution with { ExecutionAttemptId=Guid.NewGuid() },
            execution with { Channel=ExecutionChannel.Manual },
            execution with { OrderRevision=8 },
            execution with { StartedAtUtc=At.AddTicks(-1) },
            execution with { StartedAtUtc=DateTime.SpecifyKind(At,DateTimeKind.Unspecified) },
            execution with { Order=execution.Order with { BoundExecutionAttemptId=Guid.NewGuid() } },
            execution with { Order=execution.Order with { BoundExecutionChannel=ExecutionChannel.Manual } },
            execution with { Order=execution.Order with { ExecutionBoundAtUtc=At.AddTicks(1) } },
            execution with { Order=execution.Order with { Revision=8 } },
            execution with { Order=execution.Order with { RequiredCapital=25001 } },
            execution with { Order=execution.Order with { DecisionEvidence=new() { Source="foreign-evidence" } } },
            execution with { Components=[] },
            execution with { Order=execution.Order with { Components=[] } }
        };
        foreach(var changed in bad)Assert.False(CanonicalSubscriptionOwnershipVerifier.MatchesBoundOrder(f.Accepted,changed));
        var nonUtc=DateTime.SpecifyKind(At,DateTimeKind.Unspecified);
        Assert.False(CanonicalSubscriptionOwnershipVerifier.MatchesBoundOrder(f.Accepted with { ExecutionRequestedAtUtc=nonUtc },
            execution with { StartedAtUtc=nonUtc,Order=execution.Order with { ExecutionBoundAtUtc=nonUtc } }));
        Assert.False(CanonicalSubscriptionOwnershipVerifier.MatchesBoundOrder(f.Accepted with { Order=f.Accepted.Order with { Revision=8 } },execution));
    }
}
