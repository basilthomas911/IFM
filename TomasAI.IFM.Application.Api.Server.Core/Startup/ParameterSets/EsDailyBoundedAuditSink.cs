using System.Collections.Immutable;
using System.Text.Json;
using System.Threading.Channels;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

public sealed record EsDailyAuditSinkOptions(int MaximumItems,long MaximumBytes,int MaximumEvaluations,long MaximumTrackingBytes,int MaximumDiagnostics,TimeSpan AppendTimeout,TimeSpan AppendJoinTimeout,TimeSpan ShutdownTimeout)
{
    public void Validate(){var timerMaximum=TimeSpan.FromMilliseconds(uint.MaxValue-1);if(MaximumItems<1||MaximumBytes<1||MaximumEvaluations<1||MaximumTrackingBytes<1||MaximumDiagnostics<1||AppendTimeout<=TimeSpan.Zero||AppendJoinTimeout<=TimeSpan.Zero||ShutdownTimeout<=AppendJoinTimeout||AppendTimeout>timerMaximum||AppendJoinTimeout>timerMaximum||ShutdownTimeout>timerMaximum)throw new ArgumentOutOfRangeException(nameof(MaximumItems),"Finite explicit audit limits and reserved shutdown join time are required.");}
}
public sealed record EsDailyAuditDiagnostic(long Sequence,string Category,string Explanation,string? EvaluationId,Guid? EventIdentity);
public sealed record EsDailyAuditSinkStatus(bool Accepting,int RetainedItems,long RetainedBytes,int RetainedEvaluations,long TrackingBytes,long Dropped,long AppendUnconfirmed,long DeliveryUnconfirmed,long Committed,long Finalized,int UnjoinedAppends,ImmutableArray<EsDailyAuditDiagnostic> Diagnostics,int ActiveAppends=0,DateTimeOffset? LastAppendDeadlineUtc=null,DateTimeOffset? ShutdownDeadlineUtc=null);
public interface IEsDailyAuditRecordingDiagnostics{EsDailyAuditSinkStatus Status{get;}}
/// <summary>Queue entries are immutable audit facts, never executable strategy work. Construction starts no IO.</summary>
public sealed class EsDailyBoundedAuditSink:IEsDailySnapshotDecisionSink,IEsDailyAuditRecordingDiagnostics,IAsyncDisposable
{
    sealed class State(EsDailyStrategySnapshot snapshot,long bytes)
    {
        public EsDailyStrategySnapshot Snapshot=snapshot;public long Bytes=bytes;public bool Evicted;public bool FinalizationAttempted;
        public readonly Dictionary<EsDailyOperator,(EsDailyOperatorResult Result,string Hash)> Actual=[];
        public readonly HashSet<EsDailyOperator> Committed=[];
    }
    sealed record Fact(EsDailyStrategySnapshot Snapshot,EsDailyOperatorResult? Result,long Reservation);
    readonly object gate=new();readonly Channel<Fact> queue;readonly Dictionary<string,State> states=[];readonly Queue<string> stateOrder=[];
    readonly Queue<EsDailyAuditDiagnostic> diagnostics=[];readonly EsDailyAuditSinkOptions options;readonly EsDailyCanonicalLimits limits;
    readonly Func<EsDailyAuditEvent,CancellationToken,Task<EsDailyAuditAppendReceipt>> append;readonly TimeProvider physical;
    readonly CancellationTokenSource lifetime=new();Task? worker;Task? activeAppend;TaskCompletionSource idle=new(TaskCreationOptions.RunContinuationsAsynchronously);
    bool accepting,started,writerFault;DateTimeOffset? appendDeadlineUtc,shutdownDeadlineUtc;long? stopBegan;int disposed;
    int retainedItems;long reservedBytes,writerBytes,trackingBytes,dropped,unconfirmed,deliveryUnconfirmed,committed,finalized,sequence;
    long WriterReservation=>checked(16L*limits.MaxBytes+4096); // Conservative serialized working-set reservation; process heap is separately supervised.
    public EsDailyBoundedAuditSink(Func<EsDailyAuditEvent,CancellationToken,Task<EsDailyAuditAppendReceipt>> append,EsDailyAuditSinkOptions options,EsDailyCanonicalLimits limits,TimeProvider? physicalClock=null)
    {
        options.Validate();if(limits.MaxBytes<1)throw new ArgumentOutOfRangeException(nameof(limits));this.append=append;this.options=options;this.limits=limits;physical=physicalClock??TimeProvider.System;
        if(physical is TomasAI.IFM.Shared.Time.IMessageClockIdentity)throw new ArgumentException("Audit deadlines require a physical clock.");
        queue=Channel.CreateBounded<Fact>(new BoundedChannelOptions(options.MaximumItems){SingleReader=true,SingleWriter=false,FullMode=BoundedChannelFullMode.Wait});idle.TrySetResult();
    }
    public Task StartAsync(CancellationToken token=default){ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed)!=0,this);token.ThrowIfCancellationRequested();lock(gate){if(started)return Task.CompletedTask;started=true;accepting=true;worker=Task.Run(WriteLoop);return Task.CompletedTask;}}
    public ValueTask RecordSnapshotAsync(EsDailyStrategySnapshot snapshot,CancellationToken token)=>Submit(snapshot,null,token);
    public ValueTask RecordAsync(EsDailyStrategySnapshot snapshot,EsDailyOperatorResult result,CancellationToken token)=>Submit(snapshot,result,token);
    ValueTask Submit(EsDailyStrategySnapshot snapshot,EsDailyOperatorResult? result,CancellationToken token)
    {
        // Accepted inputs have the declared snapshot/result transport limits. Reserve their
        // full upper bounds, plus leave one writer buffer free. No serialization or IO here.
        lock(gate)
        {
            var evaluation=snapshot?.Identity?.EvaluationId;
            if(!accepting||token.IsCancellationRequested){Drop("NotAccepting","Audit fact skipped; evaluation never waits for recording.",evaluation);return ValueTask.CompletedTask;}
            if(snapshot is null){Drop("InvalidFact","Snapshot reference is absent.",null);return ValueTask.CompletedTask;}
            var reservation=checked((long)limits.MaxBytes*(result is null?1:2)+512);
            if(retainedItems>=options.MaximumItems||reservation>options.MaximumBytes-WriterReservation-reservedBytes){Drop("QueueOverflow","Declared fact byte/item reservation is unavailable; no executable work was retained.",evaluation);return ValueTask.CompletedTask;}
            if(!queue.Writer.TryWrite(new(snapshot,result,reservation))){Drop("QueueClosed","Audit queue is closed or full.",evaluation);return ValueTask.CompletedTask;}
            if(retainedItems==0)idle=new(TaskCreationOptions.RunContinuationsAsynchronously);retainedItems++;reservedBytes+=reservation;
        }
        return ValueTask.CompletedTask;
    }
    async Task WriteLoop()
    {
        try
        {
            await foreach(var fact in queue.Reader.ReadAllAsync(lifetime.Token).ConfigureAwait(false))
            {
                lock(gate)writerBytes=WriterReservation;
                try{await Process(fact).ConfigureAwait(false);}
                catch(OperationCanceledException) when(lifetime.IsCancellationRequested){break;}
                catch(Exception error){lock(gate)Drop("EncodingOrRecordingFailure",error.GetType().Name+": "+error.Message,fact.Snapshot.Identity?.EvaluationId);}
                finally{lock(gate){retainedItems--;reservedBytes-=fact.Reservation;writerBytes=0;if(activeAppend?.IsCompleted==true)activeAppend=null;if(retainedItems==0&&(activeAppend is null||activeAppend.IsCompleted))idle.TrySetResult();}}
                if(writerFault)break;
            }
        }
        catch(OperationCanceledException) when(lifetime.IsCancellationRequested){ }
        finally{lock(gate){accepting=false;while(queue.Reader.TryRead(out var fact)){retainedItems--;reservedBytes-=fact.Reservation;Drop("StoppedBeforeAppend","Audit fact discarded during shutdown; no strategy replay is scheduled.",fact.Snapshot.Identity?.EvaluationId);}if(retainedItems==0&&(activeAppend is null||activeAppend.IsCompleted))idle.TrySetResult();}}
    }
    async Task Process(Fact fact)
    {
        var snapshot=fact.Snapshot;var state=await GetState(snapshot).ConfigureAwait(false);if(state is null||writerFault||fact.Result is null)return;
        var result=fact.Result;var errors=EsDailyContractStructure.ValidateTerminalResult(result,limits);
        if(!errors.IsEmpty||result.Identity!=snapshot.Identity||result.SnapshotHash!=snapshot.SnapshotHash||(result.BusinessDecision==EsDailyBusinessDecision.Selected&&(result.GroupEvidence is null||result.CandidateAssessment is null))){lock(gate)Drop("InvalidResult",string.Join(";",errors),snapshot.Identity.EvaluationId);return;}
        var canonical=EsDailyCanonical.Encode(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(result,EsDailySnapshotJson.CreateOptions())),limits);
        var hash=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(canonical));
        lock(gate)
        {
            if(state.Actual.TryGetValue(result.Operator,out var old)){if(old.Hash!=hash)Drop("ConflictingResult","Canonical stage result already has different content.",snapshot.Identity.EvaluationId);return;}
            if(trackingBytes+canonical.Length>options.MaximumTrackingBytes){Drop("TrackingOverflow","Result cannot be retained; no false finalization will be emitted.",snapshot.Identity.EvaluationId);return;}
            state.Actual.Add(result.Operator,(result,hash));state.Bytes+=canonical.Length;trackingBytes+=canonical.Length;
        }
        var id=Guid.NewGuid();var source=Wrap(new EsDailyStrategyPipelineDecisionRecorded(new("EsDailyStrategyPipelineDecisionRecorded"),id.ToString("D"),snapshot,result,null),id,snapshot);
        var confirmed=await Append(source,snapshot.Identity.EvaluationId).ConfigureAwait(false);bool makeFinal=false;
        lock(gate){if(confirmed&&!state.Evicted){state.Committed.Add(result.Operator);if(state.Committed.Count==5&&!state.FinalizationAttempted){state.FinalizationAttempted=true;makeFinal=true;}}}
        if(makeFinal&&!writerFault)
        {
            var actual=state.Actual.OrderBy(p=>(int)p.Key).Select(p=>p.Value.Result).ToArray();
            var references=state.Actual.OrderBy(p=>(int)p.Key).Select(p=>new EsDailyResultReference(p.Value.Result.DecisionId,p.Value.Hash,p.Key)).ToImmutableArray();
            var finalId=Guid.NewGuid();var final=Wrap(new EsDailyStrategyEvaluationFinalized(new("EsDailyStrategyEvaluationFinalized"),finalId.ToString("D"),snapshot.Identity,snapshot.SnapshotHash!,references,Summary(actual),[],null),finalId,snapshot);
            if(await Append(final,snapshot.Identity.EvaluationId).ConfigureAwait(false))lock(gate)finalized++;
        }
    }
    async Task<State?> GetState(EsDailyStrategySnapshot snapshot)
    {
        lock(gate){if(snapshot.Identity is not null&&states.TryGetValue(snapshot.Identity.EvaluationId,out var existing)&&ReferenceEquals(existing.Snapshot,snapshot))return existing;}
        var errors=EsDailyContractStructure.ValidateSnapshot(snapshot,limits);if(!errors.IsEmpty||snapshot.SnapshotHash is null||EsDailySnapshotWire.Hash(snapshot,limits)!=snapshot.SnapshotHash)throw new InvalidDataException("Invalid immutable snapshot evidence.");
        var key=snapshot.Identity.EvaluationId;
        lock(gate){if(states.TryGetValue(key,out var existing)){if(existing.Snapshot.SnapshotHash==snapshot.SnapshotHash)return existing;Drop("ConflictingSnapshot","Evaluation already has a different immutable snapshot.",key);return null;}}
        var id=Guid.NewGuid();var initial=Wrap(new EsDailyStrategySignalDecisionRecorded(new("EsDailyStrategySignalDecisionRecorded"),id.ToString("D"),snapshot,"EvaluationRequested",[EsDailyOperator.RegimeDiscovery,EsDailyOperator.MarketCondition,EsDailyOperator.TradeSelection,EsDailyOperator.OrderComposition,EsDailyOperator.RiskManagement],null),id,snapshot);
        var state=new State(snapshot,initial.PayloadUtf8.Length);
        lock(gate)
        {
            while(states.Count>0&&(states.Count>=options.MaximumEvaluations||trackingBytes+state.Bytes>options.MaximumTrackingBytes)){var oldest=stateOrder.Dequeue();if(!states.Remove(oldest,out var removed))continue;removed.Evicted=true;trackingBytes-=removed.Bytes;Diagnostic("TrackingEvicted","Bounded tracking evidence expired; no replay or invented finalization.",oldest,null);}
            if(state.Bytes>options.MaximumTrackingBytes){Drop("TrackingOverflow","Snapshot exceeds the tracking evidence budget.",key);return null;}
            states.Add(key,state);stateOrder.Enqueue(key);trackingBytes+=state.Bytes;
        }
        await Append(initial,key).ConfigureAwait(false);return state;
    }
    EsDailyAuditEvent Wrap(object payload,Guid identity,EsDailyStrategySnapshot snapshot)=>EsDailyAuditEventFactory.Create(payload,identity,Guid.NewGuid(),EsDailyAuditEventFactory.StreamForGroup(snapshot.Identity.GroupId),snapshot.Identity.EvaluationId,physical.GetUtcNow().UtcDateTime,limits);
    async Task<bool> Append(EsDailyAuditEvent source,string evaluation)
    {
        using var attempt=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);var began=physical.GetTimestamp();lock(gate)appendDeadlineUtc=physical.GetUtcNow()+options.AppendTimeout;
        try
        {
            var task=append(source,attempt.Token);lock(gate)activeAppend=task;EsDailyAuditAppendReceipt receipt;
            try{var remaining=options.AppendTimeout-physical.GetElapsedTime(began);if(remaining<=TimeSpan.Zero)throw new TimeoutException("Original append deadline elapsed during dispatch.");receipt=await task.WaitAsync(remaining,physical,lifetime.Token).ConfigureAwait(false);}
            catch(TimeoutException)
            {
                attempt.Cancel();lock(gate){unconfirmed++;Diagnostic("AppendTimeout","Original append deadline elapsed; commitment remains unconfirmed.",evaluation,source.Id);}
                try{await task.WaitAsync(options.AppendJoinTimeout,physical,CancellationToken.None).ConfigureAwait(false);}catch(TimeoutException){lock(gate){writerFault=true;accepting=false;Diagnostic("AppendUnjoined","Append did not join; no second writer is started.",evaluation,source.Id);}queue.Writer.TryComplete();}catch(Exception){ }
                return false;
            }
            lock(gate)
            {
                if(receipt.Committed==true)committed++;else{unconfirmed++;Diagnostic("AppendUnconfirmed",receipt.FailureCategory+": "+receipt.Explanation,evaluation,source.Id);}
                if(receipt.ProjectionDeliveryAccepted!=true){deliveryUnconfirmed++;Diagnostic("DeliveryUnconfirmed",receipt.Explanation??"Delivery/read-model completion is not proven by an append response.",evaluation,source.Id);}
            }
            return receipt.Committed==true;
        }
        catch(OperationCanceledException) when(lifetime.IsCancellationRequested){lock(gate){unconfirmed++;Diagnostic("AppendCancelled","Cancellation leaves append commitment unconfirmed.",evaluation,source.Id);}throw;}
        catch(Exception error){lock(gate){unconfirmed++;Diagnostic("AppendFailure",error.GetType().Name+": "+error.Message,evaluation,source.Id);}return false;}
        finally{lock(gate)if(activeAppend?.IsCompleted==true)activeAppend=null;}
    }
    static EsDailyAggregateDimensions Summary(EsDailyOperatorResult[] results)
    {
        var first=results.FirstOrDefault(r=>r.ExecutionStatus!=EsDailyExecutionStatus.Evaluated||r.BusinessDecision is not (EsDailyBusinessDecision.Eligible or EsDailyBusinessDecision.Selected or EsDailyBusinessDecision.Composed or EsDailyBusinessDecision.RiskApproved));
        var strategy=first is null?"RiskApproved":first.ExecutionStatus!=EsDailyExecutionStatus.Evaluated?"Undetermined":first.BusinessDecision switch{EsDailyBusinessDecision.NotApplicable=>"NotApplicable",EsDailyBusinessDecision.InputUnavailable=>"InputUnavailable",EsDailyBusinessDecision.ConfigurationUnavailable=>"ConfigurationUnavailable",EsDailyBusinessDecision.NotEligible=>first.ReasonCode is "TS.WAITING_FIRST_EVENT" or "TS.WAITING_SUBSEQUENT_SOURCE"?"Waiting":"NoTrade",_=>"Undetermined"};
        var applicable=results[0].ExecutionStatus!=EsDailyExecutionStatus.Evaluated?"Undetermined":results[0].BusinessDecision==EsDailyBusinessDecision.NotApplicable?"NotApplicable":results[0].BusinessDecision is EsDailyBusinessDecision.InputUnavailable or EsDailyBusinessDecision.ConfigurationUnavailable?"Undetermined":"Applicable";
        var readiness=strategy is "InputUnavailable" or "ConfigurationUnavailable"?strategy:strategy=="NotApplicable"?"NotRequired":strategy=="Undetermined"?"Unknown":"Ready";
        return new(applicable,strategy,readiness,"Complete","Unknown","NotObserved",first is null?"Five actual positive decisions were recorded; submission is not inferred.":first.Operator+": "+first.Explanation,true,results.GroupBy(r=>r.ExecutionStatus).Select(g=>new EsDailyStageCount(g.Key,g.Count())).ToImmutableArray());
    }
    void Drop(string category,string explanation,string? evaluation){dropped++;Diagnostic(category,explanation,evaluation,null);}
    void Diagnostic(string category,string explanation,string? evaluation,Guid? identity){if(explanation.Length>512)explanation=explanation[..512];diagnostics.Enqueue(new(++sequence,category,explanation,evaluation,identity));while(diagnostics.Count>options.MaximumDiagnostics)diagnostics.Dequeue();}
    public EsDailyAuditSinkStatus Status{get{lock(gate)return new(accepting,retainedItems,reservedBytes+writerBytes,states.Count,trackingBytes,dropped,unconfirmed,deliveryUnconfirmed,committed,finalized,writerFault&&(activeAppend is{IsCompleted:false}||worker is{IsCompleted:false})?1:0,diagnostics.ToImmutableArray(),activeAppend is{IsCompleted:false}?1:0,appendDeadlineUtc,shutdownDeadlineUtc);}}
    public Task WriterCompletion{get{lock(gate)return worker??Task.CompletedTask;}}
    public Task DrainAsync(CancellationToken token=default){lock(gate){if(retainedItems==0&&(activeAppend is null||activeAppend.IsCompleted))return Task.CompletedTask;return idle.Task.WaitAsync(options.ShutdownTimeout,physical,token);}}
    public async Task StopAsync(CancellationToken token=default)
    {
        Task? owned;long began;lock(gate){accepting=false;if(stopBegan is null){stopBegan=physical.GetTimestamp();shutdownDeadlineUtc=physical.GetUtcNow()+options.ShutdownTimeout;}began=stopBegan.Value;queue.Writer.TryComplete();owned=worker;}if(owned is null)return;
        TimeSpan Remaining(){var value=options.ShutdownTimeout-physical.GetElapsedTime(began);if(value<=TimeSpan.Zero)throw new TimeoutException("Original physical shutdown deadline expired.");return value;}
        try{if(!owned.IsCompleted){var remaining=Remaining();var drain=remaining-options.AppendJoinTimeout;if(drain<=TimeSpan.Zero)throw new TimeoutException("Reserved audit cleanup phase reached.");await owned.WaitAsync(drain,physical,token).ConfigureAwait(false);}}catch(Exception error){lifetime.Cancel();lock(gate)Diagnostic("ShutdownDrainStopped",error.GetType().Name+": "+error.Message,null,null);}
        try{if(!owned.IsCompleted)await owned.WaitAsync(Remaining(),physical,CancellationToken.None).ConfigureAwait(false);Task? pending;lock(gate)pending=activeAppend;if(pending is{IsCompleted:false})await pending.WaitAsync(Remaining(),physical,CancellationToken.None).ConfigureAwait(false);}
        catch(Exception error){lock(gate){writerFault=true;Diagnostic("ShutdownUnjoined",error.Message,null,null);}throw new InvalidOperationException("Audit writer/append did not join within the original physical deadline.",error);}
        token.ThrowIfCancellationRequested();
    }
    public async ValueTask DisposeAsync(){if(Interlocked.Exchange(ref disposed,1)!=0)return;try{await StopAsync().ConfigureAwait(false);}finally{lifetime.Cancel();if(activeAppend is null||activeAppend.IsCompleted)lifetime.Dispose();}}
}
