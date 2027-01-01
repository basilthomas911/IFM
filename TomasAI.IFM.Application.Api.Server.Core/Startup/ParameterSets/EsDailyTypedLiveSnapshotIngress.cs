using Microsoft.Extensions.Hosting;
using System.Threading.Channels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Producer returns after bounded admission; financial response waits never occupy the market-data pump.</summary>
public interface IEsDailyRealtimeSnapshotIngress:IEsDailySnapshotIngress
{
 EsDailySnapshotIngressReceipt Enqueue(EsDailySnapshotIngressRequest request,CancellationToken cancellationToken=default);
}
public interface IEsDailyTypedLiveRuntimeProvider
{
 /// <summary>Return an already resident, qualified runtime; never initialize actors or fetch authority per trigger.</summary>
 EsDailyTypedLiveRuntime? Read(EsDailySnapshotCaptureTrigger trigger);
}
public sealed class EsDailyUnavailableTypedLiveRuntimeProvider:IEsDailyTypedLiveRuntimeProvider
{
 public EsDailyTypedLiveRuntime? Read(EsDailySnapshotCaptureTrigger trigger)=>null;
}
/// <summary>Host qualification explicitly selects a nonfinancial source role or supplies the actual financial/cache/protection owner. There is no implicit fallback.</summary>
public sealed class EsDailyTypedLiveRuntime
{
 public EsDailyTypedFinancialBinding? Financial {get;}
 public bool FinancialExecutionEnabled=>Financial is not null;
 public EsDailyTypedFinancialAdapter Adapter {get;}
 public EsDailyTypedWorkflowSession Session {get;}
 public string QualificationReference {get;}
 public EsDailyTypedLiveRuntime(EsDailyTypedWorkflowSession session,EsDailyTypedFinancialBinding financial,EsDailyCanonicalLimits limits,string qualificationReference)
 {
  ArgumentNullException.ThrowIfNull(session);ArgumentNullException.ThrowIfNull(financial);ArgumentException.ThrowIfNullOrWhiteSpace(qualificationReference);
  if(financial.ReadCachedFinancialInput is null||financial.ObserveRuntime is null||financial.AsyncHandoff is null)throw new ArgumentException("Live routing requires combined cached financial input, normal durable proposal evidence and actual asynchronous broker-response ownership.",nameof(financial));
  Session=session;Financial=financial;Adapter=new(session,limits,financial);QualificationReference=qualificationReference;
 }
 private EsDailyTypedLiveRuntime(EsDailyTypedWorkflowSession session,EsDailyCanonicalLimits limits,string qualificationReference)
 {
  ArgumentNullException.ThrowIfNull(session);ArgumentNullException.ThrowIfNull(limits);ArgumentException.ThrowIfNullOrWhiteSpace(qualificationReference);
  Session=session;Adapter=new(session,limits);QualificationReference=qualificationReference;
 }
 /// <summary>Explicit source-only qualification. No financial owner, authority lookup, submission port or material lifetime is constructed.</summary>
 public static EsDailyTypedLiveRuntime CreateNonfinancial(EsDailyTypedWorkflowSession session,EsDailyCanonicalLimits limits,string qualificationReference)=>new(session,limits,qualificationReference);
}
public sealed record EsDailyTypedLiveOutcome(EsDailySnapshotCaptureTrigger Trigger,EsDailyStrategyRoutingResult Routing,EsDailyRuntimeGroupResult? Workflow=null);
public interface IEsDailyTypedLiveOutcomePublisher
{
 /// <summary>Bounded nonblocking observation; transport/persistence executes outside the strategy path.</summary>
 void Observe(EsDailyTypedLiveOutcome outcome);
}
/// <summary>Observable bounded status, not a substitute for qualification of normal UI/event persistence consumers.</summary>
public sealed class EsDailyTypedLiveOutcomeMemory:IEsDailyTypedLiveOutcomePublisher
{
 EsDailyTypedLiveOutcome? latest;long count,observerFailures;
 public EsDailyTypedLiveOutcome? Latest=>Volatile.Read(ref latest);
 public long Count=>Interlocked.Read(ref count);
 public long ObserverFailures=>Interlocked.Read(ref observerFailures);
 public event Action<EsDailyTypedLiveOutcome>? Reported;
 public void Observe(EsDailyTypedLiveOutcome outcome)
 {
  Volatile.Write(ref latest,outcome);Interlocked.Increment(ref count);
  if(Reported is not {} observers)return;
  foreach(Action<EsDailyTypedLiveOutcome> observer in observers.GetInvocationList())try{observer(outcome);}catch{Interlocked.Increment(ref observerFailures);}
 }
}

/// <summary>Shared typed live ITI/milestone owner: at most one full workflow, no canonical capture fanout or durable intent queue.</summary>
public sealed class EsDailyTypedLiveSnapshotIngress:IEsDailyRealtimeSnapshotIngress,IHostedService
{
 sealed record Work(EsDailySnapshotCaptureTrigger Trigger,EsDailyTypedSnapshotInputs Inputs,EsDailyTypedLiveRuntime Runtime,CancellationToken Admission);
 readonly TimeProvider clock;readonly EsDailyEntryWorkflowWindow entryWindow;
 readonly IEsDailySnapshotSourceViewReader source;readonly IEsDailyTypedLiveRuntimeProvider runtimes;readonly IEsDailyTypedLiveOutcomePublisher observer;
 readonly Channel<Work> work=Channel.CreateBounded<Work>(new BoundedChannelOptions(1){SingleReader=true,FullMode=BoundedChannelFullMode.Wait});
 readonly object identityGate=new();readonly Dictionary<(string,string,Guid),EsDailySnapshotCaptureTrigger> seen=[];readonly Queue<(string,string,Guid)> identities=[];
 readonly Dictionary<(string,string,string,string),EsDailyField<EsDailyInstrumentSession>> calendars=[];
 Task? worker;int active,started,stopping;
 public bool IsEvaluating=>Volatile.Read(ref active)!=0;
 public EsDailyTypedLiveSnapshotIngress(IEsDailySnapshotSourceViewReader source,IEsDailyTypedLiveRuntimeProvider runtimes,IEsDailyTypedLiveOutcomePublisher observer,TimeProvider? clock=null,TimeSpan? maximumSignalAge=null)
 {this.source=source;this.runtimes=runtimes;this.observer=observer;this.clock=clock??TimeProvider.System;entryWindow=new(maximumSignalAge:maximumSignalAge);}
 public ValueTask<EsDailySnapshotIngressReceipt> ReceiveAsync(EsDailySnapshotIngressRequest request,CancellationToken cancellationToken=default)=>ValueTask.FromResult(Enqueue(request,cancellationToken));
 public EsDailySnapshotIngressReceipt Enqueue(EsDailySnapshotIngressRequest request,CancellationToken cancellationToken=default)
 {
  cancellationToken.ThrowIfCancellationRequested();var trigger=request.Trigger;
  if(request.DeliveryKind is not (EsDailyDeliveryKind.LiveCompletion or EsDailyDeliveryKind.CaseFeedCompletion or EsDailyDeliveryKind.LivePriceObservation or EsDailyDeliveryKind.CaseFeedPriceObservation))return new("NonExecutableDelivery",0,0);
  if(Volatile.Read(ref started)==0||Volatile.Read(ref stopping)!=0)return Failure(trigger,"LIVE_ENTRY_OWNER_NOT_RUNNING","The shared typed strategy entry owner is not running.");
  if(EntryRejection(trigger) is {} expired)return new(expired,0,0);
  var key=(trigger.Namespace,trigger.EvaluationScopeId,trigger.OriginalTriggerId);
  var header=trigger with{CapturedNs=null,KnowledgeCutNs=null,InstrumentFacts=null};
  lock(identityGate)
  {
   if(seen.TryGetValue(key,out var prior))return prior==header?new("Duplicate",0,0):Failure(trigger,"SOURCE_IDENTITY_CONFLICT","The source identity was already observed with conflicting event evidence.");
   seen.Add(key,header);identities.Enqueue(key);while(identities.Count>256)seen.Remove(identities.Dequeue());
  }
  var calendarKey=(trigger.Namespace,trigger.EvaluationScopeId,trigger.InstrumentFacts?.Value?.Contract.Value??"",trigger.InstrumentFacts?.Value?.ValueDate.Value??"");
  lock(identityGate)if(calendars.TryGetValue(calendarKey,out var retainedCalendar))trigger=trigger with{InstrumentFacts=EsDailyInstrumentSessionMerge.Apply(retainedCalendar,trigger.InstrumentFacts)};
  var calendarRoute=EsDailyStrategyRouter.Route(EsDailyStrategyRoutingAdapter.BuildInput(trigger,new(null,[]),Guid.Empty));
  if(calendarRoute.Kind==EsDailyRouteKind.None){observer.Observe(new(trigger,calendarRoute));return new("None",0,0);}
  EsDailyTypedLiveRuntime? runtime;
  try{runtime=runtimes.Read(trigger);}catch(Exception error){return Failure(trigger,"LIVE_RUNTIME_BINDING_FAILED",error.GetType().Name+": "+error.Message);}
  if(runtime is null)return Failure(trigger,"LIVE_QUALIFIED_FINANCIAL_BINDING_UNAVAILABLE","No qualified resident strategy runtime is bound to this source scope. An explicit nonfinancial qualification role or a qualified financial owner must be installed; no implicit fallback was used.");
  if(Interlocked.CompareExchange(ref active,1,0)!=0)
  {
   if(runtime.Financial?.AsyncHandoff?.IsPending!=true)return new("BusyNoQueue",0,0);
   lock(identityGate)if(calendars.TryGetValue(calendarKey,out var calendar))trigger=trigger with{InstrumentFacts=calendar};
   try
   {
    var blocked=runtime.Adapter.EvaluateAsync(trigger,new(null,[]),cancellationToken);
    if(!blocked.IsCompletedSuccessfully)return Failure(trigger,"LIVE_PENDING_GATE_NOT_IMMEDIATE","Pending classification did not complete synchronously; no new order was admitted.");
    var value=blocked.Result;var route=value.Evaluation.Runtime.Group.Routing!;observer.Observe(new(trigger,route,value.Evaluation.Runtime));return new(route.Kind.ToString(),0,0);
   }
   catch(Exception error){return Failure(trigger,"LIVE_PENDING_GATE_FAILED",error.GetType().Name+": "+error.Message);}
  }
  try
  {
   var view=source.Read(trigger);var publications=source.ReadAuxiliary(trigger);
   // Calendar publication enriches the event envelope before routing; native facts remain immutable.
   var session=trigger.InstrumentFacts;
   if(view?.Targets.Values.FirstOrDefault()?.InstrumentSession is {Value:{} nativeSession})session=EsDailyField<EsDailyInstrumentSession>.Present(nativeSession with{Contract=trigger.InstrumentFacts?.Value?.Contract??nativeSession.Contract,ValueDate=trigger.InstrumentFacts?.Value?.ValueDate??nativeSession.ValueDate});
   foreach(var pub in publications)if(pub.Namespace==trigger.Namespace&&pub.EvaluationScopeId==trigger.EvaluationScopeId&&pub.Contract==calendarKey.Item3&&pub.SessionDate==calendarKey.Item4&&pub.AvailableNs<=trigger.KnowledgeCutNs&&pub.EffectiveFromNs<=trigger.EventNs)
    foreach(var target in pub.Targets.Values)if(target.InstrumentSession is {} actual){session=actual;break;}
   if(session is not null){trigger=trigger with{InstrumentFacts=session};lock(identityGate){if(calendars.Count>=16)calendars.Remove(calendars.Keys.First());calendars[calendarKey]=session;}}
   var inputs=new EsDailyTypedSnapshotInputs(view,publications){FinancialExecutionDisabled=!runtime.FinancialExecutionEnabled};
   if(!work.Writer.TryWrite(new(trigger,inputs,runtime,cancellationToken))){Volatile.Write(ref active,0);return Failure(trigger,"LIVE_ENTRY_ADMISSION_UNAVAILABLE","The typed entry owner is stopping or its single work slot is occupied.");}
   return new("TypedAdmitted",0,0);
  }
  catch(Exception error){Volatile.Write(ref active,0);return Failure(trigger,"LIVE_SOURCE_CAPTURE_FAILED",error.GetType().Name+": "+error.Message);}
 }
 async Task RunAsync()
 {
  await foreach(var item in work.Reader.ReadAllAsync().ConfigureAwait(false))
  {
   try{if(EntryRejection(item.Trigger) is not null)continue;var result=await item.Runtime.Adapter.EvaluateAsync(item.Trigger,item.Inputs,item.Admission).ConfigureAwait(false);observer.Observe(new(item.Trigger,result.Evaluation.Runtime.Group.Routing!,result.Evaluation.Runtime));}
   catch(Exception error){Failure(item.Trigger,"LIVE_WORKFLOW_FAILED",error.GetType().Name+": "+error.Message);}
   finally{Volatile.Write(ref active,0);}
  }
 }
 string? EntryRejection(EsDailySnapshotCaptureTrigger trigger)
 {
  string? rejected;try{rejected=entryWindow.Rejection(trigger.GeneratedNs??trigger.SignalCreatedNs,checked((clock.GetUtcNow().UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100));}catch(Exception error)when(error is ArgumentOutOfRangeException or OverflowException){rejected="GenerationTimeUnavailable";}
  if(rejected is not null)try{observer.Observe(new(trigger,new(rejected=="GenerationTimeUnavailable"?EsDailyRouteKind.Error:EsDailyRouteKind.None,rejected,"No strategy. Realtime source intent is outside the evaluation interval or no longer current; it will not be queued or replayed.")));}catch{}
  return rejected;
 }
 EsDailySnapshotIngressReceipt Failure(EsDailySnapshotCaptureTrigger trigger,string code,string detail)
 {
  var route=new EsDailyStrategyRoutingResult(EsDailyRouteKind.Error,code,"Strategy Error — Routing. "+detail);
  try{observer.Observe(new(trigger,route));}catch{}
  return new("RoutingError",0,0,[new("Routing",code,route.Description)]);
 }
 public Task StartAsync(CancellationToken cancellationToken){cancellationToken.ThrowIfCancellationRequested();if(Interlocked.CompareExchange(ref started,1,0)==0)worker=Task.Run(RunAsync);return Task.CompletedTask;}
 public async Task StopAsync(CancellationToken cancellationToken){Volatile.Write(ref stopping,1);work.Writer.TryComplete();if(worker is {} owned)await owned.WaitAsync(cancellationToken).ConfigureAwait(false);}
}
