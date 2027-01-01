using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;
namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;
public sealed record BacktestingParameterPublicationAssociation(long ActualEventLogId,long ActualStreamRevision,long ActualOwnerStreamId,string ActualOwnerStream,Guid ActualPublishCommand,ParameterVersionRef ActualVersion,Guid PayloadGuidId,long CodecRestoredEventId,bool FinancialReadinessInferred=false)
{
 public const int MaximumEncodedPublicationBytes=4194304;
 public static bool IsPublicationType(string typeName)=>!string.IsNullOrWhiteSpace(typeName)&&TomasAI.IFM.Shared.EventSourcing.EventTypeRegistry.Default.Resolve(typeName)==typeof(ParameterSetVersionPublishedEvent);
 public static ParameterSetVersionPublishedEvent ReadFact(EventStreamReadModel original)
 {if(original.EventVersion<=0||!IsPublicationType(original.EventTypeName)||original.EventData.Length is <1 or >MaximumEncodedPublicationBytes)throw new InvalidDataException("FINANCIAL.SETUP.NAMED_ORIGINAL_PUBLICATION_REQUIRED");return EventLogMessagePackCodec.Shared.Deserialize<ParameterSetVersionPublishedEvent>(original.EventVersion,original.EventData);}
 /// <summary>Only this named original parameter-publication lookup permits the genuine factory's
 /// unset payload Guid. Identity is the independently read immutable owning SQL tuple and bytes.</summary>
 public static BacktestingParameterPublicationAssociation Require(EventStreamReadModel original,EventLogOwnershipReadModel owning,Guid actualPublishCommand,ParameterVersionRef actualAssignedRoot)
 {
  var stream=$"Command.ParameterSetCommand.{actualAssignedRoot.SetId:N}";
  if(actualPublishCommand==Guid.Empty||actualAssignedRoot.SetId==Guid.Empty||actualAssignedRoot.Version<=0||original.EventVersion<=0||original.StreamVersion<=0||original.EventData.Length is <1 or >MaximumEncodedPublicationBytes||owning.Event.EventData.Length is <1 or >MaximumEncodedPublicationBytes||owning.OwnerStreamId is not >0||owning.OwnerStream!=stream||owning.Event.EventStreamId!=owning.OwnerStreamId||owning.Event.EventVersion!=original.EventVersion||owning.Event.StreamVersion!=original.StreamVersion||owning.Event.CommandId!=actualPublishCommand||original.EventTypeName!=owning.Event.EventTypeName||!original.EventData.AsSpan().SequenceEqual(owning.Event.EventData))throw new InvalidDataException("FINANCIAL.SETUP.ORIGINAL_PUBLICATION_SQL_ASSOCIATION_REQUIRED");
  var published=ReadFact(original);var readback=ReadFact(new(){EventVersion=owning.Event.EventVersion,StreamVersion=owning.Event.StreamVersion,EventTypeName=owning.Event.EventTypeName,EventData=owning.Event.EventData});
  if(published.CommandId!=actualPublishCommand||readback.CommandId!=actualPublishCommand||published.EntityId.SetId!=actualAssignedRoot.SetId||readback.EntityId!=published.EntityId||published.Revision<=0||readback.Revision!=published.Revision||published.Id!=readback.Id||published.Version is not{Status:ParameterVersionStatus.Published} version||version.Reference!=actualAssignedRoot||readback.Version?.Reference!=actualAssignedRoot)throw new InvalidDataException("FINANCIAL.SETUP.ORIGINAL_PUBLISHED_PARAMETER_FACT_REQUIRED");
  return new(original.EventVersion,original.StreamVersion,owning.OwnerStreamId.Value,stream,actualPublishCommand,version.Reference,published.Id,published.EventId);
 }
}
