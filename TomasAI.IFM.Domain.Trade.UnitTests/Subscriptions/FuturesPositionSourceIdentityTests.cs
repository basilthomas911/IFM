using MessagePack;
using TomasAI.IFM.Domain.Trade.Futures.Position.Command;
using TomasAI.IFM.Domain.Trade.Futures.Position.Command.Model;
using TomasAI.IFM.Domain.Trade.Futures.Position.Command.State;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Futures.Position;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Subscriptions;

public sealed class FuturesPositionSourceIdentityTests
{
    static readonly DateTime At=new(2026,11,4,14,33,0,DateTimeKind.Utc);
    static OpenFuturesPositionCommand Opening()
    {
        var leg=Guid.NewGuid();var trade=new EstablishedTradeDefinition { Id=new(101,701,1,1),
            StrategyKind=TradeStrategyKind.FuturesOutright,Status=EstablishedTradeStatus.Open,EstablishedAtUtc=At,
            Legs=[new() { TradeLegId=leg,ContractId="ES20261218",SignedQuantity=1,CashMultiplier=50 }],
            OriginalFills=[new() { ExecutionFillId=Guid.NewGuid(),ExecutionAttemptId=Guid.NewGuid(),ComponentId=Guid.NewGuid(),
                ExternalExecutionId="synthetic-open",TradeLegId=leg,ContractId="ES20261218",SignedQuantity=1,Price=6002.25m,FilledAtUtc=At }] };
        var id=StrategyPositionId.Create(trade.Id,TradeStrategyKind.FuturesOutright);
        return new() { CommandId=Guid.NewGuid(),EntityId=id,Trade=trade,EffectiveAtUtc=At,
            Subject=new(ActorType.Command,"FuturesTradePosition",OpenFuturesPositionCommand.Verb,id.Format()) };
    }

    [Fact]
    public void Actual_open_and_close_factories_emit_stable_nonempty_distinct_source_ids()
    {
        var command=Opening();var first=new FuturesPositionCommandState();var retry=new FuturesPositionCommandState();
        Assert.True(command.Execute(first).Success);Assert.True(command.Execute(retry).Success);
        var opened=Assert.Single(first.Events.OfType<FuturesPositionChangedEvent>());
        Assert.NotEqual(Guid.Empty,opened.Id);Assert.Equal(opened.Id,Assert.Single(retry.Events.OfType<FuturesPositionChangedEvent>()).Id);
        var close=new CloseFuturesPositionCommand { CommandId=Guid.NewGuid(),EntityId=command.EntityId,EffectiveAtUtc=At.AddMinutes(1),
            ClosingFills=[command.Trade.OriginalFills[0] with { ExecutionFillId=Guid.NewGuid(),ExecutionAttemptId=Guid.NewGuid(),
                ExternalExecutionId="synthetic-close",SignedQuantity=-1,Price=6009.75m,FilledAtUtc=At.AddMinutes(1) }],
            Subject=new(ActorType.Command,"FuturesTradePosition",CloseFuturesPositionCommand.Verb,command.EntityId.Format()) };
        var firstClose=close.Execute(first);var retryClose=close.Execute(retry);
        Assert.True(firstClose.Success,firstClose.ErrorMessage);Assert.True(retryClose.Success,retryClose.ErrorMessage);
        var closed=first.Events.OfType<FuturesPositionChangedEvent>().Last();
        Assert.NotEqual(Guid.Empty,closed.Id);Assert.NotEqual(opened.Id,closed.Id);
        Assert.Equal(closed.Id,retry.Events.OfType<FuturesPositionChangedEvent>().Last().Id);
        Assert.False(closed.State.IsOpen);
    }

    [Fact]
    public void Identity_distinguishes_command_role_position_and_sequence_without_rewriting_legacy_events()
    {
        var command=Opening();var state=new FuturesPositionCommandState();Assert.True(command.Execute(state).Success);
        var source=Assert.Single(state.Events.OfType<FuturesPositionChangedEvent>());var snapshot=source.State;
        var identities=new[] { source.Id,
            FuturesPositionSourceIdentity.Create(command with { CommandId=Guid.NewGuid() },snapshot),
            FuturesPositionSourceIdentity.Create(new CloseFuturesPositionCommand { CommandId=command.CommandId,EntityId=command.EntityId },snapshot),
            FuturesPositionSourceIdentity.Create(command with { EntityId=StrategyPositionId.Create(new(101,701,1,2),TradeStrategyKind.FuturesOutright) },snapshot),
            FuturesPositionSourceIdentity.Create(command,snapshot with { PositionSequence=snapshot.PositionSequence+1 }) };
        Assert.Equal(identities.Length,identities.Distinct().Count());Assert.DoesNotContain(Guid.Empty,identities);
        var legacy=source with { Id=Guid.Empty };var bytes=MessagePackSerializer.Serialize(legacy);
        var replay=MessagePackSerializer.Deserialize<FuturesPositionChangedEvent>(bytes);var restored=new FuturesPositionCommandState();
        Assert.True(restored.Apply(replay,addEvent:false));Assert.Equal(Guid.Empty,replay.Id);
        Assert.Equal(bytes,MessagePackSerializer.Serialize(replay));
        Assert.Equal(MessagePackSerializer.Serialize(snapshot),MessagePackSerializer.Serialize(restored.PositionSnapshot));
    }
}
