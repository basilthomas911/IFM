using System.Text.Json;
using Ifm.SnapshotNativeJournalOwner;
using TomasAI.IFM.Application.EventSourcing.Persistence.Command;
using TomasAI.IFM.Application.Storage.EventSourceDb.CommandAudit;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
namespace NativeJournalOwnerTests;
public sealed class CommandMetadataObservationTests
{
 [Fact]public void Actual_normal_preparation_persists_route_in_actorname_not_subject_actor_name()
 {
  var id=new EsDailySessionEntityId(Guid.NewGuid(),new(2026,11,4),"ES20261218","RawWithInitialBarCalibration.v1");var c=new ActivateEsDailySessionCommand{CommandId=Guid.NewGuid(),EntityId=id,Subject=new(ActorType.Command,ActivateEsDailySessionCommand.Actor,ActivateEsDailySessionCommand.Verb,id.Format()),Activation=new(){CaptureOnly=true,SourceEpoch=Guid.NewGuid()}};
  var actual=CommandAuditPreparation.Create(c,new CommandAuditMessagePackCodec());Assert.Equal(c.RouteTo.ToString(),actual.ActorName);Assert.NotEqual(c.Subject.Name,actual.ActorName);
  using var row=JsonDocument.Parse(JsonSerializer.Serialize(new{actorname=actual.ActorName,commandname=actual.CommandName,streamid=actual.StreamId}));Assert.True(NativeJournalPostgresObservation.IsSourceMetadataRow("public.command_log",row.RootElement,id));
 }
 [Fact]public void Correct_source_command_name_cannot_hide_foreign_route_or_stream()
 {
  var id=new EsDailySessionEntityId(Guid.NewGuid(),new(2026,11,4),"ES20261218","RawWithInitialBarCalibration.v1");
  foreach(var value in new[]{new{actorname="PortfolioBoundedContext",commandname=nameof(ObserveEsDailyFramesCommand),streamid=id.CommandStream},new{actorname=new ObserveEsDailyFramesCommand().RouteTo.ToString(),commandname=nameof(ObserveEsDailyFramesCommand),streamid="Command.PortfolioExecution.other"}}){using var row=JsonDocument.Parse(JsonSerializer.Serialize(value));Assert.False(NativeJournalPostgresObservation.IsSourceMetadataRow("public.command_log",row.RootElement,id));}
 }
}
