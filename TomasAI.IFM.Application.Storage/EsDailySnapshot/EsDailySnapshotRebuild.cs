using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Storage.EsDailySnapshot;
/// <summary>Explicit isolated read-model reconstruction from pinned committed audit streams only.</summary>
public sealed class EsDailySnapshotRebuild
{
    readonly IPostgresEventTransaction owner;readonly EsDailyCommittedAuditReader source;readonly EsDailySnapshotProjection projection;
    public EsDailySnapshotRebuild(IPostgresEventTransaction owner,EsDailyCommittedAuditReader source,EsDailyCanonicalLimits limits,string replacementSchema)
    {
        if(replacementSchema=="trade")throw new ArgumentException("Rebuild must target an isolated replacement projection.",nameof(replacementSchema));
        this.owner=owner;this.source=source;projection=new(replacementSchema,limits);
    }
    public async Task<long> RebuildStreamAsync(string originalStream,long pinnedCommittedHead,CancellationToken token=default)
    {
        if(!originalStream.StartsWith(TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events.EsDailyAuditEventFactory.StreamPrefix,StringComparison.Ordinal)||pinnedCommittedHead<0)throw new ArgumentException("An exact audit stream and pinned nonnegative source head are required.");
        long applied=0;
        for(long from=1;from<=pinnedCommittedHead;)
        {
            token.ThrowIfCancellationRequested();var through=Math.Min(pinnedCommittedHead,checked(from+source.MaximumRange-1));
            var rows=await source.ReadAsync(originalStream,from,through,token).ConfigureAwait(false);
            foreach(var row in rows)
            {
                if(!await owner.ExecuteOnceAsync((transaction,cancellation)=>projection.ApplyAsync(transaction,row.Event,row.Revision,cancellation),token).ConfigureAwait(false))throw new NotSupportedException("Committed audit version is incompatible; replacement remains incomplete.");
                applied++;
            }
            from=through+1;
        }
        return applied;
    }
}
