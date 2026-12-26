using TomasAI.IFM.Application.EventProjector;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;
using TomasAI.IFM.Shared.EventProjector;
public sealed class NormalAuditRevisionTests
{
 sealed class NoDatabase:IPostgresEventTransaction
 {
  public int Attempts;
  public Task<T> ExecuteOnceAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> operation,CancellationToken token=default){Attempts++;throw new NotSupportedException("TEST.DATABASE_BOUNDARY");}
  public Task<T> ExecuteAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> operation,CancellationToken token=default)=>throw new NotSupportedException();
 }
 static ProjectionExecutionContext Context(long revision=0)=>new("audit",987,654,new("audit",987,EventProjectorEffectKind.TargetProjection),Guid.NewGuid(),EventProjectionIdempotencyStrategy.NaturalKeyMutation,CancellationToken.None,revision);
 [Fact]public async Task ActualTransientContextObtainsOriginalCommittedRevisionBeforeTransaction()
 {
  var db=new NoDatabase();var source=new EsDailyStrategySignalDecisionRecordedEvent();int lookups=0;
  var descriptor=EsDailySnapshotAuditProjectionDescriptors.Create(db,new(128,4194304,100000),committedRevision:(actual,ct)=>{Assert.Same(source,actual);lookups++;return Task.FromResult(17L);}).First();
  var error=await Assert.ThrowsAsync<NotSupportedException>(async()=>await descriptor.ApplyAsync(source,Context()));
  Assert.Equal("TEST.DATABASE_BOUNDARY",error.Message);Assert.Equal(1,lookups);Assert.Equal(1,db.Attempts);
 }
 [Fact]public async Task PositiveContextRevisionDoesNotReadOrSubstituteNumericEventId()
 {
  var db=new NoDatabase();var descriptor=EsDailySnapshotAuditProjectionDescriptors.Create(db,new(128,4194304,100000),committedRevision:(_,_)=>throw new Exception("Unexpected original read")).First();
  await Assert.ThrowsAsync<NotSupportedException>(async()=>await descriptor.ApplyAsync(new EsDailyStrategySignalDecisionRecordedEvent(),Context(17)));Assert.Equal(1,db.Attempts);
 }
 [Fact]public async Task MissingOriginalRevisionOwnerFailsBeforeDatabase()
 {
  var db=new NoDatabase();var descriptor=EsDailySnapshotAuditProjectionDescriptors.Create(db,new(128,4194304,100000)).First();
  await Assert.ThrowsAsync<InvalidOperationException>(async()=>await descriptor.ApplyAsync(new EsDailyStrategySignalDecisionRecordedEvent(),Context()));Assert.Equal(0,db.Attempts);
 }
 [Theory][InlineData(0)][InlineData(-1)]public async Task InvalidCommittedRevisionCannotBeReplacedWithEventOrStreamIdentity(long revision)
 {
  var db=new NoDatabase();var descriptor=EsDailySnapshotAuditProjectionDescriptors.Create(db,new(128,4194304,100000),committedRevision:(_,_)=>Task.FromResult(revision)).First();
  await Assert.ThrowsAsync<InvalidOperationException>(async()=>await descriptor.ApplyAsync(new EsDailyStrategySignalDecisionRecordedEvent(),Context()));Assert.Equal(0,db.Attempts);
 }

 [Theory][InlineData(17)][InlineData(0)]public async Task GenuineCommittedReaderUsesStreamRevisionRatherThanGlobalEventVersion(long streamRevision)
 {
  var source=new EsDailyStrategySignalDecisionRecordedEvent{Id=Guid.NewGuid(),CommandId=Guid.NewGuid(),AggregateId=EsDailyAuditEventFactory.StreamForGroup("ControlledRevisionOnly"),PayloadSha256="Controlled.NotAReadinessClaim"};
  var rows=new TomasAI.IFM.Shared.EventSourcing.ViewModels.EventStreamReadModel[]{new(){EventVersion=987,StreamVersion=streamRevision,EventTypeName=source.GetType().FullName!,EventData=TomasAI.IFM.Application.EventSourcing.EventLogMessagePackCodec.Shared.Serialize(source)}};
  var sourceReader=NSubstitute.Substitute.For<IEventSourceActorDbReadContext>();
  NSubstitute.SubstituteExtensions.Returns(sourceReader.FindAggregateEventsAsync(source.AggregateId,source.CommandId,CancellationToken.None),Task.FromResult<IReadOnlyList<TomasAI.IFM.Shared.EventSourcing.ViewModels.EventStreamReadModel>>(rows));
  var originals=new TomasAI.IFM.Application.Storage.EsDailySnapshot.EsDailyCommittedAuditReader(sourceReader);var db=new NoDatabase();
  var descriptor=EsDailySnapshotAuditProjectionDescriptors.Create(db,new(128,4194304,100000),committedRevision:originals.RevisionAsync).First();
  if(streamRevision>0){var error=await Assert.ThrowsAsync<NotSupportedException>(async()=>await descriptor.ApplyAsync(source,Context()));Assert.Equal("TEST.DATABASE_BOUNDARY",error.Message);Assert.Equal(1,db.Attempts);}
  else{await Assert.ThrowsAsync<InvalidOperationException>(async()=>await descriptor.ApplyAsync(source,Context()));Assert.Equal(0,db.Attempts);}
  await NSubstitute.SubstituteExtensions.Received(sourceReader,1).FindAggregateEventsAsync(source.AggregateId,source.CommandId,CancellationToken.None);
 }
}
