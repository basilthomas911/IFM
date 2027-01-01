using MessagePack;
using TomasAI.IFM.Application.MarketData.Storage;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;

namespace TomasAI.IFM.Application.MarketData.UnitTests;

public sealed class RawFuturesFileBatchStoreTests:IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"ifm-sf05-batches-"+Guid.NewGuid().ToString("N"));
    static RawFuturesStorageBatch Batch()=>new(Guid.NewGuid(),48,[new(1,Guid.NewGuid(),1,[1,2,3])]);
    [Fact]
    public async Task DurableOriginalBinaryBytesRestartAndDuplicate()
    {
        var batch=Batch();var wire=MessagePackSerializer.Serialize(batch);var store=new RawFuturesFileBatchStore(root);
        await store.SaveAsync(wire,batch);await store.SaveAsync(wire,batch);
        var path=Assert.Single(Directory.GetFiles(root,"*.rawbatch"));Assert.Equal(wire,await File.ReadAllBytesAsync(path));
        var restored=new List<RawFuturesStorageBatch>();await foreach(var row in new RawFuturesFileBatchStore(root).ReadAllAsync())restored.Add(row);
        var actual=Assert.Single(restored);Assert.Equal(batch.SourceEpoch,actual.SourceEpoch);Assert.Equal(batch.Records[0].Payload,actual.Records[0].Payload);
    }
    [Fact]
    public async Task ConflictingDeliveryAndTypedWireMismatchAreRejected()
    {
        var batch=Batch();var wire=MessagePackSerializer.Serialize(batch);var store=new RawFuturesFileBatchStore(root);await store.SaveAsync(wire,batch);
        var changed=batch with{Records=[batch.Records[0] with{Payload=[9]}]};
        await Assert.ThrowsAsync<InvalidDataException>(()=>store.SaveAsync(wire,changed));
        await Assert.ThrowsAsync<InvalidDataException>(()=>store.SaveAsync(MessagePackSerializer.Serialize(changed),changed));
    }
    [Fact]
    public async Task PendingFilesAreNotHistoricalInputsAndDamagedPublicationFails()
    {
        Directory.CreateDirectory(root);await File.WriteAllBytesAsync(Path.Combine(root,"torn.rawbatch.pending"),[1]);
        var store=new RawFuturesFileBatchStore(root);var count=0;await foreach(var _ in store.ReadAllAsync())count++;Assert.Equal(0,count);
        var batch=Batch();await store.SaveAsync(MessagePackSerializer.Serialize(batch),batch);
        var path=Assert.Single(Directory.GetFiles(root,"*.rawbatch"));var bytes=await File.ReadAllBytesAsync(path);bytes[^1]^=1;await File.WriteAllBytesAsync(path,bytes);
        await Assert.ThrowsAsync<InvalidDataException>(async()=>{await foreach(var _ in store.ReadAllAsync()){} });
    }
    [Fact]
    public async Task ConcurrentProcessOwnerAndStartupBudgetBlockRatherThanSkip()
    {
        Directory.CreateDirectory(root);var batch=Batch();var wire=MessagePackSerializer.Serialize(batch);var store=new RawFuturesFileBatchStore(root);
        using(var owner=new FileStream(Path.Combine(root,".writer.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None))
            await Assert.ThrowsAsync<IOException>(()=>store.SaveAsync(wire,batch));
        await store.SaveAsync(wire,batch);var another=Batch();await store.SaveAsync(MessagePackSerializer.Serialize(another),another);
        await Assert.ThrowsAsync<InvalidDataException>(async()=>{await foreach(var _ in new RawFuturesFileBatchStore(root,1).ReadAllAsync()){} });
    }
    [Fact]
    public async Task FreeSpaceFloorBlocksPublicationAndAcknowledgmentButAllowsAlreadyDurableRetry()
    {
        var batch=Batch();var wire=MessagePackSerializer.Serialize(batch);var acknowledged=false;
        var blocked=new RawFuturesFileBatchStore(root,minimumFreeBytes:100,availableBytes:_=>100);
        await Assert.ThrowsAsync<IOException>(async()=>{await blocked.SaveAsync(wire,batch);acknowledged=true;});
        Assert.False(acknowledged);Assert.Empty(Directory.GetFiles(root,"*.rawbatch"));
        await new RawFuturesFileBatchStore(root,minimumFreeBytes:100,availableBytes:_=>100_000).SaveAsync(wire,batch);
        await blocked.SaveAsync(wire,batch);Assert.Single(Directory.GetFiles(root,"*.rawbatch"));
    }
    [Fact]
    public async Task RegroupedOverlappingRetryCannotChangeAnOriginalObservation()
    {
        var first=Batch();var store=new RawFuturesFileBatchStore(root);await store.SaveAsync(MessagePackSerializer.Serialize(first),first);
        var combined=first with{Records=[first.Records[0] with{Payload=[8]},first.Records[0] with{Ordinal=2}]};
        await Assert.ThrowsAsync<InvalidDataException>(()=>store.SaveAsync(MessagePackSerializer.Serialize(combined),combined));
        Assert.Single(Directory.GetFiles(root,"*.rawbatch"));
    }
    public void Dispose(){if(Directory.Exists(root))Directory.Delete(root,true);}
}
