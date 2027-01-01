using TomasAI.IFM.Application.Storage.EsDailySnapshot.Binary;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
public sealed partial class EsDailyBoundedAuditSink
{
 Func<IReadOnlyList<EsDailyBinaryAuditEvaluation>,CancellationToken,Task<EsDailyBinaryAuditAppendReceipt>>? binaryAppend;
 /// <summary>Cold binding only. Runtime evidence never falls back to legacy JSON persistence.</summary>
 public void BindBinaryRuntimeAppend(Func<IReadOnlyList<EsDailyBinaryAuditEvaluation>,CancellationToken,Task<EsDailyBinaryAuditAppendReceipt>> appendBinary)
 {
  ArgumentNullException.ThrowIfNull(appendBinary);
  lock(gate){if(started||binaryAppend is not null)throw new InvalidOperationException("Binary runtime audit must be bound once before startup.");binaryAppend=appendBinary;}
 }
 static bool SameBinaryScope(TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime.EsDailyRuntimeGroupResult first,TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime.EsDailyRuntimeGroupResult next)=>first.Group.Trigger.Namespace==next.Group.Trigger.Namespace&&first.Group.Trigger.EvaluationScopeId==next.Group.Trigger.EvaluationScopeId&&first.Group.Trigger.SourceEpoch==next.Group.Trigger.SourceEpoch;
 async Task ProcessBinary(IReadOnlyList<Fact> facts)
 {
  var activeStarted=physical.GetTimestamp();
  var evaluations=new List<EsDailyBinaryAuditEvaluation>(facts.Count*4);
  foreach(var fact in facts)evaluations.AddRange(EsDailyRuntimeBinaryAuditEvidence.Capture(fact.Runtime!));
  var expectedSnapshots=evaluations.Count(e=>e.Snapshot is not null);var expectedRouting=evaluations.Count-expectedSnapshots;var expectedDecisions=evaluations.Sum(e=>e.Decisions.Length);var expectedEvents=expectedSnapshots*2+expectedDecisions+expectedRouting;
  using var ownedScope=Volatile.Read(ref appendScope)?.Invoke();
  using var attempt=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
  var began=physical.GetTimestamp();lock(gate)appendDeadlineUtc=physical.GetUtcNow()+options.AppendTimeout;
  try
  {
   var task=binaryAppend!(evaluations,attempt.Token);lock(gate)activeAppend=task;
   EsDailyBinaryAuditAppendReceipt receipt;
   try
   {
    var remaining=options.AppendTimeout-physical.GetElapsedTime(began);if(remaining<=TimeSpan.Zero)throw new TimeoutException("Binary append deadline elapsed during dispatch.");
    receipt=await task.WaitAsync(remaining,physical,lifetime.Token).ConfigureAwait(false);
   }
   catch(TimeoutException)
   {
    attempt.Cancel();lock(gate){unconfirmed+=expectedEvents;Diagnostic("BinaryAppendTimeout","Binary source/read-model transaction commitment is unconfirmed.",null,null);}
    try{await task.WaitAsync(options.AppendJoinTimeout,physical,CancellationToken.None).ConfigureAwait(false);}
    catch(TimeoutException){lock(gate){writerFault=true;accepting=false;Diagnostic("BinaryAppendUnjoined","Binary append did not join; no second writer is started.",null,null);}queue.Writer.TryComplete();}
    catch(Exception){ }
    return;
   }
   lock(gate)
   {
    if(!receipt.Committed||receipt.Snapshots!=expectedSnapshots||receipt.Decisions!=expectedDecisions||receipt.Finalized!=expectedSnapshots||receipt.RoutingRecords!=expectedRouting||receipt.SourceEvents!=expectedEvents)
    {unconfirmed+=expectedEvents;deliveryUnconfirmed+=evaluations.Count;Diagnostic("BinaryAppendUnconfirmed","Binary transaction receipt does not confirm the complete actual source and read-model batch.",null,null);return;}
    committed+=receipt.SourceEvents;finalized+=receipt.Finalized;
    binaryCommittedBatches++;binaryEncodedBytes+=receipt.EncodedBytes;binaryEncodeMilliseconds+=receipt.EncodeMilliseconds;binaryDatabaseMilliseconds+=receipt.DatabaseMilliseconds;binaryActiveWriteMilliseconds+=physical.GetElapsedTime(activeStarted).TotalMilliseconds;
   }
  }
  catch(OperationCanceledException) when(lifetime.IsCancellationRequested){lock(gate)unconfirmed+=expectedEvents;throw;}
  catch(Exception error){lock(gate){unconfirmed+=expectedEvents;Diagnostic("BinaryAppendFailure",error.GetType().Name+": "+error.Message,null,null);}}
  finally{lock(gate)if(activeAppend?.IsCompleted==true)activeAppend=null;}
 }
}
