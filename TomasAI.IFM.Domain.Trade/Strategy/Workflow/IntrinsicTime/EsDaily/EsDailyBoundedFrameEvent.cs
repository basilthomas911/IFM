using MessagePack;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
/// <summary>Checks collection headers before typed frame allocation. The normal codec bounds compressed expansion.</summary>
public static class EsDailyBoundedFrameEvent
{
 public static EsDailyFramesObservedEvent Decode(EsDailyBoundedSourceRow row,EsDailyJournalReadLimits limits,int remainingFrames)
 {
  limits.Validate();if(row.Rejected||!row.IsFrames||row.Payload is null||row.EventLogId<=0||row.Payload.LongLength!=row.OriginalEncodedBytes)throw new InvalidDataException("ES_DAILY.SOURCE_BOUND.REJECTED_PAYLOAD");
  return EventLogMessagePackCodec.Shared.DeserializeBounded<EsDailyFramesObservedEvent>(row.EventLogId,row.Payload,limits.MaximumEventBytes,limits.MaximumDecodedEventBytes,limits.MaximumMessagePackDepth,bytes=>Inspect(bytes,limits,remainingFrames));
 }
 static void Inspect(ReadOnlyMemory<byte> bytes,EsDailyJournalReadLimits limits,int remaining)
 {
  var reader=new MessagePackReader(bytes);var fields=reader.ReadArrayHeader();if(fields is <14 or >64)throw new InvalidDataException("ES_DAILY.SOURCE_BOUND.EVENT_SHAPE");var nodes=limits.MaximumMessagePackNodes;
  for(var key=0;key<fields;key++){
   if(key!=8){Skip(ref reader,limits,1,ref nodes);continue;}
   var count=reader.ReadArrayHeader();if(count<1||count>remaining||count>limits.MaximumFramesPerEvent)throw new InvalidDataException("ES_DAILY.SOURCE_BOUND.FRAME_COUNT_BEFORE_ALLOCATION");
   for(var i=0;i<count;i++)Skip(ref reader,limits,1,ref nodes);
  }
  if(!reader.End)throw new InvalidDataException("ES_DAILY.SOURCE_BOUND.TRAILING_EVENT");
 }
 static void Skip(ref MessagePackReader reader,EsDailyJournalReadLimits limits,int depth,ref int nodes)
 {
  if(depth>limits.MaximumMessagePackDepth||--nodes<0)throw new InvalidDataException("ES_DAILY.SOURCE_BOUND.MESSAGEPACK_COMPLEXITY");
  if(reader.NextMessagePackType==MessagePackType.Array){var count=reader.ReadArrayHeader();if(count>4096)throw new InvalidDataException("ES_DAILY.SOURCE_BOUND.COLLECTION_COUNT");for(var i=0;i<count;i++)Skip(ref reader,limits,depth+1,ref nodes);}
  else if(reader.NextMessagePackType==MessagePackType.Map){var count=reader.ReadMapHeader();if(count>4096)throw new InvalidDataException("ES_DAILY.SOURCE_BOUND.COLLECTION_COUNT");for(var i=0;i<count;i++){Skip(ref reader,limits,depth+1,ref nodes);Skip(ref reader,limits,depth+1,ref nodes);}}
  else reader.Skip();
 }
}
