using System.Collections.Immutable;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;
namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;

public interface IEsDailySnapshotDecisionSink
{
 ValueTask RecordSnapshotAsync(EsDailyStrategySnapshot snapshot,CancellationToken cancellationToken)=>ValueTask.CompletedTask;
 ValueTask RecordAsync(EsDailyStrategySnapshot snapshot,EsDailyOperatorResult result,CancellationToken cancellationToken);
}
public sealed record EsDailySnapshotAuditFailure(EsDailyIdentity Identity,EsDailyOperator? Operator,string Category,string Explanation);
public interface IEsDailySnapshotWorkflowObserver
{
 ValueTask BeforeAsync(EsDailyStrategySnapshot snapshot,EsDailyOperator stage,CancellationToken cancellationToken);
 ValueTask AfterAsync(EsDailyStrategySnapshot snapshot,EsDailyOperatorResult recordedResult,CancellationToken cancellationToken);
}
public sealed record EsDailySnapshotObserverFailure(EsDailyIdentity Identity,EsDailyOperator Operator,string Boundary,string Category,string Explanation);
/// <summary>Same C# consumer seam for normal ingress and supplied snapshots. Performs no financial calls.</summary>
public sealed class EsDailySnapshotWorkflow:IEsDailySnapshotCommandConsumer
{
 readonly IEsDailySnapshotDecisionSink sink;readonly Func<long> physicalClockNs;readonly EsDailyCanonicalLimits limits;readonly string physicalClockDomain;
 readonly IEsDailySnapshotMarketPolicy? market;readonly IEsDailySnapshotSelectionBinding? selection;
 readonly IEsDailySnapshotCompositionPolicy? composition;readonly IEsDailySnapshotRiskPolicy? risk;
 readonly IEsDailySnapshotPostDecisionHandoff? financialHandoff;readonly IEsDailySnapshotWorkflowObserver? observer;
 // Keep the existing constructor signature for previously compiled normal composition callers.
 public EsDailySnapshotWorkflow(IEsDailySnapshotDecisionSink sink,Func<long> physicalClockNs,
  EsDailyCanonicalLimits limits,string physicalClockDomain,IEsDailySnapshotMarketPolicy? market=null,IEsDailySnapshotSelectionBinding? selection=null,
  IEsDailySnapshotCompositionPolicy? composition=null,IEsDailySnapshotRiskPolicy? risk=null,IEsDailySnapshotPostDecisionHandoff? financialHandoff=null)
  :this(sink,physicalClockNs,limits,physicalClockDomain,market,selection,composition,risk,financialHandoff,null){}
 public EsDailySnapshotWorkflow(IEsDailySnapshotDecisionSink sink,Func<long> physicalClockNs,
  EsDailyCanonicalLimits limits,string physicalClockDomain,IEsDailySnapshotMarketPolicy? market,IEsDailySnapshotSelectionBinding? selection,
  IEsDailySnapshotCompositionPolicy? composition,IEsDailySnapshotRiskPolicy? risk,IEsDailySnapshotPostDecisionHandoff? financialHandoff,IEsDailySnapshotWorkflowObserver? observer)
 {this.sink=sink;this.physicalClockNs=physicalClockNs;this.limits=limits;this.physicalClockDomain=physicalClockDomain;this.market=market;this.selection=selection;this.composition=composition;this.risk=risk;this.financialHandoff=financialHandoff;this.observer=observer;if(observer is not null)observerFailures=new();}
 readonly object auditGate=new();readonly Queue<EsDailySnapshotAuditFailure> auditFailures=[];long auditFailureCount;
 readonly Queue<EsDailySnapshotObserverFailure>? observerFailures;long observerFailureCount;
 public long AuditFailureCount=>Interlocked.Read(ref auditFailureCount);
 public ImmutableArray<EsDailySnapshotAuditFailure> AuditFailures{get{lock(auditGate)return auditFailures.ToImmutableArray();}}
 public long ObserverFailureCount=>Interlocked.Read(ref observerFailureCount);
 public ImmutableArray<EsDailySnapshotObserverFailure> ObserverFailures{get{lock(auditGate)return observerFailures?.ToImmutableArray()??[];}}
 public async ValueTask EvaluateAsync(EvaluateEsDailyStrategySnapshotCommand command,CancellationToken cancellationToken=default)
 {
  var snapshot=command.Snapshot;var previous=ImmutableArray.CreateBuilder<EsDailyResultReference>();var priorResults=ImmutableArray.CreateBuilder<EsDailyOperatorResult>();EsDailyOperatorResult? upstream=null;bool observerFailed=false;
  await RecordAuditAsync(null).ConfigureAwait(false);
  foreach(var stage in Enum.GetValues<EsDailyOperator>()){
   cancellationToken.ThrowIfCancellationRequested();var started=physicalClockNs();EsDailyOperatorResult result;
   try{
    if(observer is not null)try{await observer.BeforeAsync(snapshot,stage,cancellationToken).ConfigureAwait(false);}
     catch(OperationCanceledException){throw;}catch(Exception error){ObserverFailed(stage,"Before",error);throw;}
    if(stage==EsDailyOperator.TradeSelection&&selection is not null){
     result=await selection.ResolveAsync(snapshot,!observerFailed&&upstream?.ExecutionStatus==EsDailyExecutionStatus.Evaluated&&upstream.BusinessDecision==EsDailyBusinessDecision.Eligible?EsDailySnapshotEconomicRules.Assess(snapshot):null,priorResults.ToImmutable(),cancellationToken);
     if(result.Operator!=stage||result.Identity!=snapshot.Identity||result.SnapshotHash!=snapshot.SnapshotHash)throw new InvalidDataException("Selection binding returned conflicting snapshot/stage identity.");
     var invalid=EsDailyContractStructure.ValidateTerminalResult(result,limits);if(!invalid.IsEmpty)throw new InvalidDataException(string.Join(";",invalid));
    }else{
     var assessment=stage==EsDailyOperator.RegimeDiscovery?EsDailySnapshotStages.Regime(snapshot):
      observerFailed?EsDailySnapshotStages.Decision(EsDailyBusinessDecision.BlockedByUpstream,"PIPELINE.OBSERVER_FAILURE","An actual workflow boundary observer failed; further entry actions are fenced. Original decisions remain recorded."):
      !Positive(upstream!)?EsDailySnapshotStages.Decision(EsDailyBusinessDecision.BlockedByUpstream,"PIPELINE.UPSTREAM_BLOCKED","The actual "+upstream!.Operator+" result "+upstream.ReasonCode+" did not satisfy this stage's dependency."):
      stage switch{
       EsDailyOperator.MarketCondition=>market?.Assess(snapshot)??EsDailySnapshotStages.Unbound("MC","captured freshness/cohort/calendar policy"),
       EsDailyOperator.TradeSelection=>EsDailySnapshotStages.Unbound("TS","selection group and live one-shot claim"),
       EsDailyOperator.OrderComposition=>composition?.Assess(snapshot,upstream!)??EsDailySnapshotStages.Unbound("OC","actual composition/catalog/protection policy"),
       _=>risk?.Assess(snapshot,upstream!)??EsDailySnapshotStages.Unbound("RM","actual pure risk/funding assessment")};
     result=Create(stage,assessment,started);
    }
    var errors=EsDailyContractStructure.ValidateTerminalResult(result,limits);if(!errors.IsEmpty)throw new InvalidDataException(string.Join(";",errors));
   }catch(OperationCanceledException){throw;}catch(Exception error){
    result=Create(stage,EsDailySnapshotStages.Decision(EsDailyBusinessDecision.NoDecision,"PIPELINE.TECHNICAL_FAILURE",error.GetType().Name+": "+error.Message),started) with{ExecutionStatus=EsDailyExecutionStatus.Failed,IncidentCategory="EvaluatorFailure"};
   }
   // Recording failure is observable but cannot replace or suppress actual decisions.
   await RecordAuditAsync(result).ConfigureAwait(false);upstream=result;priorResults.Add(result);
   var hash=EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(result,EsDailySnapshotJson.CreateOptions())),limits);
   previous.Add(new(result.DecisionId,hash,stage));
   // Observe only after retaining the actual decision and its causal reference. A failing observer cannot overwrite it.
   if(observer is not null)try{await observer.AfterAsync(snapshot,result,cancellationToken).ConfigureAwait(false);}
    catch(OperationCanceledException){throw;}catch(Exception error){ObserverFailed(stage,"After",error);}
  }
  async ValueTask RecordAuditAsync(EsDailyOperatorResult? actual)
  {
   cancellationToken.ThrowIfCancellationRequested();
   try{if(actual is null)await sink.RecordSnapshotAsync(snapshot,cancellationToken).ConfigureAwait(false);else await sink.RecordAsync(snapshot,actual,cancellationToken).ConfigureAwait(false);}
   catch(OperationCanceledException) when(cancellationToken.IsCancellationRequested){throw;}
   catch(Exception error){var explanation=error.Message.Length>512?error.Message[..512]:error.Message;Interlocked.Increment(ref auditFailureCount);lock(auditGate){auditFailures.Enqueue(new(snapshot.Identity,actual?.Operator,error.GetType().Name,explanation));while(auditFailures.Count>64)auditFailures.Dequeue();}}
  }
  if(!observerFailed&&upstream is {Operator:EsDailyOperator.RiskManagement,ExecutionStatus:EsDailyExecutionStatus.Evaluated,BusinessDecision:EsDailyBusinessDecision.RiskApproved}
      &&financialHandoff is not null)
   await financialHandoff.DispatchAsync(snapshot,priorResults.ToImmutable(),cancellationToken).ConfigureAwait(false);
  void ObserverFailed(EsDailyOperator stage,string boundary,Exception error)
  {
   observerFailed=true;Interlocked.Increment(ref observerFailureCount);var explanation=error.Message.Length>512?error.Message[..512]:error.Message;
   lock(auditGate){observerFailures!.Enqueue(new(snapshot.Identity,stage,boundary,error.GetType().Name,explanation));while(observerFailures.Count>64)observerFailures.Dequeue();}
  }
  EsDailyOperatorResult Create(EsDailyOperator stage,EsDailyStageAssessment assessment,long started)=>new(){
   DecisionId=Guid.NewGuid().ToString("D"),Identity=snapshot.Identity,SnapshotHash=snapshot.SnapshotHash??throw new InvalidDataException("Missing snapshot hash."),Operator=stage,
   ExecutionStatus=EsDailyExecutionStatus.Evaluated,BusinessDecision=assessment.Decision,RecordingIdentity=EsDailyRecordingIdentity.Actor,EvaluatorVersion="EsDailySnapshotWorkflow.v1",
   ReasonCode=assessment.ReasonCode,Explanation=assessment.Explanation,Checks=assessment.Checks,PreviousResults=previous.ToImmutable(),ClockDomain=physicalClockDomain,
   StartedNs=Ns(started),FinishedNs=Ns(physicalClockNs()),EvaluatedNs=Ns(physicalClockNs())};
 }
 static bool Positive(EsDailyOperatorResult result)=>result.ExecutionStatus==EsDailyExecutionStatus.Evaluated&&result.BusinessDecision is EsDailyBusinessDecision.Eligible or EsDailyBusinessDecision.Selected or EsDailyBusinessDecision.Composed or EsDailyBusinessDecision.RiskApproved;
 static EsDailyField<EsDailyNumber> Ns(long n)=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,"nanoseconds","PhysicalClock",ExactText:n.ToString(System.Globalization.CultureInfo.InvariantCulture)));
}
