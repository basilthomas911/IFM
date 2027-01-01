using System.Collections.Immutable;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

public sealed record EsDailyCommittedExitFrame(EsDailySessionEntityId Session, Guid JournalEpoch,
    EsDailyExitSourceFrame Frame, Guid FramesObservedId, long FramesObservedRevision);

/// <summary>One session/epoch's immutable exit view. Every read checks a fresh committed head; only its new contiguous tail is decoded.</summary>
public sealed class EsDailyExitFrameCursor(IEventSourceActorDbReadContext source, EsDailySessionEntityId session, Guid epoch) : IDisposable
{
    readonly SemaphoreSlim serial = new(1,1);
    ImmutableList<EsDailyExitSourceFrame> frames = [];
    ImmutableList<EsDailyCommittedExitFrame> committed = [];
    long revision, ordinal, ns;
    public EsDailySessionEntityId Session => session;
    public Guid Epoch => epoch;
    public long Reads { get; private set; }
    public long SourceRowsRead { get; private set; }
    public long FramesRead => ordinal;
    public EsDailyCommittedExitFrame? FindOriginalNative(Guid nativeEpoch,long nativeOrdinal,long eventNs)
    {
        var matches=Volatile.Read(ref committed).Where(x=>x.Frame.OriginalNativeEpoch==nativeEpoch &&
            x.Frame.OriginalNativeOrdinal==nativeOrdinal && x.Frame.EventNs==eventNs).ToArray();
        if(matches.Length>1)throw new InvalidDataException("ES_DAILY.SOURCE_JOURNAL_NATIVE_CONFLICT");
        return matches.SingleOrDefault();
    }

    public async Task<IReadOnlyList<EsDailyExitSourceFrame>> ReadAsync(CancellationToken token)
    {
        await serial.WaitAsync(token).ConfigureAwait(false);
        try
        {
            // replayAfter >= 0 disables both indexed and legacy checkpoints.
            // A checkpoint cannot replace the original frame journal.
            var window = await source.ReadAggregateCheckpointWindowAsync(session.CommandStream,
                session.CommandStream+".Snapshot",token,replayAfter:revision).ConfigureAwait(false);
            Reads++;
            if (window.Head < revision) throw new InvalidDataException("ES_DAILY.SOURCE_JOURNAL_HEAD_REGRESSED");
            var nextRevision=revision; var nextOrdinal=ordinal; var nextNs=ns;
            var added=ImmutableList.CreateBuilder<EsDailyExitSourceFrame>();
            var associations=ImmutableList.CreateBuilder<EsDailyCommittedExitFrame>();
            foreach (var row in window.Rows)
            {
                if(row.Head!=window.Head) throw new InvalidDataException("ES_DAILY.SOURCE_JOURNAL_HEAD_MISMATCH");
                if(row.Kind==AggregateCheckpointRowKind.None && row.Event is null && window.Head==revision) continue;
                if(row.Kind!=AggregateCheckpointRowKind.SourceEvent || row.Event is not {} original ||
                    original.EventVersion<=0 || original.StreamVersion!=nextRevision+1)
                    throw new InvalidDataException("ES_DAILY.SOURCE_JOURNAL_REVISION_GAP");
                nextRevision=original.StreamVersion;
                if(original.ToDomainEvent() is not EsDailyFramesObservedEvent batch) continue;
                if(batch.EntityId!=session || batch.SourceEpoch!=epoch || batch.PreviousOrdinal!=nextOrdinal ||
                    batch.PreviousNs!=nextNs || batch.Frames.Length==0)
                    throw new InvalidDataException("ES_DAILY.SOURCE_JOURNAL_GAP");
                var frameIndex=0;
                foreach(var frame in batch.Frames)
                {
                    if(frame.Ordinal!=nextOrdinal+1 || frame.EventNs<nextNs)
                        throw new InvalidDataException("ES_DAILY.SOURCE_JOURNAL_GAP");
                    var anyOriginal=frame.OriginalNativeEpoch is not null || frame.OriginalNativeOrdinal is not null || frame.OriginalNativeObservationId is not null;
                    if(anyOriginal)
                    {
                        if(batch.Id==Guid.Empty || batch.NativeCursor is not {} native || native.Epoch==Guid.Empty || native.FirstOrdinal<=0 || frame.OriginalNativeEpoch!=native.Epoch ||
                            frame.OriginalNativeOrdinal!=native.FirstOrdinal+frameIndex || frame.OriginalNativeOrdinal>native.LastOrdinal ||
                            native.SourceIds is null || native.SourceIds.Length!=batch.Frames.Length ||
                            frame.OriginalNativeObservationId!=native.SourceIds[frameIndex] || frame.OriginalNativeObservationId==Guid.Empty)
                            throw new InvalidDataException("ES_DAILY.SOURCE_JOURNAL_NATIVE_ASSOCIATION_INVALID");
                        associations.Add(new(session,epoch,frame,batch.Id,original.StreamVersion));
                    }
                    added.Add(frame); nextOrdinal=frame.Ordinal; nextNs=frame.EventNs;
                    frameIndex++;
                }
            }
            if(nextRevision!=window.Head) throw new InvalidDataException("ES_DAILY.SOURCE_JOURNAL_INCOMPLETE_HEAD");
            token.ThrowIfCancellationRequested();
            // Publish only a completely validated cut. Old returned views are immutable.
            if(added.Count!=0) frames=frames.AddRange(added);
            if(associations.Count!=0) Volatile.Write(ref committed,committed.AddRange(associations));
            SourceRowsRead+=nextRevision-revision;
            revision=nextRevision; ordinal=nextOrdinal; ns=nextNs;
            return frames;
        }
        finally { serial.Release(); }
    }

    public void Dispose() => serial.Dispose();
}
