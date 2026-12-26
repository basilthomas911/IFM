using System.Collections.Immutable;
using System.Text.Json;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
public sealed class SerialDispatcherTests
{
 static readonly EsDailyCanonicalLimits Limits=new(128,4*1024*1024,100000);
 static EsDailyClockMapping Clock(){var n=new EsDailyNumber(EsDailyNumericType.Int64,"nanoseconds","SyntheticControlled.TransportTest",ExactText:"1");return new("SyntheticIdentity","1","UTC","UTC","UTC",n,n,n,n);}
 static EsDailySnapshotSerialOptions Options(int count=8,TimeSpan? age=null,TimeSpan? execution=null,TimeSpan? join=null)=>new(count,256L*1024*1024,age??TimeSpan.FromSeconds(2),execution??TimeSpan.FromSeconds(2),join??TimeSpan.FromSeconds(2));
 static EsDailySnapshotIngressRequest Request(string kind="ITI",Guid? id=null)=>new(new("TransportTest","ES.Daily",id??Guid.NewGuid(),SourceEpoch:Guid.Empty.ToString("D"),SourceOrdinal:1,EventNs:1,KnowledgeCutNs:1,CapturedNs:1,PublicationKind:kind,PublicationId:kind,SignalCreatedNs:1,OriginalCreatedOnNs:1),kind=="ITI"?EsDailyDeliveryKind.LiveCompletion:EsDailyDeliveryKind.LivePriceObservation);
 static EsDailySnapshotPreparedBatch Batch(string key)=>new EsDailySnapshotIngress(new Reader(),new Discard(),_=>Clock(),Limits).Prepare(Request(key)).Batch!;
 sealed class Reader:IEsDailySnapshotSourceViewReader{public EsDailySnapshotSourceView? Read(EsDailySnapshotCaptureTrigger trigger)=>null;}
 sealed class Discard:IEsDailySnapshotCommandDispatcher{public ValueTask DispatchAsync(EvaluateEsDailyStrategySnapshotCommand command,CancellationToken token)=>ValueTask.CompletedTask;}
 static TaskCompletionSource Signal()=>new(TaskCreationOptions.RunContinuationsAsynchronously);
 [Fact]public async Task SharedFifoRetainsSingleActiveGroupAndFinancialExitContinues()
 {
  var release=Signal();var entered=Signal();var order=new List<string>();int active=0,max=0;
  var queue=new EsDailySnapshotSerialDispatcher<string>(async(batch,token)=>{var n=Interlocked.Increment(ref active);max=Math.Max(max,n);lock(order)order.Add(batch.FullSourceKey);entered.TrySetResult();await release.Task;Interlocked.Decrement(ref active);return batch.FullSourceKey;},Options(),TimeProvider.System);
  await queue.StartAsync();var iti=Batch("ITI");var price=Batch("PRICE");var first=queue.TryEnqueue(iti);await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));var second=queue.TryEnqueue(price);
  var epoch=Guid.NewGuid();var day=new DateOnly(2024,12,4);var at=new DateTime(2024,12,4,15,0,0,DateTimeKind.Utc);var ns=(at.Ticks-DateTime.UnixEpoch.Ticks)*100;
  var input=new EsDailyFillProtectionInput(Guid.NewGuid(),EsDailyPolicyIds.Morning,"ES20241220",day,epoch,1,10,ns,10,10,null,at.AddHours(1),at.AddHours(6),null,true);
  var monitor=EsDailyMonitoring.Start(input,Guid.NewGuid(),6000,ns,11,10,true,at.AddHours(1));Assert.Null(monitor.ExitReason);
  // Ordered raw frames, with no ITI or workflow event: raise the actual trailing stop, then cross it.
  monitor=EsDailyMonitoring.Observe(monitor,new(epoch,"ES20241220",day,11,ns+100,6010,1));Assert.Equal(6000,monitor.Stop);Assert.Null(monitor.ExitReason);
  monitor=EsDailyMonitoring.Observe(monitor,new(epoch,"ES20241220",day,12,ns+200,5999.75m,1));Assert.Equal("PLAN.ES_DAILY.TRAILING_STOP",monitor.ExitReason);Assert.Equal(12,monitor.ExitOrdinal);
  Assert.False(first.Completion.IsCompleted);Assert.False(second.Completion.IsCompleted);Assert.Single(order);Assert.Equal(2,queue.Status.OwnedBatches);release.SetResult();
  Assert.Equal("Completed",(await first.Completion).Disposition);Assert.Equal("Completed",(await second.Completion).Disposition);Assert.Equal(new[]{iti.FullSourceKey,price.FullSourceKey},order);Assert.Equal(1,max);Assert.True(await queue.StopAsync());Assert.Equal(0,queue.Status.DeclaredBytes);
 }
 [Fact]public async Task NormalWorkerRetainsBoundedPerSourceFailureDiagnosticsWithoutDetachedTasks()
 {
  var capture=new EsDailySnapshotIngress(new Reader(),new FailingDispatcher(),_=>Clock(),Limits);var normal=new EsDailySerializedSnapshotIngress(capture,Options(),TimeProvider.System);await normal.StartAsync(default);
  var request=Request("PRICE");Assert.Equal("Queued",normal.Enqueue(request).Disposition);await normal.Dispatcher.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(2));var diagnostic=Assert.Single(normal.Diagnostics);Assert.Equal(request.Trigger.OriginalTriggerId,diagnostic.SourceIdentity!.OriginalTriggerId);Assert.Equal(4,diagnostic.SnapshotIds.Length);Assert.Equal("DispatchFailed",diagnostic.Disposition);Assert.Equal("InvalidOperationException",diagnostic.FailureCategory);Assert.Contains("FixtureFailure",diagnostic.FailureMessage);Assert.Equal("TechnicalDispatchFailure",normal.LastDispatchReceipt!.Disposition);Assert.Equal(1,normal.Dispatcher.Status.Failed);await normal.StopAsync(default);
 }
 sealed class FailingDispatcher:IEsDailySnapshotCommandDispatcher{public ValueTask DispatchAsync(EvaluateEsDailyStrategySnapshotCommand command,CancellationToken token)=>throw new FixtureFailure();}
 sealed class FixtureFailure:Exception;
 [Fact]public async Task NormalWorkerAttributesExpiredAndCancelledIntentAndBoundsDiagnostics()
 {
  var held=new HeldDispatcher();var capture=new EsDailySnapshotIngress(new Reader(),held,_=>Clock(),Limits);var normal=new EsDailySerializedSnapshotIngress(capture,Options(age:TimeSpan.FromSeconds(1)),TimeProvider.System);await normal.StartAsync(default);
  normal.Enqueue(Request("active"));await held.Entered.Task.WaitAsync(TimeSpan.FromSeconds(2));var stale=Request("stale");normal.Enqueue(stale);using var token=new CancellationTokenSource();var cancelled=Request("cancelled");normal.Enqueue(cancelled,token.Token);token.Cancel();await Task.Delay(1050);held.Release.SetResult();await normal.Dispatcher.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(2));
  Assert.Contains(normal.Diagnostics,d=>d.SourceIdentity?.OriginalTriggerId==stale.Trigger.OriginalTriggerId&&d.Disposition=="Expired");Assert.Contains(normal.Diagnostics,d=>d.SourceIdentity?.OriginalTriggerId==cancelled.Trigger.OriginalTriggerId&&d.Disposition=="CancelledBeforeDispatch");Assert.Equal(4,held.Calls);await normal.StopAsync(default);
  // Admission is retired: bounded diagnostics retain evidence, never executable batches or unbounded continuations.
  for(var i=0;i<70;i++)Assert.Equal("AdmissionClosed",normal.Enqueue(Request("retired"+i)).Disposition);
  Assert.Equal(64,normal.Diagnostics.Length);Assert.All(normal.Diagnostics,d=>Assert.Equal("AdmissionClosed",d.Disposition));Assert.Equal(0,normal.Dispatcher.Status.OwnedBatches);
 }
 sealed class HeldDispatcher:IEsDailySnapshotCommandDispatcher{public readonly TaskCompletionSource Entered=Signal(),Release=Signal();public int Calls;public ValueTask DispatchAsync(EvaluateEsDailyStrategySnapshotCommand command,CancellationToken token){Interlocked.Increment(ref Calls);Entered.TrySetResult();return new(Release.Task);}}
 [Fact]public async Task OverflowCannotRetryAndShutdownKeepsActualUnjoinedOwnership()
 {
  var entered=Signal();var release=Signal();int calls=0;var queue=new EsDailySnapshotSerialDispatcher<int>(async(b,t)=>{calls++;entered.SetResult();await release.Task;return calls;},Options(1,join:TimeSpan.FromMilliseconds(30)),TimeProvider.System);
  await queue.StartAsync();var first=queue.TryEnqueue(Batch("first"));await entered.Task;var dropped=Batch("overflow");Assert.Equal("Overflow",queue.TryEnqueue(dropped).Disposition);Assert.Equal("DuplicateBatch",queue.TryEnqueue(dropped).Disposition);
  Assert.False(await queue.StopAsync());Assert.False(queue.Status.Joined);Assert.Equal(1,queue.Status.OwnedBatches);Assert.True(queue.Status.DeclaredBytes>0);release.SetResult();Assert.Equal("CompletedAfterCancellation",(await first.Completion).Disposition);Assert.True(await queue.StopAsync());Assert.Equal(1,calls);
 }
 [Fact]public async Task ExpiryAndCancellationRemoveIntentWithoutReplay()
 {
  var entered=Signal();var release=Signal();int calls=0;var queue=new EsDailySnapshotSerialDispatcher<int>(async(b,t)=>{calls++;entered.SetResult();await release.Task;return calls;},Options(age:TimeSpan.FromMilliseconds(20)),TimeProvider.System);await queue.StartAsync();
  var first=queue.TryEnqueue(Batch("active"));await entered.Task;var stale=queue.TryEnqueue(Batch("stale"));using var cancellation=new CancellationTokenSource();var cancelled=queue.TryEnqueue(Batch("cancel"),cancellation.Token);cancellation.Cancel();await Task.Delay(35);release.SetResult();await first.Completion;
  Assert.Equal("Expired",(await stale.Completion).Disposition);Assert.Equal("CancelledBeforeDispatch",(await cancelled.Completion).Disposition);Assert.Equal(1,calls);Assert.True(await queue.StopAsync());
 }
 [Fact]public async Task FailureDoesNotRetryAndNextGroupStillExecutes()
 {
  int calls=0;var queue=new EsDailySnapshotSerialDispatcher<int>((b,t)=>{if(++calls==1)throw new InvalidOperationException("explicit bounded fixture failure");return ValueTask.FromResult(calls);},Options(),TimeProvider.System);await queue.StartAsync();var one=queue.TryEnqueue(Batch("one"));var two=queue.TryEnqueue(Batch("two"));Assert.Equal("DispatchFailed",(await one.Completion).Disposition);Assert.Equal(2,(await two.Completion).Value);Assert.Equal(1,queue.Status.Failed);Assert.True(await queue.StopAsync());
 }
 [Fact]public async Task CaptureOccursBeforeQueueAndBothKindsProduceActualTwentyDecisions()
 {
  using var evaluator=new HistoricalSnapshotWorkflowEvaluator(Limits,TimeProvider.System,TimeSpan.FromSeconds(2),16,100);var dispatcher=new ActualDispatcher(evaluator);var original=new MutableReader();var capture=new EsDailySnapshotIngress(original,dispatcher,_=>Clock(),Limits);var shared=new EsDailySerializedSnapshotIngress(capture,Options(),TimeProvider.System);await shared.StartAsync(default);
  Assert.Equal("Queued",shared.Enqueue(Request("ITI")).Disposition);Assert.Equal("Queued",shared.Enqueue(Request("PRICE")).Disposition);original.ReadAllowed=false;await shared.Dispatcher.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(5));
  Assert.Equal(2,original.Reads);Assert.Equal(8,dispatcher.Commands.Count);Assert.Equal(40,dispatcher.Decisions.Count);Assert.Equal(2,dispatcher.Commands.Select(c=>c.Snapshot.Identity.GroupId).Distinct().Count());await shared.StopAsync(default);
 }
 sealed class MutableReader:IEsDailySnapshotSourceViewReader{public int Reads;public bool ReadAllowed=true;public EsDailySnapshotSourceView? Read(EsDailySnapshotCaptureTrigger trigger){Assert.True(ReadAllowed);Reads++;return null;}}
 sealed class ActualDispatcher(HistoricalSnapshotWorkflowEvaluator evaluator):IEsDailySnapshotCommandDispatcher
 {
  public readonly List<EvaluateEsDailyStrategySnapshotCommand> Commands=[];public readonly List<EsDailyOperatorResult> Decisions=[];
  readonly object gate=new();readonly Dictionary<string,List<(EvaluateEsDailyStrategySnapshotCommand,TaskCompletionSource)>> groups=[];
  public async ValueTask DispatchAsync(EvaluateEsDailyStrategySnapshotCommand command,CancellationToken token){TaskCompletionSource done=new(TaskCreationOptions.RunContinuationsAsynchronously);List<(EvaluateEsDailyStrategySnapshotCommand,TaskCompletionSource)>? run=null;lock(gate){Commands.Add(command);if(!groups.TryGetValue(command.Snapshot.Identity.GroupId,out var batch))groups[command.Snapshot.Identity.GroupId]=batch=[];batch.Add((command,done));if(batch.Count==4)run=batch;}if(run is not null){try{var result=await evaluator.EvaluateGroupAsync(run.Select(x=>x.Item1).ToArray(),token);lock(gate)Decisions.AddRange(result.Decisions);foreach(var member in run)member.Item2.SetResult();}catch(Exception e){foreach(var member in run)member.Item2.SetException(e);}}await done.Task;}
 }
 [Fact]public void RecoveryUnknownDuplicateAndFullIdentityConflictAreExplicit()
 {
  var ingress=new EsDailySnapshotIngress(new Reader(),new Discard(),_=>Clock(),Limits);var request=Request();Assert.Null(ingress.Prepare(request with{DeliveryKind=EsDailyDeliveryKind.Recovery}).Batch);Assert.Null(ingress.Prepare(request with{DeliveryKind=EsDailyDeliveryKind.Unknown}).Batch);Assert.NotNull(ingress.Prepare(request).Batch);Assert.Equal("Duplicate",ingress.Prepare(request).Receipt.Disposition);Assert.Equal("ConflictingDuplicate",ingress.Prepare(request with{Trigger=request.Trigger with{PublicationId="different-full-key"}}).Receipt.Disposition);
 }
 [Fact]public void CanonicalSourceTupleSeparatesSlashDelimitedComponentsAndRejectsSameTriggerConflict()
 {
  var ingress=new EsDailySnapshotIngress(new Reader(),new Discard(),_=>Clock(),Limits);var one=Request();one=one with{Trigger=one.Trigger with{Namespace="a/b",EvaluationScopeId="c"}};var two=one with{Trigger=one.Trigger with{Namespace="a",EvaluationScopeId="b/c"}};
  Assert.Equal($"{one.Trigger.Namespace}/{one.Trigger.EvaluationScopeId}",$"{two.Trigger.Namespace}/{two.Trigger.EvaluationScopeId}");var a=ingress.Prepare(one).Batch!;var b=ingress.Prepare(two).Batch!;Assert.NotEqual(a.FullSourceKey,b.FullSourceKey);Assert.Equal("a/b",a.SourceIdentity!.Namespace);Assert.Equal("b/c",b.SourceIdentity!.EvaluationScope);
  Assert.Equal("ConflictingDuplicate",ingress.Prepare(one with{Trigger=one.Trigger with{PublicationId="new/full/key"}}).Receipt.Disposition);
 }
 [Fact]public async Task ForeignCaptureCannotDispatchAndBatchCannotDispatchTwice()
 {
  var one=new EsDailySnapshotIngress(new Reader(),new Discard(),_=>Clock(),Limits);var two=new EsDailySnapshotIngress(new Reader(),new Discard(),_=>Clock(),Limits);var batch=one.Prepare(Request()).Batch!;await Assert.ThrowsAsync<InvalidOperationException>(async()=>await two.DispatchPreparedAsync(batch));Assert.Equal(4,(await one.DispatchPreparedAsync(batch)).DispatchAttempts);Assert.Equal("DuplicateDispatch",(await one.DispatchPreparedAsync(batch)).Disposition);
 }
}



