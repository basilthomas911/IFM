using System.Collections.Immutable;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
/// <summary>Opt-in finite originals path. The legacy cursor is unchanged.</summary>
public sealed class EsDailyBoundedExitFrameCursor(IEsDailyBoundedOriginalJournalReader source,EsDailySessionEntityId session,Guid epoch):IDisposable
{
 readonly SemaphoreSlim serial=new(1,1);ImmutableList<EsDailyExitSourceFrame> frames=[];ImmutableList<EsDailyCommittedExitFrame> committed=[];long revision,ordinal,ns;
 public EsDailySessionEntityId Session=>session;public Guid Epoch=>epoch;public long Reads{get;private set;}public long SourceRowsRead{get;private set;}public long FramesRead=>ordinal;
 public EsDailyCommittedExitFrame? FindOriginalNative(Guid nativeEpoch,long nativeOrdinal,long eventNs){var found=committed.Where(x=>x.Frame.OriginalNativeEpoch==nativeEpoch&&x.Frame.OriginalNativeOrdinal==nativeOrdinal&&x.Frame.EventNs==eventNs).ToArray();if(found.Length>1)throw new InvalidDataException("ES_DAILY.SOURCE_BOUND.NATIVE_CONFLICT");return found.SingleOrDefault();}
 public async Task<IReadOnlyList<EsDailyExitSourceFrame>> ReadAsync(CancellationToken token)
 {
  await serial.WaitAsync(token).ConfigureAwait(false);try{
   var limits=source.Limits;limits.Validate();var head=await source.HeadAsync(session.CommandStream,token).ConfigureAwait(false);Reads++;
   if(head<revision||head-revision>limits.MaximumRowsPerRead)throw new InvalidDataException("ES_DAILY.SOURCE_BOUND.HEAD_OR_ROW_COUNT");
   var next=revision;var last=ordinal;var at=ns;long encoded=0;var added=ImmutableList.CreateBuilder<EsDailyExitSourceFrame>();var receipts=ImmutableList.CreateBuilder<EsDailyCommittedExitFrame>();
   while(next<head){token.ThrowIfCancellationRequested();var through=Math.Min(head,checked(next+limits.MaximumRowsPerPage));var page=await source.ReadAsync(session.CommandStream,next,through,token).ConfigureAwait(false);if(page.Head!=through||page.Rows.Count!=through-next)throw new InvalidDataException("ES_DAILY.SOURCE_BOUND.INCOMPLETE_WINDOW");
    foreach(var row in page.Rows){if(row.Revision!=next+1||row.EventLogId<=0||row.Rejected)throw new InvalidDataException("ES_DAILY.SOURCE_BOUND.ROW_OR_BYTE_LIMIT");next=row.Revision;
     if(!row.IsFrames){if(row.Payload is not null||row.OriginalEncodedBytes!=0)throw new InvalidDataException("ES_DAILY.SOURCE_BOUND.UNREQUESTED_PAYLOAD");continue;}
     encoded=checked(encoded+row.OriginalEncodedBytes);if(encoded>limits.MaximumReadPayloadBytes)throw new InvalidDataException("ES_DAILY.SOURCE_BOUND.READ_BYTE_LIMIT");
     var batch=EsDailyBoundedFrameEvent.Decode(row,limits,checked(limits.MaximumFrames-(int)last));if(batch.EntityId!=session||batch.SourceEpoch!=epoch||batch.PreviousOrdinal!=last||batch.PreviousNs!=at)throw new InvalidDataException("ES_DAILY.SOURCE_BOUND.JOURNAL_GAP");
     for(var i=0;i<batch.Frames.Length;i++){var f=batch.Frames[i];if(f.Ordinal!=last+1||f.EventNs<at)throw new InvalidDataException("ES_DAILY.SOURCE_BOUND.FRAME_GAP");var any=f.OriginalNativeEpoch is not null||f.OriginalNativeOrdinal is not null||f.OriginalNativeObservationId is not null;
      if(any){if(batch.Id==Guid.Empty||batch.NativeCursor is not{} native||native.Epoch==Guid.Empty||native.FirstOrdinal<=0||native.LastOrdinal<native.FirstOrdinal||native.LastOrdinal-native.FirstOrdinal!=batch.Frames.Length-1||f.OriginalNativeEpoch!=native.Epoch||f.OriginalNativeOrdinal!=native.FirstOrdinal+i||f.OriginalNativeOrdinal>native.LastOrdinal||native.SourceIds is null||native.SourceIds.Length!=batch.Frames.Length||f.OriginalNativeObservationId!=native.SourceIds[i]||f.OriginalNativeObservationId==Guid.Empty)throw new InvalidDataException("ES_DAILY.SOURCE_BOUND.NATIVE_ASSOCIATION");receipts.Add(new(session,epoch,f,batch.Id,row.Revision));}
      added.Add(f);last=f.Ordinal;at=f.EventNs;
     }
    }
   }
   token.ThrowIfCancellationRequested();frames=frames.AddRange(added);committed=committed.AddRange(receipts);SourceRowsRead+=next-revision;revision=next;ordinal=last;ns=at;return frames;
  }finally{serial.Release();}
 }
 public void Dispose()=>serial.Dispose();
}
