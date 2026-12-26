using System.Collections.Immutable;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;
using TomasAI.IFM.Shared.EventSourcing;
public sealed class QueueTests
{
 static EsDailyAuditEvent Event(int n,int bytes=100)=>new EsDailyStrategyEvaluationIncidentRecordedEvent{Id=Guid.NewGuid(),CommandId=Guid.NewGuid(),AggregateId="Command.EsDailyStrategyAudit.61",EntityId=n.ToString(),PayloadSchemaName="Incident",PayloadUtf8=ImmutableArray.CreateRange(new byte[bytes])};
 static DomainEventCollection Collection(EsDailyAuditEvent e)=>new([e]);
 static SnapshotBoundedAuditDelivery Queue(Func<DomainEventCollection,CancellationToken,ValueTask> project,int items=128,long bytes=1_000_000,int eventBytes=10000,int stopMs=1000)=>new(new(items,bytes,eventBytes,stopMs),project,TimeProvider.System);
 [Fact]public async Task AdmissionDoesNotWaitForProjectionAndOriginalAppendTokenDoesNotOwnProjection()
 {
  var entered=new TaskCompletionSource();var release=new TaskCompletionSource();var tokens=new List<CancellationToken>();await using var q=Queue(async(_,ct)=>{tokens.Add(ct);entered.SetResult();await release.Task.WaitAsync(ct);});await q.StartAsync();using var source=new CancellationTokenSource();await q.PublishAsync(Collection(Event(1)),source.Token);await entered.Task;source.Cancel();Assert.False(tokens[0].IsCancellationRequested);Assert.Equal(0,q.Status.Projected);release.SetResult();await q.DrainAsync();await q.StopAsync();Assert.Equal(1,q.Status.Projected);Assert.True(q.Status.Joined);
 }
 [Fact]public async Task GlobalFifoIsPreservedAcrossStreamsAndAcceptedFactsAllDrain()
 {
  var ids=new List<string>();await using var q=Queue((rows,_)=>{ids.AddRange(rows.Cast<EsDailyAuditEvent>().Select(e=>e.EntityId));return ValueTask.CompletedTask;});await q.StartAsync();for(var n=0;n<84;n++)await q.PublishAsync(Collection(Event(n)));await q.DrainAsync();await q.StopAsync();Assert.Equal(Enumerable.Range(0,84).Select(n=>n.ToString()),ids);Assert.Equal(84,q.Status.Accepted);Assert.Equal(84,q.Status.Projected);Assert.Equal(0,q.Status.RetainedBytes);
 }
 [Theory][InlineData(true)][InlineData(false)]public async Task CountAndByteOverflowRejectWithoutLosingPreviouslyAcceptedFacts(bool count)
 {
  var release=new TaskCompletionSource();var q=Queue(async(_,ct)=>await release.Task.WaitAsync(ct),items:count?1:5,bytes:count?100000:1500);await q.StartAsync();await q.PublishAsync(Collection(Event(1)));Assert.Throws<InvalidOperationException>(()=>q.PublishAsync(Collection(Event(2))));release.SetResult();await q.DrainAsync();await Assert.ThrowsAsync<InvalidOperationException>(()=>q.StopAsync());Assert.Equal(1,q.Status.Projected);Assert.Equal(1,q.Status.Rejected);await Assert.ThrowsAsync<InvalidOperationException>(async()=>await q.DisposeAsync());
 }
 [Fact]public async Task DeclaredEventByteCapRejectsBeforeQueueAdmission()
 {
  await using var q=Queue((_,_)=>ValueTask.CompletedTask,eventBytes:99);await q.StartAsync();Assert.Throws<InvalidDataException>(()=>q.PublishAsync(Collection(Event(1,100))));Assert.Equal(0,q.Status.Accepted);await q.StopAsync();
 }
 [Fact]public async Task CallbackFailureIsNotProjectedAndNoSuccessfulFinalizationIsPossible()
 {
  var q=Queue((_,_)=>throw new InvalidDataException("projection-failed"));await q.StartAsync();await q.PublishAsync(Collection(Event(1)));await q.DrainAsync();await Assert.ThrowsAsync<InvalidOperationException>(()=>q.StopAsync());Assert.Equal(1,q.Status.Failed);Assert.Equal(0,q.Status.Projected);Assert.True(q.Status.Joined);await Assert.ThrowsAsync<InvalidOperationException>(async()=>await q.DisposeAsync());
 }
 [Fact]public async Task CancellationBeforeAdmissionAddsNoFact()
 {
  await using var q=Queue((_,_)=>ValueTask.CompletedTask);await q.StartAsync();using var c=new CancellationTokenSource();c.Cancel();Assert.Throws<OperationCanceledException>(()=>q.PublishAsync(Collection(Event(1)),c.Token));Assert.Equal(0,q.Status.Accepted);await q.StopAsync();
 }
 [Fact]public async Task UnstartedOrStoppedOwnerCannotAccept()
 {
  var q=Queue((_,_)=>ValueTask.CompletedTask);Assert.Throws<InvalidOperationException>(()=>q.PublishAsync(Collection(Event(1))));await q.StartAsync();await Assert.ThrowsAsync<InvalidOperationException>(()=>q.StopAsync());Assert.Throws<InvalidOperationException>(()=>q.PublishAsync(Collection(Event(2))));await Assert.ThrowsAsync<InvalidOperationException>(async()=>await q.DisposeAsync());
 }
 [Fact]public async Task LatePhysicalCompletionCannotEraseOriginalShutdownTimeout()
 {
  var release=new TaskCompletionSource();var entered=new TaskCompletionSource();var q=Queue(async(_,_)=>{entered.SetResult();await release.Task;},stopMs:10);await q.StartAsync();await q.PublishAsync(Collection(Event(1)));await entered.Task;await Assert.ThrowsAsync<TimeoutException>(()=>q.StopAsync());Assert.False(q.Status.Joined);release.SetResult();await q.WriterCompletion;Assert.True(q.Status.Joined);Assert.Equal("ShutdownTimeout",q.Status.FailureCategory);await Assert.ThrowsAsync<InvalidOperationException>(()=>q.StopAsync());await Assert.ThrowsAsync<InvalidOperationException>(async()=>await q.DisposeAsync());
 }
}
