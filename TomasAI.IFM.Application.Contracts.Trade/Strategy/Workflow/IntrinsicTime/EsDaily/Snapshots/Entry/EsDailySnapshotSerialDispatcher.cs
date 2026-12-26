using System.Threading.Channels;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;

public sealed record EsDailySnapshotSerialOptions(int MaximumBatches,long MaximumDeclaredBytes,TimeSpan MaximumQueueAge,TimeSpan ExecutionCancellationAfter,TimeSpan ShutdownJoinTimeout,int RetainedIdentities=4096)
{
 public void Validate(){if(MaximumBatches<1||MaximumDeclaredBytes<1||MaximumQueueAge<=TimeSpan.Zero||ExecutionCancellationAfter<=TimeSpan.Zero||ShutdownJoinTimeout<=TimeSpan.Zero||RetainedIdentities<1)throw new ArgumentOutOfRangeException(nameof(EsDailySnapshotSerialOptions));}
}
public sealed record EsDailySnapshotDispatchResult<TResult>(string Disposition,TResult? Value=default,string? FailureCategory=null,string? FailureMessage=null);
public sealed record EsDailySnapshotDispatchTicket<TResult>(string Disposition,Task<EsDailySnapshotDispatchResult<TResult>> Completion);
public sealed record EsDailySnapshotSerialStatus(bool Started,bool AdmissionClosed,bool Joined,int OwnedBatches,long DeclaredBytes,long Completed,long Rejected,long Expired,long Failed,string? LastDisposition);

/// <summary>One process-local entry owner. Captured groups are removed on read; no persistence, retry or strategy replay.</summary>
public sealed class EsDailySnapshotSerialDispatcher<TResult>
{
 readonly object gate=new();readonly Func<EsDailySnapshotPreparedBatch,CancellationToken,ValueTask<TResult>> dispatch;
 readonly EsDailySnapshotSerialOptions options;readonly TimeProvider clock;readonly Channel<Work> queue;readonly CancellationTokenSource shutdown=new();
 readonly Action<EsDailySnapshotPreparedBatch,EsDailySnapshotDispatchResult<TResult>>? observeCompletion;
 readonly Dictionary<string,string> identities=[];readonly Queue<string> identityOrder=[];
 Task? worker;TaskCompletionSource idle=Completed();bool closed,joined;int owned;long bytes,completed,rejected,expired,failed;string? last;
 sealed record Work(EsDailySnapshotPreparedBatch Batch,CancellationToken Cancellation,long Enqueued,TaskCompletionSource<EsDailySnapshotDispatchResult<TResult>> Completion);
 public EsDailySnapshotSerialDispatcher(Func<EsDailySnapshotPreparedBatch,CancellationToken,ValueTask<TResult>> dispatch,EsDailySnapshotSerialOptions options,TimeProvider physical,Action<EsDailySnapshotPreparedBatch,EsDailySnapshotDispatchResult<TResult>>? observeCompletion=null)
 {
  options.Validate();this.dispatch=dispatch;this.options=options;clock=physical;this.observeCompletion=observeCompletion;
  queue=Channel.CreateBounded<Work>(new BoundedChannelOptions(options.MaximumBatches){SingleReader=true,SingleWriter=false,FullMode=BoundedChannelFullMode.Wait,AllowSynchronousContinuations=false});
 }
 public Task StartAsync(){lock(gate){if(closed)throw new InvalidOperationException("ES_DAILY.DISPATCHER_RETIRED");worker??=Task.Run(RunAsync);}return Task.CompletedTask;}
 public EsDailySnapshotDispatchTicket<TResult> TryEnqueue(EsDailySnapshotPreparedBatch batch,CancellationToken cancellationToken=default)
 {
  lock(gate)
  {
   if(Interlocked.Exchange(ref batch.AdmissionClaim,1)!=0)return Reject("DuplicateBatch");
   if(identities.TryGetValue(batch.FullSourceKey,out var prior))return Reject(prior==batch.Fingerprint?"Duplicate":"ConflictingDuplicate");
   // Remember an attempted delivery even if admission fails: a later retry must not resurrect stale intent.
   identities.Add(batch.FullSourceKey,batch.Fingerprint);identityOrder.Enqueue(batch.FullSourceKey);
   while(identityOrder.Count>options.RetainedIdentities)identities.Remove(identityOrder.Dequeue());
   if(closed||worker is null)return Reject(closed?"AdmissionClosed":"NotStarted");
   if(cancellationToken.IsCancellationRequested)return Reject("CancelledBeforeEnqueue");
   if(owned>=options.MaximumBatches||batch.DeclaredBytes>options.MaximumDeclaredBytes-bytes)return Reject("Overflow");
   var done=new TaskCompletionSource<EsDailySnapshotDispatchResult<TResult>>(TaskCreationOptions.RunContinuationsAsynchronously);
   var work=new Work(batch,cancellationToken,clock.GetTimestamp(),done);
   if(owned==0)idle=new(TaskCreationOptions.RunContinuationsAsynchronously);
   owned++;bytes+=batch.DeclaredBytes;
   if(!queue.Writer.TryWrite(work)){owned--;bytes-=batch.DeclaredBytes;if(owned==0)idle.TrySetResult();return Reject("Overflow");}
   last="Queued";return new("Queued",done.Task);
  }
 }
 EsDailySnapshotDispatchTicket<TResult> Reject(string disposition){rejected++;last=disposition;return new(disposition,Task.FromResult(new EsDailySnapshotDispatchResult<TResult>(disposition)));}
 async Task RunAsync()
 {
  try
  {
   await foreach(var work in queue.Reader.ReadAllAsync().ConfigureAwait(false))
   {
    EsDailySnapshotDispatchResult<TResult> result;
    try
    {
     if(shutdown.IsCancellationRequested||work.Cancellation.IsCancellationRequested)result=new("CancelledBeforeDispatch");
     else if(clock.GetElapsedTime(work.Enqueued)>options.MaximumQueueAge){lock(gate)expired++;result=new("Expired");}
     else
     {
      using var deadline=new CancellationTokenSource(options.ExecutionCancellationAfter,clock);
      using var token=CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token,work.Cancellation,deadline.Token);
      // Cancellation is a request, not a completion claim: retain the active slot until the actual callback joins.
      var value=await dispatch(work.Batch,token.Token).ConfigureAwait(false);
      result=new(token.IsCancellationRequested?"CompletedAfterCancellation":"Completed",value);
     }
    }
    catch(OperationCanceledException){result=new("CancelledDuringDispatch");}
    catch(Exception exception){lock(gate)failed++;result=new("DispatchFailed",default,exception.GetType().Name,Bound(exception.Message));}
    // Owned synchronous observation, never a detached continuation retaining executable input.
    try{observeCompletion?.Invoke(work.Batch,result);}catch(Exception exception){lock(gate)failed++;result=new("CompletionObservationFailed",result.Value,exception.GetType().Name,Bound(exception.Message));}
    lock(gate){completed++;owned--;bytes-=work.Batch.DeclaredBytes;last=result.Disposition;if(owned==0)idle.TrySetResult();}
    work.Completion.TrySetResult(result);
   }
  }
  finally{lock(gate){joined=true;if(owned==0)idle.TrySetResult();}}
 }
 public Task WhenIdleAsync(){lock(gate)return idle.Task;}
 public async Task<bool> StopAsync(CancellationToken cancellationToken=default)
 {
  Task? actual;lock(gate){closed=true;queue.Writer.TryComplete();actual=worker;if(actual is null){joined=true;return true;}}
  shutdown.Cancel();
  try{await actual.WaitAsync(options.ShutdownJoinTimeout,clock,cancellationToken).ConfigureAwait(false);return true;}
  catch(TimeoutException){lock(gate)last="ShutdownUnjoined";return false;}
 }
 public EsDailySnapshotSerialStatus Status{get{lock(gate)return new(worker is not null,closed,joined,owned,bytes,completed,rejected,expired,failed,last);}}
 static string Bound(string message)=>message.Length<=512?message:message[..512];
 static TaskCompletionSource Completed(){var completion=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);completion.SetResult();return completion;}
}
