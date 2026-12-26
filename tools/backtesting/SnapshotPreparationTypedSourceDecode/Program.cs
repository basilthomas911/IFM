using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.MarketData.Shared.Events;
if(args.Length!=3||File.Exists(args[2]))throw new ArgumentException("original.json SHA NEW-output.json");
var path=Path.GetFullPath(args[0]);var bytes=WorkerV2Files.Read(path,16777216);var hash=Convert.ToHexStringLower(SHA256.HashData(bytes));if(hash!=args[1])throw new InvalidDataException("DECODER.INPUT_PIN");WorkerV2Files.RejectDuplicateProperties(bytes);
var input=JsonSerializer.Deserialize<Input>(bytes,WorkerV2Files.Json)??throw new InvalidDataException("DECODER.INPUT_REQUIRED");
if(input.Schema!="IFM.SP11c.PreparationReadOnlySources.v1"||input.Rows.Length is <1 or >16||input.Rows.Select(r=>r.EventVersion).Distinct().Count()!=input.Rows.Length)throw new InvalidDataException("DECODER.CLOSED_ROSTER");
var rows=new List<object>();long aggregate=0;
foreach(var row in input.Rows)
{
 if(row.EventVersion<=0||row.StreamVersion<=0||row.EncodedBase64.Length>5592500)throw new InvalidDataException("DECODER.SOURCE_BOUND");var raw=Convert.FromBase64String(row.EncodedBase64);aggregate+=raw.Length;if(raw.Length>4194304||aggregate>12582912)throw new InvalidDataException("DECODER.SOURCE_BYTES");
 object source;string? phase=null;long? revision=null;
 var supported=new[]{typeof(EsDailyDeploymentStateSnapshottedEvent),typeof(StrategyCatalogSourceEvent),typeof(EsDailySessionStateSnapshottedEvent),typeof(EsDailySessionHistoryCompletedEvent),typeof(EsDailyHistoryStateSnapshottedEvent),typeof(EsDailyGuardCalibratedEvent),typeof(InstrumentDefinitionCatalogPublishedEvent),typeof(ParameterSetCreatedEvent),typeof(ParameterSetDraftSavedEvent),typeof(ParameterSetVersionPublishedEvent),typeof(ParameterSetStateSnapshottedEvent),typeof(ParameterAssignmentCreatedEvent),typeof(ParameterAssignmentChangedEvent),typeof(ParameterAssignmentStateSnapshottedEvent)};
 var known=supported.SingleOrDefault(t=>row.EventType==t.AssemblyQualifiedName)??throw new InvalidDataException("DECODER.UNDECLARED_METADATA_TYPE");
 source=typeof(Decode).GetMethod(nameof(Decode.Row))!.MakeGenericMethod(known).Invoke(null,[row.EventVersion,raw])!;
 if(source is EsDailyDeploymentStateSnapshottedEvent value){phase=value.Definition.Receipt.Phase.ToString();revision=value.Definition.Revision;}
 var eventSource=(TomasAI.IFM.Shared.EventSourcing.IEvent)source;
 var exactTypedAssociation=source is EsDailyDeploymentStateSnapshottedEvent deployment&&deployment.EntityId==deployment.Definition.Id&&deployment.Definition.Revision==row.StreamVersion&&deployment.Subject==new TomasAI.IFM.Shared.EventModelActor.ActorSubject(TomasAI.IFM.Shared.EventModelActor.ActorType.Event,EsDailyDeploymentStateSnapshottedEvent.Actor,EsDailyDeploymentStateSnapshottedEvent.Verb,deployment.EntityId.Format())&&row.EventStream==new TomasAI.IFM.Shared.EventModelActor.ActorSubject(TomasAI.IFM.Shared.EventModelActor.ActorType.Command,BeginEsDailyDeploymentCommand.Actor,BeginEsDailyDeploymentCommand.Verb,deployment.EntityId.Format()).StreamId;
 if(eventSource.Id==Guid.Empty||eventSource.CommandId==Guid.Empty)throw new InvalidDataException("DECODER.ORIGINAL_SOURCE_IDENTITIES_REQUIRED");
 var association=eventSource.AggregateId==row.EventStream||eventSource.AggregateId==""&&exactTypedAssociation;
 rows.Add(new{row.EventVersion,row.StreamVersion,row.EventType,row.EventStream,EncodedSha256=Convert.ToHexStringLower(SHA256.HashData(raw)),ActualDeploymentPhase=phase,ActualDefinitionRevision=revision,ExistingPayloadAggregateMatchesHeader=eventSource.AggregateId==row.EventStream,ExactKnownTypedAssociation=association,SourceAdmissionInferred=false,DecodedOriginal=source});
}
WorkerV2Files.WriteImmutable(Path.GetFullPath(args[2]),new{Schema="IFM.SP11c.PreparationOriginalMetadataDecode.v1",Input=new{Path=path,Bytes=bytes.Length,Sha256=hash},Rows=rows,StrategyEvaluations=0,DatabaseOperations=0,FinancialReady=false});Console.WriteLine("Decoded "+rows.Count+" original metadata rows; no strategy or database operation.");return 0;
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]record Input(string Schema,Row[] Rows);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]record Row(long EventVersion,long StreamVersion,string EventType,string EventStream,string EncodedBase64);




static class Decode{public static IEvent Row<T>(long version,byte[] payload)where T:class,IEvent=>EventLogMessagePackCodec.Shared.DeserializeBounded<T>(version,payload,4194304,8388608,64,_=>{});}
