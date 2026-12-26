using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.MarketData.OperationsHealth;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation.Events;
using TomasAI.IFM.Domain.MarketData.Feed.TickAggregation.Realtime.Actor;
using TomasAI.IFM.Domain.MarketData.Feed.TickAggregation.Realtime.Projector;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace Ifm.SnapshotNativeTickWriterTests;
public sealed class NormalizedWriterPortTests
{
 [Fact]public async Task Selected_writer_is_awaited_without_resolving_Scylla_and_evidence_follows_actual_completion()
 {
  var db=Substitute.For<IDbContextFactory>();db.TradeTickQuoteDb.Returns(_=>throw new InvalidOperationException("Scylla must not resolve"));
  var proof=new TickStorageGenerationEvidence();var generation=Guid.NewGuid();proof.Arm(new("GLBX.MDP3",generation));
  var projector=new TickAggregationRealtimeProjector(db,NullLogger<TickAggregationRealtimeProjector>.Instance,new LivePipelineEvidence(TimeProvider.System),proof);
  var writer=Substitute.For<INormalizedFuturesTickProjectionWriter>();var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
  using var cts=new CancellationTokenSource();var source=new FuturesTickTradeDataInsertedEvent{Dataset="GLBX.MDP3",SourceDataset="GLBX.MDP3",SourceGenerationId=generation};
  writer.WriteTradeAsync(source,cts.Token).Returns(release.Task);projector.BindWriterBeforeStart(writer);
  var pending=projector.ProjectionDescriptors.Single(d=>d.SourceEventType==typeof(FuturesTickTradeDataInsertedEvent)).ApplyAsync(source,cts.Token).AsTask();
  Assert.False(pending.IsCompleted);Assert.Equal(0,proof.Capture().CompletedWrites);release.SetResult();await pending;
  Assert.Equal(1,proof.Capture().CompletedWrites);await writer.Received(1).WriteTradeAsync(source,cts.Token);
 }
 [Fact]public async Task Writer_failure_is_not_recorded_as_committed_and_never_falls_back_to_Scylla()
 {
  var db=Substitute.For<IDbContextFactory>();db.TradeTickQuoteDb.Returns(_=>throw new InvalidOperationException("Scylla must not resolve"));
  var projector=new TickAggregationRealtimeProjector(db,NullLogger<TickAggregationRealtimeProjector>.Instance,new LivePipelineEvidence(TimeProvider.System));
  var writer=Substitute.For<INormalizedFuturesTickProjectionWriter>();var source=new FuturesTickQuoteDataInsertedEvent();
  writer.WriteQuoteAsync(source,default).Returns(Task.FromException(new IOException("actual selected store failed")));projector.BindWriterBeforeStart(writer);
  await Assert.ThrowsAsync<IOException>(()=>projector.ProjectionDescriptors.Single(d=>d.SourceEventType==typeof(FuturesTickQuoteDataInsertedEvent)).ApplyAsync(source,default).AsTask());
  Assert.Empty(db.ReceivedCalls());
 }
 [Fact]public async Task Selection_cannot_change_after_binding_start_or_stop()
 {
  var projector=new TickAggregationRealtimeProjector(Substitute.For<IDbContextFactory>(),NullLogger<TickAggregationRealtimeProjector>.Instance,new LivePipelineEvidence(TimeProvider.System));
  projector.BindWriterBeforeStart(Substitute.For<INormalizedFuturesTickProjectionWriter>());
  Assert.Throws<InvalidOperationException>(()=>projector.BindWriterBeforeStart(Substitute.For<INormalizedFuturesTickProjectionWriter>()));
  var context=Substitute.For<IEventActorContext>();context.ActorId.Returns(new ActorMailboxId(ActorType.Realtime,TickAggregationRealtimeActor.ActorName));
  await projector.StartAsync(context);await projector.StopAsync();
  Assert.Throws<InvalidOperationException>(()=>projector.BindWriterBeforeStart(Substitute.For<INormalizedFuturesTickProjectionWriter>()));
 }
}
