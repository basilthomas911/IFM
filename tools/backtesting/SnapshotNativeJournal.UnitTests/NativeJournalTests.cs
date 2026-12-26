using MessagePack;
using NSubstitute;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model;
using TomasAI.IFM.Shared.EventModelActor;
public class NativeJournalTests
{
 [Fact]public void Actual_source_transition_preserves_native_identity_when_journal_rebases_ordinal()
 {
  var id=new EsDailySessionEntityId(Guid.NewGuid(),new(2026,11,2),"ES20261218","RawWithInitialBarCalibration.v1");var journal=Guid.NewGuid();var native=Guid.NewGuid();var observation=Guid.NewGuid();var open=new DateTime(2026,11,2,14,30,0,DateTimeKind.Utc);
  var state=new EsDailySessionCommandState();var activation=new ActivateEsDailySessionCommand{CommandId=Guid.NewGuid(),EntityId=id,Subject=new(ActorType.Command,ActivateEsDailySessionCommand.Actor,ActivateEsDailySessionCommand.Verb,id.Format()),Activation=new(){SourceEpoch=journal,Portfolio=new(Guid.NewGuid(),1,ParameterSchemaRegistry.EsDailyPortfolioComponent,new('a',64)),Guard=new(){ForecastMonth=new(2026,11,1),CalculationEventId=Guid.NewGuid(),AtrQ40=.5,EfficiencyQ40=.1,VwapQ80=100,RthReturnQ80=100,DownsideQ60=.5},History=new(id.HistoryId,0,[],[]),RthOpenUtc=open,FlattenUtc=open.AddHours(6),CalendarVersion="Controlled",CaptureOnly=true,AccountAlias="Controlled",FundId=101,PortfolioId=7}};Assert.True(activation.Execute(state).Success);
  var command=new ObserveEsDailyFramesCommand{CommandId=Guid.NewGuid(),EntityId=id,SourceEpoch=journal,ExpectedRevision=0,Subject=new(ActorType.Command,ObserveEsDailyFramesCommand.Actor,ObserveEsDailyFramesCommand.Verb,id.Format()),Frames=[new(1347,(open.Ticks-DateTime.UnixEpoch.Ticks)*100,6000,1,new())],NativeCursor=new("GLBX.MDP3",1,123,native,1347,1347,[observation]){EntryAllowed=false,IndicatorsUnavailable=true}};
  Assert.True(command.Execute(state,new EsDailyOriginalAsymmetricDetector()).Success);var original=Assert.Single(state.Events.OfType<EsDailyFramesObservedEvent>());var frame=Assert.Single(original.Frames);Assert.Equal(1,frame.Ordinal);Assert.Equal(1347,frame.OriginalNativeOrdinal);Assert.Equal(native,frame.OriginalNativeEpoch);Assert.Equal(observation,frame.OriginalNativeObservationId);Assert.Empty(state.Definition!.Decisions);
 }
 [Fact]public void Legacy_nine_key_vector_keeps_original_native_identity_unknown(){var bytes=MessagePackSerializer.Serialize(new LegacyFrame(1,100,6000,1,false,1,false,0,false));var frame=MessagePackSerializer.Deserialize<EsDailyExitSourceFrame>(bytes);Assert.Equal(1,frame.Ordinal);Assert.Null(frame.OriginalNativeEpoch);Assert.Null(frame.OriginalNativeOrdinal);Assert.Null(frame.OriginalNativeObservationId);}
 [Theory][InlineData(false)][InlineData(true)]public async Task Original_mapping_returns_actual_event_identity_and_revision_or_rejects_partial_tail(bool corrupt)
 {
  var id=new EsDailySessionEntityId(Guid.NewGuid(),new(2026,11,2),"ES20261218","RawWithInitialBarCalibration.v1");var journal=Guid.NewGuid();var native=Guid.NewGuid();var observed=Guid.NewGuid();var eventId=Guid.NewGuid();
  var frame=new EsDailyExitSourceFrame(1,100,6000,1,false,1,false,0){OriginalNativeEpoch=native,OriginalNativeOrdinal=1347,OriginalNativeObservationId=corrupt?null:observed};
  var fact=new EsDailyFramesObservedEvent{Id=eventId,EntityId=id,SourceEpoch=journal,Frames=[frame],NativeCursor=new("DBN",1,2,native,1347,1347,[observed])};
  var source=Substitute.For<IEventSourceActorDbReadContext>();source.ReadAggregateCheckpointWindowAsync(id.CommandStream,id.CommandStream+".Snapshot",Arg.Any<CancellationToken>(),long.MaxValue,long.MaxValue,Arg.Any<long>()).Returns(new AggregateCheckpointWindow(1,[new(1,AggregateCheckpointRowKind.SourceEvent,0,new EventStreamReadModel{EventVersion=1,StreamVersion=1,EventTypeName=typeof(EsDailyFramesObservedEvent).AssemblyQualifiedName!,EventData=EventLogMessagePackCodec.Shared.Serialize(fact)})]));
  using var cursor=new EsDailyExitFrameCursor(source,id,journal);
  if(corrupt){await Assert.ThrowsAsync<InvalidDataException>(()=>cursor.ReadAsync(default));Assert.Equal(0,cursor.SourceRowsRead);Assert.Null(cursor.FindOriginalNative(native,1347,100));return;}
  await cursor.ReadAsync(default);var result=cursor.FindOriginalNative(native,1347,100)!;Assert.Equal(eventId,result.FramesObservedId);Assert.Equal(1,result.FramesObservedRevision);Assert.Equal(journal,result.JournalEpoch);Assert.Equal(1,result.Frame.Ordinal);Assert.Equal(1347,result.Frame.OriginalNativeOrdinal);Assert.Null(cursor.FindOriginalNative(native,1,100));Assert.Null(cursor.FindOriginalNative(Guid.NewGuid(),1347,100));
 }
}
[MessagePackObject]public sealed record LegacyFrame([property:Key(0)]long Ordinal,[property:Key(1)]long EventNs,[property:Key(2)]decimal Price,[property:Key(3)]long Size,[property:Key(4)]bool BullExtension,[property:Key(5)]int BullDirection,[property:Key(6)]bool BearExtension,[property:Key(7)]int BearDirection,[property:Key(8)]bool SourceUnqualified);
