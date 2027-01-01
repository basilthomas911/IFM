using System.Collections.Immutable;
using System.Globalization;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
public interface IEsDailyRuntimePayloadMaterializer { EsDailyOperatorResult Augment(EsDailyRuntimeDecision runtime,EsDailyOperatorResult wire,EsDailyRuntimeWireContext context); }
public sealed record EsDailyRuntimeWireGroup(ImmutableArray<EsDailyStrategySnapshot> Snapshots,ImmutableArray<EsDailyOperatorResult> Decisions)
{
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
 public EsDailyWaveHandoffOutcome? FinancialHandoff {get;init;}
}
/// <summary>Explicit persistence/export boundary, never capture/evaluation.</summary>
public static class EsDailyRuntimeWireMaterializer
{
 public static EsDailyRuntimeWireGroup Materialize(EsDailyRuntimeGroupResult result,EsDailyCanonicalLimits limits,IEsDailyRuntimePayloadMaterializer? payloads=null)
 {
  EsDailyRuntimeHotPathScope.RequireBoundary("Runtime.WireMaterialize");
  var c=new EsDailyRuntimeWireContext(result.Group,limits);var output=ImmutableArray.CreateBuilder<EsDailyOperatorResult>();var occupied=new HashSet<(EsDailyRuntimeSnapshotHandle,EsDailyOperator)>();
  foreach(var stage in Enum.GetValues<EsDailyOperator>())foreach(var h in result.Group.Snapshots)foreach(var d in result.Decisions.Where(d=>ReferenceEquals(d.Snapshot,h)&&d.Operator==stage))
  {
   if(!occupied.Add((h,stage)))throw new InvalidDataException("Duplicate terminal slot.");var s=c.GetSnapshot(h);var w=Create(d,s,c);
   if(payloads is not null)w=payloads.Augment(d,w,c);else if(d.Payload is not null)throw new InvalidDataException("Payload materializer required.");
   if(w.Identity!=s.Identity||w.SnapshotHash!=s.SnapshotHash||w.Operator!=stage||w.DecisionId!=d.DecisionId.ToString("D"))throw new InvalidDataException("Payload changed identity.");var errors=EsDailyContractStructure.ValidateTerminalResult(w,limits);if(!errors.IsEmpty)throw new InvalidDataException(string.Join(";",errors));c.Record(d,w);output.Add(w);
  }
  if(output.Count!=result.Decisions.Length)throw new InvalidDataException("Foreign snapshot/operator.");
  foreach(var h in result.Group.Snapshots)if(!EsDailyProcessedDecisionSequence.Valid(output.Where(d=>d.Identity==c.GetSnapshot(h).Identity).ToArray()))throw new InvalidDataException("Actual processed terminal prefix required.");
  return new(result.Group.Snapshots.Select(c.GetSnapshot).ToImmutableArray(),output.ToImmutable()){FinancialHandoff=result.FinancialHandoff};
 }
 static EsDailyOperatorResult Create(EsDailyRuntimeDecision d,EsDailyStrategySnapshot s,EsDailyRuntimeWireContext c)=>new(){DecisionId=d.DecisionId.ToString("D"),Identity=s.Identity,SnapshotHash=s.SnapshotHash!,Operator=d.Operator,ExecutionStatus=d.ExecutionStatus,BusinessDecision=d.BusinessDecision,RecordingIdentity=EsDailyRecordingIdentity.Actor,EvaluatorVersion=d.EvaluatorVersion,ReasonCode=d.ReasonCode,Explanation=d.Explanation,Checks=c.MaterializeChecks(d.Checks),PreviousResults=d.Previous.Select(c.Reference).ToImmutableArray(),StartedNs=Ns(d.StartedNs),FinishedNs=Ns(d.FinishedNs),EvaluatedNs=Ns(d.EvaluatedNs),ClockDomain=d.ClockDomain,IncidentCategory=d.IncidentCategory};
 static EsDailyField<EsDailyNumber> Ns(long n)=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,"nanoseconds","PhysicalClock",ExactText:n.ToString(CultureInfo.InvariantCulture)));
}
