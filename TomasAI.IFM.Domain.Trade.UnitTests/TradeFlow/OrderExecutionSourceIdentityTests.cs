using MessagePack;
using TomasAI.IFM.Domain.Trade.Order.Execution.Command;
using TomasAI.IFM.Domain.Trade.Order.Execution.Command.Model;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Order.Execution;

namespace TomasAI.IFM.Domain.Trade.UnitTests.TradeFlow;

public sealed class OrderExecutionSourceIdentityTests
{
    [Theory]
    [InlineData("Start")]
    [InlineData("Submit")]
    [InlineData("Accept")]
    [InlineData("Fill")]
    [InlineData("Cancel")]
    [InlineData("Reject")]
    [InlineData("Cost")]
    public void Every_execution_source_has_a_stable_nonempty_business_identity(string operation)
    {
        var id = new OrderExecutionId(new(101, 701, 3901), Guid.NewGuid());
        var commandId = Guid.NewGuid();
        var computed = OrderExecutionCompute.Accept(new() { TradeOrderId = id.TradeOrder, ExecutionAttemptId = id.ExecutionAttemptId });
        OrderExecutionChangedEvent Create() => operation switch
        {
            "Start" => new StartOrderExecutionCommand { CommandId = commandId, EntityId = id }.CreateOrderExecutionChangedEvent(computed),
            "Submit" => new SubmitOrderExecutionCommand { CommandId = commandId, EntityId = id }.CreateOrderExecutionChangedEvent(computed),
            "Accept" => new AcceptOrderExecutionCommand { CommandId = commandId, EntityId = id }.CreateOrderExecutionChangedEvent(computed),
            "Fill" => new AddOrderExecutionFillCommand { CommandId = commandId, EntityId = id }.CreateOrderExecutionChangedEvent(computed),
            "Cancel" => new CancelOrderExecutionCommand { CommandId = commandId, EntityId = id }.CreateOrderExecutionChangedEvent(computed),
            "Reject" => new RejectOrderExecutionCommand { CommandId = commandId, EntityId = id }.CreateOrderExecutionChangedEvent(computed),
            _ => new UpdateOrderExecutionFillCostCommand { CommandId = commandId, EntityId = id }.CreateOrderExecutionChangedEvent(computed)
        };
        var first = Create();
        Assert.NotEqual(Guid.Empty, first.Id);
        Assert.Equal(first.Id, Create().Id);
        Assert.Equal(first.Id, MessagePackSerializer.Deserialize<OrderExecutionChangedEvent>(MessagePackSerializer.Serialize(first)).Id);
        commandId = Guid.NewGuid();
        Assert.NotEqual(first.Id, Create().Id);
        var historical = first with { Id = Guid.Empty };
        Assert.Equal(Guid.Empty, MessagePackSerializer.Deserialize<OrderExecutionChangedEvent>(MessagePackSerializer.Serialize(historical)).Id);
    }
}
