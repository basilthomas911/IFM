using System.Reflection;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;
namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;
public sealed class BacktestingParameterPublicationAssociationTests
{
 static (EventStreamReadModel Row,EventLogOwnershipReadModel Pair,Guid Command,ParameterVersionRef Ref) Original()
 {
  var reference=new ParameterVersionRef(Guid.NewGuid(),1,"Controlled.AssociationOnly",new('a',64));var command=new PublishParameterVersionCommand{CommandId=Guid.NewGuid(),EntityId=new(reference.SetId)};var version=new ParameterSetVersion(reference,"Controlled","IdentityOnlyNoReadiness",1,ParameterVersionStatus.Published,"{}",new(2026,11,4,13,0,0,DateTimeKind.Utc),"Controlled");
  var module=System.Runtime.Loader.AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(AppContext.BaseDirectory,"TomasAI.IFM.Domain.Reference.dll"));var change=module.GetType("TomasAI.IFM.Domain.Reference.ParameterSets.Command.Model.ParameterVersionChange",true)!;var actualChange=Activator.CreateInstance(change,BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public,null,[version,2L,new string('b',64),null,null],null)!;var factory=module.GetType("TomasAI.IFM.Domain.Reference.ParameterSets.Command.PublishParameterVersion",true)!.GetMethods(BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic).Single(m=>m.Name=="CreateParameterVersionPublishedEvent");var published=(ParameterSetVersionPublishedEvent)factory.Invoke(null,[command,actualChange])!;
  Assert.Equal(Guid.Empty,published.Id);Assert.Equal(0,published.EventId);var bytes=EventLogMessagePackCodec.Shared.Serialize(published);var row=new EventStreamReadModel{EventVersion=461,StreamVersion=2,EventTypeName=typeof(ParameterSetVersionPublishedEvent).FullName!,EventData=bytes};var log=new EventLogReadModel(73,"ParameterVersionPublishedEvent",row.EventTypeName,461,bytes,command.CommandId,"ControlledOriginal",2);return(row,new(log,73,$"Command.ParameterSetCommand.{reference.SetId:N}"),command.CommandId,reference);
 }
 [Fact]public void Genuine_normal_factory_guid_absence_is_not_a_missing_owning_sql_publication(){var(r,p,c,v)=Original();var decoded=BacktestingParameterPublicationAssociation.ReadFact(r);Assert.Equal(c,decoded.CommandId);Assert.Equal(v.SetId,decoded.EntityId.SetId);Assert.True(decoded.Revision>0);Assert.NotNull(decoded.Version);Assert.Equal(v,decoded.Version.Reference);Assert.Equal(ParameterVersionStatus.Published,decoded.Version.Status);var actual=BacktestingParameterPublicationAssociation.Require(r,p,c,v);Assert.Equal(461,actual.ActualEventLogId);Assert.Equal(2,actual.ActualStreamRevision);Assert.Equal(73,actual.ActualOwnerStreamId);Assert.Equal(Guid.Empty,actual.PayloadGuidId);Assert.Equal(461,actual.CodecRestoredEventId);Assert.False(actual.FinancialReadinessInferred);}
 [Theory][InlineData("logId")][InlineData("streamRevision")][InlineData("ownerId")][InlineData("ownerName")][InlineData("command")][InlineData("entity")][InlineData("version")][InlineData("payload")][InlineData("missingLog")]
 public void Empty_payload_guid_never_bypasses_exact_original_tuple_and_bytes(string fault)
 {
  var(r,p,c,v)=Original();if(fault=="logId")p=p with{Event=p.Event with{EventVersion=462}};if(fault=="streamRevision")p=p with{Event=p.Event with{StreamVersion=3}};if(fault=="ownerId")p=p with{OwnerStreamId=74};if(fault=="ownerName")p=p with{OwnerStream="Command.ParameterSetCommand.Foreign"};if(fault=="command")c=Guid.NewGuid();if(fault=="entity")v=v with{SetId=Guid.NewGuid()};if(fault=="version")v=v with{Version=2};if(fault=="payload")p=p with{Event=p.Event with{EventData=[1,2,3]}};if(fault=="missingLog")r.EventVersion=0;Assert.Throws<InvalidDataException>(()=>BacktestingParameterPublicationAssociation.Require(r,p,c,v));
 }
}
