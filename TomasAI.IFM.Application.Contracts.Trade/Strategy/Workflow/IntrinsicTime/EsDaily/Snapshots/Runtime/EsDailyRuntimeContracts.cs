using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
/// <summary>Local identities, never substituted for public content hashes.</summary>
public readonly record struct EsDailyRuntimeIdentity(Guid GroupId,Guid EvaluationId,Guid SnapshotId,EsDailyStrategyCode Strategy);
public sealed record EsDailyRuntimeCheck(string RuleCode,string State,string Explanation,object? Actual,object? Required,ImmutableArray<string> MissingFields);
public interface IEsDailyRuntimeDecisionPayload { }
/// <summary>Optional immutable source-audit descriptor. Its materializer is an export-only boundary.</summary>
public interface IEsDailyRuntimeSourceAudit { string ExtensionKey {get;} EsDailyCanonicalValue MaterializeValue(); }
public sealed record EsDailyRuntimeDecision
{
 public Guid DecisionId {get;init;}=Guid.NewGuid();
 public required EsDailyRuntimeSnapshotHandle Snapshot {get;init;}
 public EsDailyOperator Operator {get;init;}
 public EsDailyExecutionStatus ExecutionStatus {get;init;}=EsDailyExecutionStatus.Evaluated;
 public EsDailyBusinessDecision? BusinessDecision {get;init;}
 public required string ReasonCode {get;init;}
 public required string Explanation {get;init;}
 public string EvaluatorVersion {get;init;}="EsDailyTypedRuntime.v1";
 public ImmutableArray<EsDailyRuntimeCheck> Checks {get;init;}=[];
 public ImmutableArray<EsDailyRuntimeDecision> Previous {get;init;}=[];
 public IEsDailyRuntimeDecisionPayload? Payload {get;init;}
 public long StartedNs {get;init;}
 public long FinishedNs {get;init;}
 public long EvaluatedNs {get;init;}
 public string ClockDomain {get;init;}="PhysicalUtc";
 public string? IncidentCategory {get;init;}
}
/// <summary>Immutable local facts, not a wire envelope. SnapshotHash remains null until export.</summary>
public sealed class EsDailyRuntimeSnapshotHandle
{
 public EsDailyRuntimeIdentity Identity {get;}
 public EsDailyStrategyCode Strategy=>Identity.Strategy;
 public EsDailyRuntimeGroup Group {get;}
 public EsDailyStrategySnapshot Facts {get;}
 public EsDailyRuntimePreparedContext Prepared=>Group.Prepared;
 public EsDailyRuntimeNumericView Numbers {get;}
 internal EsDailyRuntimeSnapshotHandle(EsDailyRuntimeGroup group,EsDailyStrategyCode strategy,EsDailyStrategySnapshot facts)
 {Group=group;Identity=new(group.GroupId,Guid.NewGuid(),Guid.NewGuid(),strategy);Facts=facts;Numbers=new(group.Prepared.Numbers);}
}
/// <summary>Fixed four-target capture with reference ownership and one-shot claims.</summary>
public sealed class EsDailyRuntimeGroup
{
 readonly EsDailyRuntimeCaptureOwner owner;int admitted,dispatched,evaluated;
 public Guid GroupId {get;}=Guid.NewGuid();
 public EsDailySnapshotCaptureTrigger Trigger {get;}
 public EsDailySnapshotCaptureTrigger SourceTrigger=>Trigger;
 public EsDailyRuntimePreparedContext Prepared {get;}
 public IEsDailyRuntimeSourceAudit? SourceAudit {get;}
 public IEsDailyRuntimeSourceAudit? PreparedSourceAudit {get;}
 public ImmutableArray<EsDailyRuntimeSnapshotHandle> Snapshots {get;}
 public EsDailyStrategyRoutingResult? Routing {get;}
 internal EsDailyRuntimeGroup(EsDailyRuntimeCaptureOwner owner,EsDailySnapshotCaptureTrigger trigger,EsDailyRuntimePreparedContext prepared,ImmutableArray<EsDailyStrategySnapshot> facts,IEsDailyRuntimeSourceAudit? sourceAudit=null,IEsDailyRuntimeSourceAudit? preparedSourceAudit=null,EsDailyStrategyRoutingResult? routing=null)
 {
  Routing=routing;this.owner=owner;Trigger=trigger;Prepared=prepared;SourceAudit=sourceAudit;PreparedSourceAudit=preparedSourceAudit;
  if(routing is null&&facts.Length!=4)throw new ArgumentException("Legacy group requires four targets.");
  if(routing is not null&&facts.Length!=(routing.IsSelected?1:0))throw new ArgumentException("Routed capture requires selected target or no snapshots.");
  var mask=0;var builder=ImmutableArray.CreateBuilder<EsDailyRuntimeSnapshotHandle>(facts.Length);
  foreach(var f in facts){var s=f.Identity.StrategyCode;if(!Enum.IsDefined(s))throw new ArgumentException("Supported target required.");var bit=1<<(int)s;if((mask&bit)!=0)throw new ArgumentException("Distinct targets required.");mask|=bit;builder.Add(new(this,s,f));}
  if(routing is null&&mask!=15)throw new ArgumentException("Complete legacy roster required.");
  if(routing is{IsSelected:true}&&(facts.Length!=1||facts[0].Identity.StrategyCode!=routing.Strategy))throw new ArgumentException("Snapshot must match router selection.");Snapshots=builder.MoveToImmutable();
 }
 public bool IsOwnedBy(EsDailyRuntimeCaptureOwner expected)=>ReferenceEquals(owner,expected);
 public bool TryAdmit(EsDailyRuntimeCaptureOwner expected){RequireOwner(expected);return Interlocked.CompareExchange(ref admitted,1,0)==0;}
 public bool TryDispatch(EsDailyRuntimeCaptureOwner expected){RequireOwner(expected);return Volatile.Read(ref admitted)==1&&Interlocked.CompareExchange(ref dispatched,1,0)==0;}
 public bool TryEvaluate()=>Interlocked.CompareExchange(ref evaluated,1,0)==0;
 void RequireOwner(EsDailyRuntimeCaptureOwner expected){if(!ReferenceEquals(owner,expected))throw new InvalidOperationException("ES_DAILY.RUNTIME_FOREIGN_CAPTURE_OWNER");}
}
public sealed record EsDailyRuntimeGroupResult(EsDailyRuntimeGroup Group,ImmutableArray<EsDailyRuntimeDecision> Decisions,long DeclaredBytes=0)
{
 public int SnapshotCount=>Group.Snapshots.Length;
 public int DecisionCount=>Decisions.Length;
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
 public EsDailyWaveHandoffOutcome? FinancialHandoff {get;init;}
 public long ReservedBytes=>checked(DeclaredBytes+WaveInputReservation+(FinancialHandoff is{} h?256L+2L*(h.Phase.Length+(h.Reason?.Length??0)):0));
 // Capture shares one immutable position view across all four targets; reserve it once without encoding.
 long WaveInputReservation=>Group.Snapshots.Length>0&&Group.Snapshots[0].Facts.WaveFinancialInput is{} v?checked(512L+2L*((v.Account?.Length??0)+(v.Contract?.Length??0)+(v.PositionId?.Length??0)+(v.LastOutcome?.Length??0)+(v.Reason?.Length??0))):0;
}
