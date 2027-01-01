using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;
using TomasAI.IFM.Shared.EventProjector;
namespace TomasAI.IFM.Application.EventProjector;
/// <summary>Existing framework descriptors; committed audit reconstruction performs read-model writes only.</summary>
public static class EsDailySnapshotAuditProjectionDescriptors
{
    public static IReadOnlyCollection<EventProjectionDescriptor> Create(IPostgresEventTransaction transactions,EsDailyCanonicalLimits limits,string targetSchema="trade",Func<EsDailyAuditEvent,CancellationToken,Task<long>>? committedRevision=null,EsDailyCommittedAuditReader? committedSource=null)
    {
        var projection=new EsDailySnapshotProjection(targetSchema,limits);
        return new[]{typeof(EsDailyStrategySignalDecisionRecordedEvent),typeof(EsDailyStrategyPipelineDecisionRecordedEvent),typeof(EsDailyStrategyEvaluationFinalizedEvent),typeof(EsDailyStrategyEvaluationIncidentRecordedEvent),typeof(EsDailyStrategySelectionGroupResolvedEvent)}.Select(type=>
            new EventProjectionDescriptor(type,EventProjectionIdempotencyStrategy.NaturalKeyMutation,
                async(source,context)=>
                {
                    async Task<bool> Apply(EsDailyAuditEvent audit,long revision)=>await transactions.ExecuteOnceAsync((tx,token)=>projection.ApplyAsync(tx,audit,revision,token),context.CancellationToken).ConfigureAwait(false);
                    var audit=(EsDailyAuditEvent)source;
                    var revision=context.StreamVersion;
                    if(revision==0)
                    {
                        if(committedRevision is null)throw new InvalidOperationException("Committed snapshot audit projection requires an exact committed source revision provider when the execution context omits the revision.");
                        revision=await committedRevision(audit,context.CancellationToken).ConfigureAwait(false);
                    }
                    if(revision<=0)throw new InvalidOperationException("Committed snapshot audit source revision must be positive.");
                    bool applied;
                    try{applied=await Apply(audit,revision).ConfigureAwait(false);}
                    catch(EsDailyProjectionGapException gap) when(committedSource is not null)
                    {
                        if(gap.Observed<=gap.Expected)throw;
                        for(var cursor=gap.Expected;cursor<gap.Observed;)
                        {
                            context.CancellationToken.ThrowIfCancellationRequested();
                            var through=Math.Min(gap.Observed-1,checked(cursor+committedSource.MaximumRange-1));
                            var originals=await committedSource.ReadAsync(gap.Stream,cursor,through,context.CancellationToken).ConfigureAwait(false);
                            foreach(var original in originals)if(!await Apply(original.Event,original.Revision).ConfigureAwait(false))throw new NotSupportedException("Gap contains incompatible committed source; projection remains visibly behind.");
                            cursor=through+1;
                        }
                        applied=await Apply(audit,revision).ConfigureAwait(false);
                    }
                    if(!applied)throw new NotSupportedException("Committed snapshot audit schema is incompatible; raw projection evidence retained and checkpoint not advanced.");return new EventProjectionApplyResult(EventProjectionApplyOutcome.Applied);
                },
                _=>null,(_,_)=>null,publishProcessingEvent:false,useDurableReplay:false,publishTerminalEvent:false)
            .WithReadModelRebuild(async(source,token)=>
            {
                if(targetSchema=="trade"||committedRevision is null)throw new NotSupportedException("Rebuild requires an isolated replacement schema and original committed source revision provider.");
                var audit=(EsDailyAuditEvent)source;var revision=await committedRevision(audit,token).ConfigureAwait(false);
                var applied=await transactions.ExecuteOnceAsync((tx,cancellation)=>projection.ApplyAsync(tx,audit,revision,cancellation),token).ConfigureAwait(false);
                if(!applied)throw new NotSupportedException("Rebuild retained incompatible source; replacement cannot be accepted.");
            })).ToArray();
    }
}
