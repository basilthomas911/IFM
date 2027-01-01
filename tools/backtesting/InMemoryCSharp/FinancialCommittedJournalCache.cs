using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventSourcing;

namespace Ifm.InMemoryCSharp;

/// <summary>Fresh-run cache fed only by the normal database's successful append callback.
/// Cached frame payloads encode the committed typed facts; they are not original DB wire-byte evidence.</summary>
public sealed class FinancialCommittedJournalCache : IEsDailyBoundedOriginalJournalReader, IEsDailyOriginalJournalReaderFactory, IEsDailyCommittedJournalObserver
{
    readonly object gate = new();
    readonly string stream;
    readonly long maximumBytes;
    readonly int maximumRetainedRows;
    readonly List<EsDailyBoundedSourceRow> rows = [];
    long bytes;
    bool faulted;
    public EsDailyJournalReadLimits Limits { get; }
    public long CommittedRows { get { lock(gate) return rows.Count; } }
    public long RetainedBytes { get { lock(gate) return bytes; } }
    public FinancialCommittedJournalCache(string exactFreshStream, EsDailyJournalReadLimits limits, long maximumBytes, int maximumRetainedRows=100000)
    {
        if(string.IsNullOrWhiteSpace(exactFreshStream)||maximumBytes<1||maximumBytes>67108864||maximumRetainedRows is <1 or >1000000) throw new ArgumentException("IM.JOURNAL.EXPLICIT_BOUNDS_REQUIRED");
        limits.Validate(); stream=exactFreshStream; Limits=limits; this.maximumBytes=maximumBytes;this.maximumRetainedRows=maximumRetainedRows;
    }
    public IEsDailyBoundedOriginalJournalReader Create(EsDailyJournalReadLimits limits)
        => limits==Limits ? this : throw new InvalidDataException("IM.JOURNAL.READ_RECIPE_MISMATCH");
    /// <summary>Attach before the first source-stream append. Never seed from requests or prior-run rows.</summary>
    public void Attach(Action<Action<string,DomainEventCollection,IReadOnlyList<EsDailyCommittedEventAssignment>>> installOnActualDatabase)
    {
        ArgumentNullException.ThrowIfNull(installOnActualDatabase);
        installOnActualDatabase(ObserveCommitted);
    }
    public void ObserveCommitted(string committedStream, DomainEventCollection events, IReadOnlyList<EsDailyCommittedEventAssignment> assignments)
    {
        if(committedStream!=stream) return;
        lock(gate)
        {
            RequireHealthy();
            try
            {
                if(events.Count!=assignments.Count||events.Count==0) throw new InvalidDataException("IM.JOURNAL.COMMIT_ASSIGNMENTS_REQUIRED");
                var pending=new List<EsDailyBoundedSourceRow>(events.Count); long added=0;
                for(var i=0;i<events.Count;i++)
                {
                    var assignment=assignments[i];
                    if(assignment.EventVersion<=0||assignment.StreamVersion<=0||events[i].EventId!=assignment.EventVersion)
                        throw new InvalidDataException("IM.JOURNAL.COMMITTED_VERSION_GAP");
                    var frames=events[i] is EsDailyFramesObservedEvent;
                    var payload=frames?EventLogMessagePackCodec.Shared.Serialize(events[i]):null;
                    if(payload?.Length>Limits.MaximumEventBytes) throw new InvalidDataException("IM.JOURNAL.EVENT_CAPACITY");
                    var row=new EsDailyBoundedSourceRow(assignment.EventVersion,assignment.StreamVersion,frames,payload,payload?.Length??0,false);
                    if(assignment.StreamVersion<=rows.Count)
                    {
                        var prior=rows[checked((int)assignment.StreamVersion-1)];
                        if(prior.EventLogId!=row.EventLogId||prior.IsFrames!=row.IsFrames||prior.OriginalEncodedBytes!=row.OriginalEncodedBytes||
                            !(prior.Payload??[]).AsSpan().SequenceEqual(row.Payload??[]))throw new InvalidDataException("IM.JOURNAL.CONFLICTING_COMMITTED_RETRY");
                        continue;
                    }
                    if(assignment.StreamVersion!=rows.Count+pending.Count+1)throw new InvalidDataException("IM.JOURNAL.COMMITTED_VERSION_GAP");
                    added=checked(added+(payload?.Length??0));pending.Add(row);
                }
                if(rows.Count+pending.Count>maximumRetainedRows||bytes+added>maximumBytes) throw new InvalidDataException("IM.JOURNAL.CACHE_CAPACITY");
                rows.AddRange(pending);bytes+=added;
            }
            catch { faulted=true; throw; } // The DB commit survives; this case must stop and retain its financial state.
        }
    }
    public Task<long> HeadAsync(string requestedStream,CancellationToken token)
    { token.ThrowIfCancellationRequested();lock(gate){RequireStream(requestedStream);return Task.FromResult((long)rows.Count);} }
    public Task<EsDailyBoundedSourcePage> ReadAsync(string requestedStream,long after,long through,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();lock(gate)
        {
            RequireStream(requestedStream);
            if(after<0||through<after||through>rows.Count||through-after>Limits.MaximumRowsPerPage) throw new InvalidDataException("IM.JOURNAL.WINDOW_NOT_COMMITTED");
            var page=rows.Skip(checked((int)after)).Take(checked((int)(through-after))).Select(row=>row with { Payload=row.Payload?.ToArray() }).ToArray();
            if(page.Sum(row=>row.OriginalEncodedBytes)>Limits.MaximumPagePayloadBytes) throw new InvalidDataException("IM.JOURNAL.PAGE_CAPACITY");
            return Task.FromResult(new EsDailyBoundedSourcePage(through,page));
        }
    }
    void RequireHealthy(){if(faulted)throw new InvalidOperationException("IM.JOURNAL.POSTCOMMIT_CACHE_FAULTED");}
    void RequireStream(string requested){RequireHealthy();if(requested!=stream)throw new InvalidDataException("IM.JOURNAL.EXACT_STREAM_REQUIRED");}
}
