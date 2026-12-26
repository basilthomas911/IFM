using System.Collections.Immutable;
using System.Diagnostics;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
namespace Ifm.SnapshotFinancialNormalRoot;
public sealed record FinancialTypedEvaluation(EsDailyRuntimeGroupResult Runtime,EsDailyRuntimeWireGroup Wire,TimeSpan CalculationElapsed,long CalculationAllocatedBytes);
public sealed class FinancialTypedSnapshotBridge
{
 readonly EsDailyRuntimeCaptureOwner capture=new();readonly Func<long> physicalNow;readonly EsDailyRuntimeImplementationCompatibility? compatibility;readonly string physicalClockDomain;
 EsDailyRuntimePreparedContext? prepared;EsDailyRuntimeWorkflow? workflow;int active;
 public FinancialTypedSnapshotBridge(Func<long> physicalNow,EsDailyRuntimeImplementationCompatibility? compatibility=null,string physicalClockDomain="PhysicalUtc"){this.physicalNow=physicalNow;this.compatibility=compatibility;this.physicalClockDomain=physicalClockDomain;}
 public EsDailyRuntimeWorkflow? Workflow=>workflow;
 public long EvaluationCount {get;private set;}
 public long AuditFailureCount {get;private set;}
 public void NoteAuditFailure(){AuditFailureCount++;}
 public FinancialTypedEvaluation Evaluate(EsDailySnapshotCaptureTrigger trigger,FinancialPreparedSnapshotCapture.Inputs inputs,EsDailyCanonicalLimits limits,CancellationToken token=default)
 {
  if(Interlocked.CompareExchange(ref active,1,0)!=0)throw new InvalidOperationException("FINANCIAL.TYPED.GROUP_BUSY_NO_QUEUE");
  try{
   if(prepared is null){
    var facts=Enum.GetValues<EsDailyStrategyCode>().Select(strategy=>{
     var value=inputs.Source is not null&&inputs.Source.Targets.TryGetValue(strategy,out var actual)?actual:EsDailyRuntimeCaptureOwner.MissingFacts(trigger,strategy,"Exact source view unavailable.");
     return EsDailySnapshotAuxiliaryCapture.Apply(value,trigger,inputs.Publications);
    }).ToArray();
    prepared=new(facts);workflow=new(new EsDailyRuntimePreparedPolicies(prepared,compatibility),physicalNow,256,physicalClockDomain);
   }
   var group=capture.Capture(trigger,inputs.Source,prepared,inputs.Publications);
   if(!group.TryAdmit(capture)||!group.TryDispatch(capture))throw new InvalidOperationException("FINANCIAL.TYPED.ONE_SHOT_GROUP_REQUIRED");
   workflow!.RefreshCapturedFinancialAuthority(group);
   var start=Stopwatch.GetTimestamp();var bytes=GC.GetAllocatedBytesForCurrentThread();
   var result=workflow.Evaluate(group,token);EvaluationCount++;
   var elapsed=Stopwatch.GetElapsedTime(start);var allocated=GC.GetAllocatedBytesForCurrentThread()-bytes;
   var wire=EsDailyRuntimeWireMaterializer.Materialize(result,limits,new EsDailyRuntimePayloadMaterializer());
   return new(result,wire,elapsed,allocated);
  }finally{Volatile.Write(ref active,0);}
 }
}
