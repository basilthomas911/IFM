using Microsoft.Extensions.DependencyInjection;
using Ifm.SnapshotFinancialCausality;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Events;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace Ifm.SnapshotFinancialNormalRoot;
/// <summary>Independent bounded audit writer; never registers financial-frame deferred work.
/// Source encoding and production projection descriptors are unchanged; no synthetic outcome is supplied.</summary>
internal sealed class FinancialCausalAuditSink:IEsDailySnapshotDecisionSink,IEsDailyAuditRecordingDiagnostics,IAsyncDisposable
{
 readonly FinancialCausalWorkRegistry messages;readonly SnapshotFinancialClock clock;readonly AttemptSupervisor owner;readonly EsDailyBoundedAuditSink actual;bool started;
 readonly TaskCompletionSource<Func<EsDailyAuditEvent,CancellationToken,Task<EsDailyAuditAppendReceipt>>> independentAppend=new(TaskCreationOptions.RunContinuationsAsynchronously);
 readonly FinancialWorkflowObservation observation=new();
 internal void BeginObservation(System.Collections.Immutable.ImmutableArray<EsDailyStrategySnapshot> snapshots)=>observation.Begin(snapshots);
 internal FinancialObservedWorkflowFacts CompleteObservation()=>observation.Complete();
 internal void AbandonObservation()=>observation.Abandon();
 internal FinancialCausalAuditSink(FinancialCausalWorkRegistry messages,SnapshotFinancialClock clock,AttemptSupervisor owner,EsDailyAuditSinkOptions options,EsDailyCanonicalLimits limits,int maximumGroups,int maximumEvaluations,EsDailySnapshotAuditAppender appender)
 :this(messages,clock,owner,options,limits,maximumGroups,maximumEvaluations,appender.TryAppendAsync){}
 internal FinancialCausalAuditSink(FinancialCausalWorkRegistry messages,SnapshotFinancialClock clock,AttemptSupervisor owner,EsDailyAuditSinkOptions options,EsDailyCanonicalLimits limits,int maximumGroups,int maximumEvaluations,Func<EsDailyAuditEvent,CancellationToken,Task<EsDailyAuditAppendReceipt>> actualAppend)
 {
  messages.RequireOriginalOwner(clock,owner);this.messages=messages;this.clock=clock;this.owner=owner;
  actual=new(AppendAsync,options,limits,owner.PhysicalTime);append=actualAppend;
 }
 readonly Func<EsDailyAuditEvent,CancellationToken,Task<EsDailyAuditAppendReceipt>> append;
 public EsDailyAuditSinkStatus Status=>actual.Status;
 internal Task WriterCompletion=>actual.WriterCompletion;
 internal async Task StartAsync(CancellationToken token)
 {
  owner.RequireAdmission();if(started)throw new InvalidOperationException("FINANCIAL.AUDIT.ONE_SHOT_START_REQUIRED");
  await FinancialIndependentAuditLaunch.Start(actual.StartAsync,token).ConfigureAwait(false);
  try{owner.TrackEstablishedEffect(actual.WriterCompletion);started=true;}catch{await actual.StopAsync(owner.CleanupToken).ConfigureAwait(false);throw;}
 }
 internal void BindIndependentAppend(Func<EsDailyAuditEvent,CancellationToken,Task<EsDailyAuditAppendReceipt>> operation)
 {ArgumentNullException.ThrowIfNull(operation);if(!started||!independentAppend.TrySetResult(operation))throw new InvalidOperationException("FINANCIAL.AUDIT.ONE_INDEPENDENT_OWNER_REQUIRED");}
 public ValueTask RecordSnapshotAsync(EsDailyStrategySnapshot snapshot,CancellationToken token){observation.Snapshot(snapshot);return actual.RecordSnapshotAsync(snapshot,token);}
 public ValueTask RecordAsync(EsDailyStrategySnapshot snapshot,EsDailyOperatorResult result,CancellationToken token){observation.Result(snapshot,result);return actual.RecordAsync(snapshot,result,token);}
 async Task<EsDailyAuditAppendReceipt> AppendAsync(EsDailyAuditEvent source,CancellationToken token)
 {var operation=await independentAppend.Task.WaitAsync(token).ConfigureAwait(false);return await operation(source,token).ConfigureAwait(false);}
 internal async Task<EsDailyAuditSinkStatus> DrainCurrentFrameAsync(CancellationToken token)
 {await actual.DrainAsync(token).ConfigureAwait(false);return actual.Status;}
 internal Task StopAsync(CancellationToken token)=>actual.StopAsync(token);
 public ValueTask DisposeAsync()=>actual.DisposeAsync();
}

