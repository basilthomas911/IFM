using System.Collections.Immutable;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventSourcing.ViewModels;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

/// <summary>One session/epoch's immutable exit view. Every read checks a fresh committed head; only its new contiguous tail is decoded.</summary>
public sealed class EsDailyExitFrameCursor(IEventSourceActorDbReadContext source, EsDailySessionEntityId session, Guid epoch) : IDisposable
{
    readonly SemaphoreSlim serial = new(1,1);
    ImmutableList<EsDailyExitSourceFrame> frames = [];
    long revision, ordinal, ns;
    public EsDailySessionEntityId Session => session;
    public Guid Epoch => epoch;
    public long Reads { get; private set; }
    public long SourceRowsRead { get; private set; }
    public long FramesRead => ordinal;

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
                foreach(var frame in batch.Frames)
                {
                    if(frame.Ordinal!=nextOrdinal+1 || frame.EventNs<nextNs)
                        throw new InvalidDataException("ES_DAILY.SOURCE_JOURNAL_GAP");
                    added.Add(frame); nextOrdinal=frame.Ordinal; nextNs=frame.EventNs;
                }
            }
            if(nextRevision!=window.Head) throw new InvalidDataException("ES_DAILY.SOURCE_JOURNAL_INCOMPLETE_HEAD");
            token.ThrowIfCancellationRequested();
            // Publish only a completely validated cut. Old returned views are immutable.
            if(added.Count!=0) frames=frames.AddRange(added);
            SourceRowsRead+=nextRevision-revision;
            revision=nextRevision; ordinal=nextOrdinal; ns=nextNs;
            return frames;
        }
        finally { serial.Release(); }
    }

    public void Dispose() => serial.Dispose();
}
