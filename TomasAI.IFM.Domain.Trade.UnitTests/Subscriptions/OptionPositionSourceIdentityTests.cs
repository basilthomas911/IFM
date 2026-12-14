using MessagePack;
using TomasAI.IFM.Domain.Trade.Futures.Option.Position.IronCondor.Command;
using TomasAI.IFM.Domain.Trade.Futures.Option.Position.VerticalSpread.Command;
using TomasAI.IFM.Domain.Trade.Futures.Option.Position.IronCondor.Command.State;
using TomasAI.IFM.Domain.Trade.Futures.Option.Position.VerticalSpread.Command.State;
using TomasAI.IFM.Domain.Trade.Futures.Option.Position.Model;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Futures.Option.Position;
using TomasAI.IFM.Domain.Trade.Shared.Trade.Position;
using TomasAI.IFM.Domain.Trade.Futures.Position.Model;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Subscriptions;

public sealed class OptionPositionSourceIdentityTests
{
    [Theory]
    [InlineData(TradeStrategyKind.IronCondor, 0)]
    [InlineData(TradeStrategyKind.IronCondor, 1)]
    [InlineData(TradeStrategyKind.IronCondor, 2)]
    [InlineData(TradeStrategyKind.IronCondor, 3)]
    [InlineData(TradeStrategyKind.IronCondor, 4)]
    [InlineData(TradeStrategyKind.IronCondor, 5)]
    [InlineData(TradeStrategyKind.VerticalSpread, 0)]
    [InlineData(TradeStrategyKind.VerticalSpread, 1)]
    [InlineData(TradeStrategyKind.VerticalSpread, 2)]
    [InlineData(TradeStrategyKind.VerticalSpread, 3)]
    [InlineData(TradeStrategyKind.VerticalSpread, 4)]
    [InlineData(TradeStrategyKind.VerticalSpread, 5)]
    public void Owning_factories_create_nonempty_retry_stable_source_ids(TradeStrategyKind kind, int operation)
    {
        var id=StrategyPositionId.Create(new(101,701,1,1),kind);var commandId=Guid.NewGuid();
        var snapshot=new StrategyPositionSnapshot { Id=id,StrategyKind=kind,PositionSequence=7 };
        var fact=Create(kind,operation,commandId,snapshot);
        Assert.NotEqual(Guid.Empty,fact.Id);
        Assert.Equal(fact.Id,Create(kind,operation,commandId,snapshot).Id);
        Assert.NotEqual(fact.Id,Create(kind,operation,Guid.NewGuid(),snapshot).Id);
        Assert.Equal(commandId,fact.CommandId);Assert.Equal(id,fact.EntityId);
        Assert.Same(snapshot,fact.PositionSnapshot);
    }

    [Theory]
    [InlineData(TradeStrategyKind.IronCondor)]
    [InlineData(TradeStrategyKind.VerticalSpread)]
    public void New_identity_distinguishes_position_kind_and_sequence_and_replay_preserves_legacy_bytes(TradeStrategyKind kind)
    {
        var id=StrategyPositionId.Create(new(101,701,1,1),kind);var commandId=Guid.NewGuid();
        var snapshot=new StrategyPositionSnapshot { Id=id,StrategyKind=kind,PositionSequence=7 };
        var command=new OpenIronCondorPositionCommand {CommandId=commandId,EntityId=id};
        var first=OptionPositionSourceIdentity.Create(command,snapshot);
        var otherId=StrategyPositionId.Create(new(101,701,1,2),kind);
        Assert.NotEqual(first,OptionPositionSourceIdentity.Create(command with {EntityId=otherId},snapshot));
        Assert.NotEqual(first,OptionPositionSourceIdentity.Create(command,snapshot with {PositionSequence=8}));
        Assert.NotEqual(first,OptionPositionSourceIdentity.Create(command,snapshot with {StrategyKind=TradeStrategyKind.FuturesOutright}));
        PositionChangedEvent legacy=kind==TradeStrategyKind.IronCondor
            ? new IronCondorPositionChangedEvent {Id=Guid.Empty,EntityId=id,PositionSnapshot=snapshot}
            : new VerticalSpreadPositionChangedEvent {Id=Guid.Empty,EntityId=id,PositionSnapshot=snapshot};
        var bytes=MessagePackSerializer.Serialize(legacy);
        var replay=MessagePackSerializer.Deserialize<PositionChangedEvent>(bytes);
        if(replay is IronCondorPositionChangedEvent iron) Assert.True(new IronCondorPositionCommandState().Apply(iron,addEvent:false));
        else Assert.True(new VerticalSpreadPositionCommandState().Apply((VerticalSpreadPositionChangedEvent)replay,addEvent:false));
        Assert.Equal(Guid.Empty,replay.Id);Assert.Equal(bytes,MessagePackSerializer.Serialize(replay));
    }

    [Theory]
    [InlineData(TradeStrategyKind.IronCondor)]
    [InlineData(TradeStrategyKind.VerticalSpread)]
    public void Legacy_publication_uses_committed_coordinates_without_mutating_the_original(TradeStrategyKind kind)
    {
        var id=StrategyPositionId.Create(new(101,701,1,1),kind);
        PositionChangedEvent source=kind==TradeStrategyKind.IronCondor
            ? new IronCondorPositionChangedEvent {EntityId=id,EventId=123,AggregateId="original",CommandId=Guid.NewGuid()}
            : new VerticalSpreadPositionChangedEvent {EntityId=id,EventId=123,AggregateId="original",CommandId=Guid.NewGuid()};
        var original=MessagePackSerializer.Serialize(source);
        var publication=PositionPublicationIdentity.ForProjection(source);
        Assert.NotEqual(Guid.Empty,publication.Id);
        Assert.Equal(publication.Id,PositionPublicationIdentity.ForProjection(source).Id);
        Assert.NotEqual(publication.Id,PositionPublicationIdentity.ForProjection(source with {EventId=124}).Id);
        Assert.Same(publication,PositionPublicationIdentity.ForProjection(publication));
        Assert.Same(source.PositionSnapshot,publication.PositionSnapshot);
        Assert.Equal(source.GetType(),publication.GetType());
        Assert.Equal(Guid.Empty,source.Id);Assert.Equal(original,MessagePackSerializer.Serialize(source));
        Assert.Throws<InvalidDataException>(()=>PositionPublicationIdentity.ForProjection(source with {EventId=0}));
    }

    static PositionChangedEvent Create(TradeStrategyKind kind,int operation,Guid commandId,StrategyPositionSnapshot snapshot)
    {
        var id=snapshot.Id;
        if(kind==TradeStrategyKind.IronCondor) return operation switch
        {
            0 => new OpenIronCondorPositionCommand {CommandId=commandId,EntityId=id}.CreateIronCondorPositionChangedEvent(snapshot),
            1 => new CloseIronCondorPositionCommand {CommandId=commandId,EntityId=id}.CreateIronCondorPositionChangedEvent(snapshot),
            2 => new CorrectIronCondorPositionBasisCommand {CommandId=commandId,EntityId=id}.CreateIronCondorPositionChangedEvent(snapshot),
            3 => new EndOfDayIronCondorPositionCommand {CommandId=commandId,EntityId=id}.CreateIronCondorPositionChangedEvent(snapshot),
            4 => new UpdateIronCondorPositionLegMarketPriceCommand {CommandId=commandId,EntityId=id}.CreateIronCondorPositionChangedEvent(snapshot),
            5 => new ChangeTradeLegDataCommand {CommandId=commandId,EntityId=id}.CreateIronCondorPositionChangedEvent(snapshot),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };
        return operation switch
        {
            0 => new OpenVerticalSpreadPositionCommand {CommandId=commandId,EntityId=id}.CreateVerticalSpreadPositionChangedEvent(snapshot),
            1 => new CloseVerticalSpreadPositionCommand {CommandId=commandId,EntityId=id}.CreateVerticalSpreadPositionChangedEvent(snapshot),
            2 => new CorrectVerticalSpreadPositionBasisCommand {CommandId=commandId,EntityId=id}.CreateVerticalSpreadPositionChangedEvent(snapshot),
            3 => new EndOfDayVerticalSpreadPositionCommand {CommandId=commandId,EntityId=id}.CreateVerticalSpreadPositionChangedEvent(snapshot),
            4 => new UpdateVerticalSpreadPositionLegMarketPriceCommand {CommandId=commandId,EntityId=id}.CreateVerticalSpreadPositionChangedEvent(snapshot),
            5 => new ChangeTradeLegDataCommand {CommandId=commandId,EntityId=id}.CreateVerticalSpreadPositionChangedEvent(snapshot),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };
    }
}
