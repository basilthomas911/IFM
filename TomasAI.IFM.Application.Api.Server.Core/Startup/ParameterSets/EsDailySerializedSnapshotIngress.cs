using Microsoft.Extensions.Hosting;
using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

public sealed record EsDailySnapshotEntryDiagnostic(string FullSourceKey,EsDailySnapshotSourceIdentity? SourceIdentity,string? SuppliedSourceKey,ImmutableArray<string> SnapshotIds,string Disposition,string? FailureCategory,string? FailureMessage);

/// <summary>Both live source kinds freeze facts synchronously, then share one bounded entry worker. Exit processing never waits here.</summary>
public sealed class EsDailySerializedSnapshotIngress : IEsDailyRealtimeSnapshotIngress,IHostedService
{
 readonly IEsDailyPreparedSnapshotIngress capture;
 readonly TimeProvider clock;
 readonly EsDailyEntryWorkflowWindow entryWindow;
 readonly object diagnosticGate=new();readonly Queue<EsDailySnapshotEntryDiagnostic> diagnostics=[];
 public ImmutableArray<EsDailySnapshotEntryDiagnostic> Diagnostics{get{lock(diagnosticGate)return diagnostics.ToImmutableArray();}}
 EsDailySnapshotIngressReceipt? lastReceipt;
 public EsDailySnapshotIngressReceipt? LastDispatchReceipt=>Volatile.Read(ref lastReceipt);
 public EsDailySnapshotSerialDispatcher<EsDailySnapshotIngressReceipt> Dispatcher {get;}
 public EsDailySerializedSnapshotIngress(IEsDailyPreparedSnapshotIngress capture,EsDailySnapshotSerialOptions options,TimeProvider physical):this(capture,options,physical,null){}
 public EsDailySerializedSnapshotIngress(IEsDailyPreparedSnapshotIngress capture,EsDailySnapshotSerialOptions options,TimeProvider physical,TimeProvider? entryClock)
 {
  this.capture=capture;clock=entryClock??physical;entryWindow=new(maximumSignalAge:options.MaximumQueueAge);Dispatcher=new(DispatchAsync,options,physical,ObserveCompletion);
 }
 void ObserveCompletion(EsDailySnapshotPreparedBatch batch,EsDailySnapshotDispatchResult<EsDailySnapshotIngressReceipt> result)
 {
  var diagnostic=new EsDailySnapshotEntryDiagnostic(batch.FullSourceKey,batch.SourceIdentity,batch.SuppliedSourceKey,batch.Commands.Select(c=>c.Snapshot.Identity.SnapshotId).ToImmutableArray(),result.Disposition,result.FailureCategory,result.FailureMessage);
  lock(diagnosticGate){diagnostics.Enqueue(diagnostic);while(diagnostics.Count>64)diagnostics.Dequeue();}
 }
 async ValueTask<EsDailySnapshotIngressReceipt> DispatchAsync(EsDailySnapshotPreparedBatch batch,CancellationToken token)
 {
  var cut=batch.Commands[0].Snapshot.ObservationCut.Value;
  var generated=cut?.GeneratedNs.Value?.ExactText??cut?.SignalCreatedNs.Value?.ExactText;
  if(!long.TryParse(generated,out var generatedNs))return new("GenerationTimeUnavailable",0,0);
  if(entryWindow.Rejection(generatedNs,NowNs()) is{} rejection)return new(rejection,0,0);
  var receipt=await capture.DispatchPreparedAsync(batch,token).ConfigureAwait(false);Volatile.Write(ref lastReceipt,receipt);
  if(receipt.Disposition=="TechnicalDispatchFailure")throw new InvalidOperationException("ES_DAILY.ENTRY_DISPATCH_FAILED: "+string.Join(",",receipt.Failures.Select(f=>f.Category).Distinct().Take(4)));
  return receipt;
 }
 public EsDailySnapshotIngressReceipt Enqueue(EsDailySnapshotIngressRequest request,CancellationToken cancellationToken=default)
 {
  if(request.DeliveryKind is EsDailyDeliveryKind.LiveCompletion or EsDailyDeliveryKind.CaseFeedCompletion or EsDailyDeliveryKind.LivePriceObservation or EsDailyDeliveryKind.CaseFeedPriceObservation)
   if(entryWindow.Rejection(request.Trigger.GeneratedNs??request.Trigger.SignalCreatedNs,NowNs()) is{} rejection)return new(rejection,0,0);
  var prepared=capture.Prepare(request);
  if(prepared.Batch is not {} batch)return prepared.Receipt;
  var ticket=Dispatcher.TryEnqueue(batch,cancellationToken);
  if(ticket.Disposition!="Queued")ObserveCompletion(batch,new(ticket.Disposition));
  // The owned worker observes all failures through its status/ticket. Intake deliberately does not await the workflow.
  return prepared.Receipt with{Disposition=ticket.Disposition};
 }
 public ValueTask<EsDailySnapshotIngressReceipt> ReceiveAsync(EsDailySnapshotIngressRequest request,CancellationToken cancellationToken=default)=>ValueTask.FromResult(Enqueue(request,cancellationToken));
 long NowNs()=>checked((clock.GetUtcNow().UtcTicks-DateTime.UnixEpoch.Ticks)*100);
 public Task StartAsync(CancellationToken cancellationToken)=>Dispatcher.StartAsync();
 public async Task StopAsync(CancellationToken cancellationToken)
 {
  if(!await Dispatcher.StopAsync(cancellationToken).ConfigureAwait(false))throw new TimeoutException("ES_DAILY.ENTRY_WORKER_NOT_JOINED; active snapshot ownership remains retained.");
 }
}
