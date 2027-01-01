namespace TomasAI.IFM.Application.Storage.EventSourceDb;
public sealed record EsDailyJournalReadLimits(int MaximumFrames,int MaximumFramesPerEvent,int MaximumRowsPerPage,int MaximumRowsPerRead,int MaximumEventBytes,int MaximumDecodedEventBytes,int MaximumPagePayloadBytes,long MaximumReadPayloadBytes,int MaximumMessagePackDepth,int MaximumMessagePackNodes)
{
 public void Validate(){if(MaximumFrames is <1 or >1000000||MaximumFramesPerEvent is <1 or >4096||MaximumRowsPerPage is <1 or >512||MaximumRowsPerRead<MaximumRowsPerPage||MaximumRowsPerRead>100000||MaximumEventBytes is <1 or >8388608||MaximumDecodedEventBytes is <1 or >16777216||MaximumPagePayloadBytes<MaximumEventBytes||MaximumPagePayloadBytes>67108864||MaximumReadPayloadBytes<MaximumPagePayloadBytes||MaximumReadPayloadBytes>268435456||MaximumMessagePackDepth is <1 or >64||MaximumMessagePackNodes is <1 or >1000000)throw new ArgumentException("ES_DAILY.JOURNAL.EXPLICIT_READ_LIMITS_INVALID");}
}
public sealed record EsDailyBoundedSourceRow(long EventLogId,long Revision,bool IsFrames,byte[]? Payload,long OriginalEncodedBytes,bool Rejected);
public sealed record EsDailyBoundedSourcePage(long Head,IReadOnlyList<EsDailyBoundedSourceRow> Rows);
public interface IEsDailyBoundedOriginalJournalReader
{
 EsDailyJournalReadLimits Limits{get;}
 Task<long> HeadAsync(string stream,CancellationToken token);
 Task<EsDailyBoundedSourcePage> ReadAsync(string stream,long after,long through,CancellationToken token);
}
