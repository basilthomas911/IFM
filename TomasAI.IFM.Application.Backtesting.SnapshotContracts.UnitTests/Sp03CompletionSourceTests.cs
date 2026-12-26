using MessagePack;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Shared.EventModelActor;
public sealed class Sp03CompletionSourceTests
{
    [Fact]public void ConcreteCompletionFactoryAndMessagePackPreserveOriginalCursor()
    {
        var now=new DateTime(2026,11,4,14,33,0,DateTimeKind.Utc);
        var cursor=new FuturesItiSourceCursor("dataset",1,42,Guid.NewGuid(),1407,17,now,now.AddTicks(10));
        var original=new FuturesItiSignalGeneratedEvent{Id=Guid.NewGuid(),CommandId=Guid.NewGuid(),Subject=new ActorSubject(ActorType.Event,"FuturesItiSignalEvent","Generated","test"),SourceCursor=cursor,JournalSequence=81};
        var completion=Assert.IsType<FuturesItiSignalGeneratedCompleteEvent>(original.ToCompleteEvent<FuturesItiSignalGeneratedCompleteEvent,FuturesItiSignalEntityId>());
        Assert.Equal(cursor,completion.SourceCursor);Assert.Equal(81,completion.JournalSequence);
        var copy=MessagePackSerializer.Deserialize<FuturesItiSignalGeneratedCompleteEvent>(MessagePackSerializer.Serialize(completion));
        Assert.Equal(cursor,copy.SourceCursor);Assert.Equal(81,copy.JournalSequence);
        Assert.Equal(original.CommandId,copy.CommandId);Assert.Equal(original.Id,copy.Id);
    }
}
