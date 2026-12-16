using NSubstitute;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.EsDaily;

public sealed class EsDailyExitFrameCursorTests
{
    static readonly EsDailySessionEntityId Id=new(Guid.NewGuid(),new(2026,11,4),"ES20261218","RawWithInitialBarCalibration.v1");
    static readonly Guid Epoch=Guid.NewGuid();
    static AggregateCheckpointRow Row(long revision,long previous=0,Guid? epoch=null) => new(revision,AggregateCheckpointRowKind.SourceEvent,0,
        new EventStreamReadModel { EventVersion=revision,StreamVersion=revision,EventTypeName=typeof(EsDailyFramesObservedEvent).AssemblyQualifiedName!,
            EventData=EventLogMessagePackCodec.Shared.Serialize(new EsDailyFramesObservedEvent {
                Id=Guid.NewGuid(),EntityId=Id,SourceEpoch=epoch??Epoch,PreviousOrdinal=previous,PreviousNs=previous*100,
                Frames=[new(previous+1,(previous+1)*100,6000,1,false,1,false,0)] }) });
    static IEventSourceActorDbReadContext Source(Func<long,AggregateCheckpointWindow> read)
    {
        var source=Substitute.For<IEventSourceActorDbReadContext>();
        source.ReadAggregateCheckpointWindowAsync(Id.CommandStream,Id.CommandStream+".Snapshot",Arg.Any<CancellationToken>(),
            long.MaxValue,long.MaxValue,Arg.Any<long>()).Returns(call=>read(call.ArgAt<long>(5)));
        return source;
    }

    [Fact]
    public async Task Reads_only_new_rows_at_each_fresh_head_and_old_views_remain_immutable()
    {
        var calls=new List<long>(); var head=1;
        var source=Source(after=> {calls.Add(after);return head==after ? new(head,[]) : new(head,[Row(head,head-1)]);});
        using var cursor=new EsDailyExitFrameCursor(source,Id,Epoch);
        var first=await cursor.ReadAsync(default);
        Assert.Single(first); Assert.Same(first,await cursor.ReadAsync(default));
        head=2; var second=await cursor.ReadAsync(default);
        Assert.Single(first); Assert.Equal(2,second.Count); Assert.Equal(new long[]{0,1,1},calls);
        Assert.Equal(2,cursor.SourceRowsRead); Assert.Equal(2,cursor.FramesRead);
    }

    [Theory]
    [InlineData("head-regressed")]
    [InlineData("head-mismatch")]
    [InlineData("source-version-gap")]
    [InlineData("missing-tail")]
    [InlineData("checkpoint")]
    [InlineData("epoch")]
    [InlineData("ordinal")]
    public async Task Refuses_a_corrupt_or_incomplete_tail_without_advancing_the_cursor(string fault)
    {
        var bad=false; var reads=new List<long>();
        var source=Source(after=>
        {
            reads.Add(after);
            if(after==0)return new(1,[Row(1)]);
            var row=Row(2,1);
            if(!bad)return new(2,[row]);
            return fault switch {
                "head-regressed"=>new(0,[]), "head-mismatch"=>new(3,[row]),
                "source-version-gap"=>new(3,[Row(3,1)]),"missing-tail"=>new(2,[]),
                "checkpoint"=>new(2,[row with {Kind=AggregateCheckpointRowKind.IndexedCheckpoint}]),
                "epoch"=>new(2,[Row(2,1,Guid.NewGuid())]),_=>new(2,[Row(2,5)]) };
        });
        using var cursor=new EsDailyExitFrameCursor(source,Id,Epoch);
        var original=await cursor.ReadAsync(default);bad=true;
        await Assert.ThrowsAsync<InvalidDataException>(()=>cursor.ReadAsync(default));
        Assert.Single(original); Assert.Equal(1,cursor.SourceRowsRead);
        bad=false;Assert.Equal(2,(await cursor.ReadAsync(default)).Count);
        Assert.Equal(new long[]{0,1,1},reads);
    }

    [Fact]
    public async Task A_valid_prefix_of_an_invalid_tail_is_not_published_or_acknowledged()
    {
        var bad=true;
        var source=Source(after=>after==0 ? new(1,[Row(1)]) : new(3,[Row(2,1) with { Head=3 },Row(3,2,bad?Guid.NewGuid():Epoch)]));
        using var cursor=new EsDailyExitFrameCursor(source,Id,Epoch);
        var original=await cursor.ReadAsync(default);
        await Assert.ThrowsAsync<InvalidDataException>(()=>cursor.ReadAsync(default));
        Assert.Single(original); Assert.Equal(1,cursor.SourceRowsRead);
        bad=false;Assert.Equal(3,(await cursor.ReadAsync(default)).Count);
        Assert.Equal(3,cursor.SourceRowsRead);Assert.Single(original);
    }

    [Fact]
    public async Task Restart_rebuilds_from_originals_and_does_not_inherit_a_prior_read_position()
    {
        var reads=new List<long>();var source=Source(after=>{reads.Add(after);return new(1,[Row(1)]);});
        using(var first=new EsDailyExitFrameCursor(source,Id,Epoch))Assert.Single(await first.ReadAsync(default));
        using(var second=new EsDailyExitFrameCursor(source,Id,Epoch))Assert.Single(await second.ReadAsync(default));
        Assert.Equal(new long[]{0,0},reads);
    }
}
