using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using System.Collections.Immutable;
using System.Text.Json;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;

public enum EsDailyDeliveryKind { LiveCompletion, SuppliedSnapshot, Recovery, CatchUp, Unknown, CaseFeedCompletion, LivePriceObservation, CaseFeedPriceObservation }
public sealed record EsDailySnapshotIngressRequest(EsDailySnapshotCaptureTrigger Trigger, EsDailyDeliveryKind DeliveryKind);
public sealed record EsDailySnapshotIngressFailure(string Stage,string Category,string Explanation,string? EvaluationId=null);
public sealed record EsDailySnapshotIngressReceipt(string Disposition, int SnapshotCount, int DispatchAttempts,ImmutableArray<EsDailySnapshotIngressFailure> Failures=default);
public interface IEsDailySnapshotIngress
{
    ValueTask<EsDailySnapshotIngressReceipt> ReceiveAsync(EsDailySnapshotIngressRequest request, CancellationToken cancellationToken=default);
}
public interface IEsDailySnapshotSourceViewReader
{
    EsDailySnapshotSourceView? Read(EsDailySnapshotCaptureTrigger trigger);
    ImmutableArray<EsDailySnapshotAuxiliaryPublication> ReadAuxiliary(EsDailySnapshotCaptureTrigger trigger)=>[];
}
public interface IEsDailySnapshotCommandDispatcher
{
    ValueTask DispatchAsync(EvaluateEsDailyStrategySnapshotCommand command,CancellationToken cancellationToken);
}
/// <summary>Bounded process-local one-shot delivery evidence, not a durable executable queue.</summary>
public sealed class EsDailySnapshotIngress(IEsDailySnapshotSourceViewReader source, IEsDailySnapshotCommandDispatcher dispatcher,
    Func<EsDailySnapshotCaptureTrigger,EsDailyClockMapping> clockMapping, EsDailyCanonicalLimits limits,int retainedTriggers=4096):IEsDailySnapshotIngress,IEsDailyPreparedSnapshotIngress
{
    readonly object gate=new();
    readonly Dictionary<(string Namespace,string Scope,Guid Trigger),string?> seen=[];
    readonly Queue<(string Namespace,string Scope,Guid Trigger)> order=[];
    public async ValueTask<EsDailySnapshotIngressReceipt> ReceiveAsync(EsDailySnapshotIngressRequest request,CancellationToken cancellationToken=default)
    {
        var prepared=Prepare(request);
        return prepared.Batch is {} batch?await DispatchPreparedAsync(batch,cancellationToken).ConfigureAwait(false):prepared.Receipt;
    }
    public EsDailySnapshotPreparation Prepare(EsDailySnapshotIngressRequest request)
    {
        if(retainedTriggers<1)throw new ArgumentOutOfRangeException(nameof(retainedTriggers));
        if(request.DeliveryKind==EsDailyDeliveryKind.Unknown)return new(new("NonExecutableDelivery",0,0,[new("Delivery","UnknownProducerProvenance","Producer delivery provenance is absent or unsupported; no strategy work was admitted.")]),null);
        if(request.DeliveryKind is not (EsDailyDeliveryKind.LiveCompletion or EsDailyDeliveryKind.CaseFeedCompletion or EsDailyDeliveryKind.SuppliedSnapshot or EsDailyDeliveryKind.LivePriceObservation or EsDailyDeliveryKind.CaseFeedPriceObservation))return new(new("NonExecutableDelivery",0,0),null);
        var trigger=request.Trigger;
        var identityFacts=request.DeliveryKind is not EsDailyDeliveryKind.SuppliedSnapshot?trigger with{CapturedNs=null,KnowledgeCutNs=null}:trigger with{CapturedNs=null};
        var fingerprint=EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(identityFacts,EsDailySnapshotJson.CreateOptions())),limits);
        var key=(trigger.Namespace,trigger.EvaluationScopeId,trigger.OriginalTriggerId);
        lock(gate)
        {
            if(seen.TryGetValue(key,out var prior))return new(new(prior==fingerprint?"Duplicate":"ConflictingDuplicate",0,0),null);
            seen.Add(key,fingerprint);order.Enqueue(key);
            while(order.Count>retainedTriggers)seen.Remove(order.Dequeue());
        }
        // Source lookup faults freeze absence; they never suppress the four capture attempts.
        EsDailySnapshotSourceView? view;
        var errors=ImmutableArray.CreateBuilder<EsDailySnapshotIngressFailure>();
        try{view=source.Read(trigger);}catch(Exception exception){view=null;errors.Add(new("SourceRead",exception.GetType().Name,exception.Message));}
        ImmutableArray<EsDailySnapshotAuxiliaryPublication> auxiliary=[];
        try{auxiliary=source.ReadAuxiliary(trigger);}catch(Exception exception){errors.Add(new("AuxiliarySourceRead",exception.GetType().Name,exception.Message));}
        var snapshots=EsDailySnapshotCapture.Capture(trigger,view,limits,auxiliary);
        var commands=snapshots.Select(snapshot=>new EvaluateEsDailyStrategySnapshotCommand(new("EvaluateEsDailyStrategySnapshotCommand"),snapshot,new(),clockMapping(trigger),snapshot.Identity.EvaluationId)).ToImmutableArray();
        var sourceIdentity=new EsDailySnapshotSourceIdentity(trigger.Namespace,trigger.EvaluationScopeId,trigger.PublicationKind,trigger.PublicationId,trigger.OriginalTriggerId);
        var batch=new EsDailySnapshotPreparedBatch(commands,limits,trigger.OriginalTriggerId.ToString("D"),this,errors.ToImmutable(),sourceIdentity);
        return new(new("Captured",snapshots.Length,0,errors.ToImmutable()),batch);
    }
    public async ValueTask<EsDailySnapshotIngressReceipt> DispatchPreparedAsync(EsDailySnapshotPreparedBatch batch,CancellationToken cancellationToken=default)
    {
        if(!ReferenceEquals(batch.Owner,this))throw new InvalidOperationException("ES_DAILY.FOREIGN_CAPTURE_OWNER");
        if(Interlocked.Exchange(ref batch.DispatchClaim,1)!=0)return new("DuplicateDispatch",0,0);
        var errors=batch.CaptureFailures.ToBuilder();
        var attempts=0;var failures=0;
        // Selection participants may await peers; start exactly four bounded operations.
        var outcomes=await Task.WhenAll(batch.Commands.Select(DispatchOne).ToArray()).ConfigureAwait(false);
        foreach(var outcome in outcomes)if(outcome is not null){failures++;errors.Add(outcome);}
        return new(failures==0?(errors.Count==0?"Dispatched":"DispatchedWithSourceFault"):"TechnicalDispatchFailure",batch.Commands.Length,attempts,errors.ToImmutable());
        async Task<EsDailySnapshotIngressFailure?> DispatchOne(EvaluateEsDailyStrategySnapshotCommand command)
        {
            var snapshot=command.Snapshot;
            if(cancellationToken.IsCancellationRequested)return new("Dispatch","CancelledBeforeDispatch","Cancellation prevented dispatch; snapshot remains captured.",snapshot.Identity.EvaluationId);
            Interlocked.Increment(ref attempts);
            try
            {
                await dispatcher.DispatchAsync(command,cancellationToken).ConfigureAwait(false);
                return null;
            }
            catch(Exception exception){return new("Dispatch",exception.GetType().Name,exception.Message,snapshot.Identity.EvaluationId);} // Never retain/retry executable strategy work.
        }
    }
}
