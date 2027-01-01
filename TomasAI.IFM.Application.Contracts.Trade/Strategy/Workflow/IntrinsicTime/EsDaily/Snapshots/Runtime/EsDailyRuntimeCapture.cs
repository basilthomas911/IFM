using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
/// <summary>Local typed capture: no serialization, content hashing, reflection or eligibility admission.</summary>
public sealed class EsDailyRuntimeCaptureOwner
{
 readonly object gate=new();readonly int capacity;
 readonly Dictionary<(string Namespace,string Scope,Guid Trigger),EsDailyRuntimeSourceHeader> seen=[];
 readonly Queue<(string Namespace,string Scope,Guid Trigger)> order=[];
 public EsDailyRuntimeCaptureOwner(int retainedTriggers=256){if(retainedTriggers is <1 or >4096)throw new ArgumentOutOfRangeException(nameof(retainedTriggers));capacity=retainedTriggers;}
 public int RetainedCount{get{lock(gate)return seen.Count;}}
 public EsDailyRuntimeGroup Capture(EsDailySnapshotCaptureTrigger trigger,EsDailySnapshotSourceView? source,EsDailyRuntimePreparedContext prepared,IReadOnlyList<EsDailySnapshotAuxiliaryPublication>? auxiliary=null,IEsDailyRuntimeSourceAudit? sourceAudit=null)
  =>Capture(trigger,source,prepared,auxiliary,sourceAudit,null);
 public EsDailyRuntimeGroup Capture(EsDailySnapshotCaptureTrigger trigger,EsDailySnapshotSourceView? source,EsDailyRuntimePreparedContext prepared,IReadOnlyList<EsDailySnapshotAuxiliaryPublication>? auxiliary,IEsDailyRuntimeSourceAudit? sourceAudit,IEsDailyRuntimeSourceAudit? preparedSourceAudit,EsDailyWaveFinancialInput? waveFinancialInput=null,EsDailyStrategyRoutingResult? routing=null)
 {var result=TryCapture(trigger,source,prepared,auxiliary,sourceAudit,preparedSourceAudit,waveFinancialInput,routing);return result.Group??throw new EsDailyRuntimeDuplicateCaptureException(result.Disposition);}
 public EsDailyRuntimeCaptureResult TryCapture(EsDailySnapshotCaptureTrigger trigger,EsDailySnapshotSourceView? source,EsDailyRuntimePreparedContext prepared,IReadOnlyList<EsDailySnapshotAuxiliaryPublication>? auxiliary=null,IEsDailyRuntimeSourceAudit? sourceAudit=null)
  =>TryCapture(trigger,source,prepared,auxiliary,sourceAudit,null);
 public EsDailyRuntimeCaptureResult TryCapture(EsDailySnapshotCaptureTrigger trigger,EsDailySnapshotSourceView? source,EsDailyRuntimePreparedContext prepared,IReadOnlyList<EsDailySnapshotAuxiliaryPublication>? auxiliary,IEsDailyRuntimeSourceAudit? sourceAudit,IEsDailyRuntimeSourceAudit? preparedSourceAudit,EsDailyWaveFinancialInput? waveFinancialInput=null,EsDailyStrategyRoutingResult? routing=null)
 {
  using var hotPath=EsDailyRuntimeHotPathScope.Enter();
  if(string.IsNullOrEmpty(trigger.Namespace)||string.IsNullOrEmpty(trigger.EvaluationScopeId)||trigger.OriginalTriggerId==Guid.Empty)throw new ArgumentException("Technical routing identity required.");
  var key=(trigger.Namespace,trigger.EvaluationScopeId,trigger.OriginalTriggerId);var header=new EsDailyRuntimeSourceHeader(trigger);
  lock(gate){if(seen.TryGetValue(key,out var prior))return new(prior.Same(header)?"Duplicate":"ConflictingDuplicate",null);seen.Add(key,header);order.Enqueue(key);while(order.Count>capacity)seen.Remove(order.Dequeue());}
  var exact=source is not null&&trigger.SourceEpoch is not null&&trigger.SourceOrdinal.HasValue&&trigger.KnowledgeCutNs.HasValue&&source.SourceEpoch==trigger.SourceEpoch&&source.SourceOrdinal==trigger.SourceOrdinal.Value&&source.AvailableNs<=trigger.KnowledgeCutNs.Value;
  var reason=source is null?"Exact source view was not retained at capture.":"Source epoch/ordinal or availability does not match the original trigger cut.";
  System.Collections.Immutable.ImmutableArray<EsDailyStrategyCode> targets=routing is null?EsDailyRuntimeRoster.Strategies:routing.IsSelected?[routing.Strategy!.Value]:[];
  var snapshots=ImmutableArray.CreateBuilder<EsDailyStrategySnapshot>(targets.Length);
  foreach(var target in targets)
  {
   var snapshot=exact&&source!.Targets.TryGetValue(target,out var captured)?captured with{Identity=FactsIdentity(trigger,target),SnapshotHash=null}:MissingFacts(trigger,target,reason);
   snapshot=snapshot with{ObservationCut=EsDailyField<EsDailyObservationCut>.Present((snapshot.ObservationCut.Value??new()) with{SignalCreatedNs=EsDailySnapshotCapture.Number(trigger.SignalCreatedNs,"nanoseconds"),ExchangeEventNs=EsDailySnapshotCapture.Number(trigger.EventNs,"nanoseconds"),OriginalCreatedOnNs=EsDailySnapshotCapture.Number(trigger.OriginalCreatedOnNs,"nanoseconds"),GeneratedNs=EsDailySnapshotCapture.Number(trigger.GeneratedNs,"nanoseconds"),ClockDomain=EsDailySnapshotCapture.Text(trigger.ClockDomain),ReceivedNs=EsDailySnapshotCapture.Number(trigger.ReceivedNs,"nanoseconds"),CapturedNs=EsDailySnapshotCapture.Number(trigger.CapturedNs,"nanoseconds"),KnowledgeCutNs=EsDailySnapshotCapture.Number(trigger.KnowledgeCutNs,"nanoseconds"),SourceEpoch=EsDailySnapshotCapture.Text(trigger.SourceEpoch),SourceOrdinal=EsDailySnapshotCapture.Number(trigger.SourceOrdinal,"recordOrdinal")}),Trigger=EsDailySnapshotCapture.MergeTrigger(snapshot.Trigger,trigger),InstrumentSession=EsDailyInstrumentSessionMerge.Apply(snapshot.InstrumentSession,trigger.InstrumentFacts)};
   snapshots.Add(EsDailySnapshotAuxiliaryCapture.Apply(snapshot,trigger,auxiliary) with{SnapshotHash=null,WaveFinancialInput=waveFinancialInput});
  }
  return new("Captured",new(this,trigger,prepared,snapshots.MoveToImmutable(),sourceAudit,preparedSourceAudit,routing));
 }
 /// <summary>Empty derived IDs explicitly mark an internal fact carrier, never an external wire envelope.</summary>
 public static EsDailyIdentity FactsIdentity(EsDailySnapshotCaptureTrigger t,EsDailyStrategyCode s)=>new(new("EsDailyStrategySnapshot"),t.Namespace,t.EvaluationScopeId,t.OriginalTriggerId,"","","",s,"Daily",EsDailySnapshotCapture.BuilderVersion);
 public static EsDailyStrategySnapshot MissingFacts(EsDailySnapshotCaptureTrigger t,EsDailyStrategyCode s,string r)=>new(){Identity=FactsIdentity(t,s),Market=EsDailySnapshotCapture.Unavailable<EsDailyMarketFacts>(r),Configuration=EsDailySnapshotCapture.Unavailable<EsDailyResolvedConfiguration>(r),InstrumentSession=EsDailySnapshotCapture.Unavailable<EsDailyInstrumentSession>(r),Catalog=EsDailySnapshotCapture.Unavailable<EsDailyCatalogAssignment>(r),Preparation=EsDailySnapshotCapture.Unavailable<EsDailyPreparationManifest>(r),FinancialObservation=EsDailySnapshotCapture.Unavailable<EsDailyFinancialObservation>(r),DcIndicators=EsDailySnapshotCapture.Unavailable<EsDailyIndicatorFacts>(r)};
}
public sealed record EsDailyRuntimeCaptureResult(string Disposition,EsDailyRuntimeGroup? Group);
public sealed class EsDailyRuntimeDuplicateCaptureException(string disposition):InvalidOperationException("ES_DAILY.RUNTIME_"+disposition){public string Disposition {get;}=disposition;}

