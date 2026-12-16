using NSubstitute;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.State;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Persistence;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;
using Xunit;

namespace TomasAI.IFM.Domain.Portfolio.UnitTests.Execution;

public sealed class EsDailyExecutionHistoryTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Monitor_finds_original_proposal_after_100000_events_with_bounded_newest_first_pages(bool olderPage)
    {
        const string lane="Emulator/long-running/ES/Daily";
        var stream=EsDailyTradeExecutionCommandState.SourceStream(lane);
        var source=Substitute.For<IEventSourceActorDbReadContext>();
        var intent=Guid.NewGuid();var generation=Guid.NewGuid();
        var target=olderPage ? 100010L : 101199L;
        source.GetCommittedStreamVersionAsync(stream,Arg.Any<CancellationToken>()).Returns(101200L);
        var ranges=new List<(long After,long Through)>();
        source.ReadAggregateCheckpointWindowAsync(stream,stream+".Snapshot",Arg.Any<CancellationToken>(),Arg.Any<long>(),Arg.Any<long>(),Arg.Any<long>())
            .Returns(call=> {
                var through=call.ArgAt<long>(3);var after=call.ArgAt<long>(5);ranges.Add((after,through));
                Assert.InRange(through-after,1,EsDailyExecutionEventStore.SourcePageSize);
                var rows=Enumerable.Range(0,checked((int)(through-after))).Select(i=> {
                    var revision=after+i+1;
                    var fact=new EsDailyTradeExecutionChangedEvent { AggregateId=stream,Revision=revision,OwnerGeneration=generation,
                        Transition=revision==target ? EsDailyExecutionTransition.Reserved : EsDailyExecutionTransition.ExposureAdopted,
                        Hold=revision==target ? new(intent,"key","hash",1,1,false,1,EsDailySubmissionDisposition.Unresolved,Guid.NewGuid()) : null,
                        Proposal=revision==target ? new() { IntentId=intent } : null };
                    return new AggregateCheckpointRow(through,AggregateCheckpointRowKind.SourceEvent,0,new EventStreamReadModel {
                        EventVersion=revision+1000,StreamVersion=revision,EventTypeName=typeof(EsDailyTradeExecutionChangedEvent).AssemblyQualifiedName!,
                        EventData=TomasAI.IFM.Application.EventSourcing.EventLogMessagePackCodec.Shared.Serialize(fact) });
                }).ToArray();
                return Task.FromResult(new AggregateCheckpointWindow(through,rows));
            });
        var found=await EsDailyExecutionEventStore.FindReservationAsync(source,lane,Guid.Empty,intent,default);
        Assert.Equal(target,found!.Revision);Assert.Equal(intent,found.Proposal!.IntentId);
        Assert.Equal(olderPage ? 3 : 1,ranges.Count);
        Assert.All(ranges,x=>Assert.True(x.After>0));
        await source.DidNotReceive().MapReduceActorEventStreamFromCreationAsync<EsDailyTradeExecutionCommandState>(
            Arg.Any<long>(),Arg.Any<Action<IEnumerable<EventStreamReadModel>>>(),Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("gap")]
    [InlineData("foreign-stream")]
    public async Task Bounded_history_reader_rejects_incomplete_or_foreign_originals(string fault)
    {
        const string lane="Emulator/invalid/ES/Daily";
        var stream=EsDailyTradeExecutionCommandState.SourceStream(lane);
        var source=Substitute.For<IEventSourceActorDbReadContext>();
        source.GetCommittedStreamVersionAsync(stream,Arg.Any<CancellationToken>()).Returns(1L);
        var fact=new EsDailyTradeExecutionChangedEvent { AggregateId="foreign",Revision=1 };
        var row=new AggregateCheckpointRow(1,AggregateCheckpointRowKind.SourceEvent,0,new EventStreamReadModel {
            EventVersion=10,StreamVersion=1,EventTypeName=typeof(EsDailyTradeExecutionChangedEvent).AssemblyQualifiedName!,
            EventData=TomasAI.IFM.Application.EventSourcing.EventLogMessagePackCodec.Shared.Serialize(fact) });
        source.ReadAggregateCheckpointWindowAsync(stream,stream+".Snapshot",Arg.Any<CancellationToken>(),1,Arg.Any<long>(),0)
            .Returns(new AggregateCheckpointWindow(1,fault=="gap" ? [] : [row]));
        await Assert.ThrowsAsync<InvalidDataException>(()=>EsDailyExecutionEventStore.FindReservationAsync(source,lane,Guid.Empty,Guid.NewGuid(),default));
    }
}
