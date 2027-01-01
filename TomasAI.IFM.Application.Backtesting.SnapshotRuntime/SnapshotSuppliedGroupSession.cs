using System.Collections.Immutable;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
namespace TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
public sealed record SnapshotTargetInvocation(string EvaluationId,string Disposition,string? FailureCategory=null);
/// <summary>Ephemeral supplied-snapshot invocation; no feeds, durable executable queue or restart replay.</summary>
public sealed class SnapshotSuppliedGroupSession:IAsyncDisposable
{
 sealed record Work(EvaluateEsDailyStrategySnapshotCommand Command,TaskCompletionSource<SnapshotTargetInvocation> Completion,CancellationToken Caller);
 readonly AttemptSupervisor owner;readonly IWorkerEpochProtocol protocol;readonly IEsDailySnapshotCommandConsumer consumer;readonly EsDailyCanonicalLimits limits;readonly BoundedWorkQueue<Work> queue;readonly Task[] workers;readonly SemaphoreSlim groups=new(1,1);readonly Dictionary<string,string> dispatched=new(StringComparer.Ordinal);readonly int maximumGroups;int closed;
 public SnapshotSuppliedGroupSession(SnapshotRuntimeProfileBinding binding,AttemptSupervisor owner,IWorkerEpochProtocol protocol,Func<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial.EsDailyHandoffCapability,IEsDailySnapshotCommandConsumer> create,EsDailyCanonicalLimits limits)
 {
  if(binding.Manifest.Profile is not(EsDailyProfile.SnapshotDecision or EsDailyProfile.StatefulSnapshotSequence or EsDailyProfile.SnapshotWorkflowResearchComparison)||binding.Manifest.Recipe.RequiresNativeMarketData||binding.Manifest.Recipe.RequiresNats||binding.Capability.AllowFinancialCommit)throw new InvalidDataException("SNAPSHOT.SUPPLIED_PROFILE.NOT_NONEXECUTING");
  if(owner.Profile!=binding.Resources||owner.Profile.InFlight<4||owner.Profile.QueueItems<4||owner.Profile.QueueBytes<4L*limits.MaxBytes||owner.Profile.Sha256!=binding.Resources.Sha256||owner.Identity.RunId!=protocol.RunId||owner.Identity.Generation!=protocol.Generation)throw new InvalidDataException("SNAPSHOT.SUPPLIED_PROFILE.OWNER_BINDING");
  maximumGroups=binding.Manifest.Selection.MaximumGroups;this.owner=owner;this.protocol=protocol;this.limits=limits;consumer=create(binding.Capability)??throw new InvalidOperationException("SNAPSHOT.SHARED_CONSUMER.UNBOUND");queue=new(owner);workers=Enumerable.Range(0,owner.Profile.InFlight).Select(_=>Task.Run(PumpAsync)).ToArray();
 }
 public async Task<ImmutableArray<SnapshotTargetInvocation>> EvaluateGroupAsync(ImmutableArray<EsDailyStrategySnapshot> snapshots,EsDailyClockMapping clock,string invocationId,CancellationToken token=default)
 {
  if(Volatile.Read(ref closed)!=0)throw new InvalidOperationException("SNAPSHOT.SESSION.CLOSED_NO_REPLAY");
  // Technical wire/group ownership only; no readiness or strategy eligibility gate.
  if(snapshots.Length!=4||!snapshots.Select(s=>s.Identity.StrategyCode).Order().SequenceEqual(Enum.GetValues<EsDailyStrategyCode>().Order())||snapshots.Select(s=>(s.Identity.Namespace,s.Identity.EvaluationScopeId,s.Identity.OriginalTriggerId,s.Identity.GroupId)).Distinct().Count()!=1)throw new InvalidDataException("SNAPSHOT.GROUP.EXACT_FOUR_TARGETS_REQUIRED");
  using var groupLifetime=CancellationTokenSource.CreateLinkedTokenSource(token,owner.AdmissionToken,protocol.StopAdmission);
  token=groupLifetime.Token;
  token.ThrowIfCancellationRequested();
  if(!groups.Wait(0))throw new InvalidOperationException("SNAPSHOT.GROUP.BUSY_NO_WAIT_QUEUE");
  try{
   var encodedCommands=snapshots.Select(snapshot=>SnapshotSuppliedCommandEncoding.Encode(snapshot,clock,invocationId,limits)).ToArray();
   var key=snapshots[0].Identity.GroupId;var fingerprint=EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(snapshots.OrderBy(s=>s.Identity.StrategyCode),EsDailySnapshotJson.CreateOptions())),new EsDailyCanonicalLimits(limits.MaxDepth,checked(limits.MaxBytes*4),checked(limits.MaxCollectionCount*4)));
   if(dispatched.TryGetValue(key,out var prior)){if(prior!=fingerprint)throw new InvalidDataException("SNAPSHOT.GROUP.CONFLICTING_DUPLICATE");return snapshots.Select(s=>new SnapshotTargetInvocation(s.Identity.EvaluationId,"DuplicateGroupNotDispatched")).ToImmutableArray();}
   if(dispatched.Count>=maximumGroups)throw new InvalidOperationException("SNAPSHOT.GROUP.ONE_SHOT_REGISTRY_CAPACITY");dispatched.Add(key,fingerprint);
   await protocol.RequireAsync(WorkerEpochEffect.AdmitFrame,token);owner.RequireAdmission();protocol.BeginAdmittedFrame();
   var completions=new List<Task<SnapshotTargetInvocation>>();
   foreach(var prepared in encodedCommands){
    var command=prepared.Command;var encoded=prepared.CanonicalBytes;
    var completion=new TaskCompletionSource<SnapshotTargetInvocation>(TaskCreationOptions.RunContinuationsAsynchronously);
    await queue.EnqueueAsync(new(command,completion,token),encoded.Length,token);completions.Add(completion.Task);
   }
   return (await Task.WhenAll(completions).WaitAsync(token).ConfigureAwait(false)).ToImmutableArray();
  }catch{groupLifetime.Cancel();throw;}finally{groups.Release();}
 }
 async Task PumpAsync()
 {
  while(true){WorkLease<Work> lease;
   try{lease=await queue.DequeueAsync(owner.CleanupToken);}catch(SupervisionException error)when(error.Code=="SUPERVISION.QUEUE_DRAINED"){return;}catch(OperationCanceledException){return;}
   var work=lease.Value;bool delegated=false;
   try{
    owner.RequireAdmission();await protocol.RequireAsync(WorkerEpochEffect.DispatchEstablished,work.Caller);
    await owner.RunIoAsync(async physical=>{delegated=true;using(lease){using var linked=CancellationTokenSource.CreateLinkedTokenSource(physical,work.Caller,protocol.StopAdmission);await consumer.EvaluateAsync(work.Command,linked.Token);return true;}},work.Caller);
    work.Completion.TrySetResult(new(work.Command.Snapshot.Identity.EvaluationId,"SharedConsumerCompleted"));
   }catch(Exception error){work.Completion.TrySetResult(new(work.Command.Snapshot.Identity.EvaluationId,"TechnicalIncomplete",error.GetType().Name));}
   finally{if(!delegated)lease.Dispose();}
  }
 }
 public async ValueTask DisposeAsync()
 {
  if(Interlocked.Exchange(ref closed,1)!=0)return;queue.CloseAdmission();
  try{await Task.WhenAll(workers).WaitAsync(TimeSpan.FromSeconds(owner.Profile.JoinSeconds));}
  catch(TimeoutException){owner.FailResource("SNAPSHOT.SESSION.PHYSICAL_WORKERS_UNJOINED");throw;}
 }
}
