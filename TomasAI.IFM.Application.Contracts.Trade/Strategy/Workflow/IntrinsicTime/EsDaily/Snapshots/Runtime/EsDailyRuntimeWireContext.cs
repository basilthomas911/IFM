using System.Collections.Immutable;
using System.Text.Json;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
public sealed class EsDailyRuntimeWireContext
{
 readonly Dictionary<EsDailyRuntimeSnapshotHandle,EsDailyStrategySnapshot> snapshots=new(ReferenceEqualityComparer.Instance);
 readonly Dictionary<EsDailyRuntimeDecision,EsDailyOperatorResult> decisions=new(ReferenceEqualityComparer.Instance);
 readonly Dictionary<EsDailyRuntimeDecision,EsDailyResultReference> references=new(ReferenceEqualityComparer.Instance);
 public EsDailyCanonicalLimits Limits {get;}
 public EsDailyRuntimeGroup Group {get;}
 internal EsDailyRuntimeWireContext(EsDailyRuntimeGroup group,EsDailyCanonicalLimits limits)
 {
  Group=group;Limits=limits;var t=group.Trigger;string? auditKey=null;EsDailyCanonicalValue? auditValue=null;
  var preparedSourceAudit=group.PreparedSourceAudit;
  if(group.SourceAudit is{} audit){auditKey=audit.ExtensionKey;if(auditKey!="ES.Daily.NativePriceMilestone.v1")throw new InvalidDataException("Runtime source audit cannot overwrite policy or arbitrary extension keys.");auditValue=audit.MaterializeValue()??throw new InvalidDataException("Runtime source audit returned no value.");}
  EsDailyCanonicalValue? preparedValue=null;
  if(preparedSourceAudit is not null){if(preparedSourceAudit.ExtensionKey is not ("ES.Daily.PreparedNativeSourceBinding.v1" or "ES.Daily.PreparedSourceBinding.v2"))throw new InvalidDataException("Prepared source audit cannot overwrite policy or arbitrary extension keys.");preparedValue=preparedSourceAudit.MaterializeValue()??throw new InvalidDataException("Prepared source audit returned no value.");}
  foreach(var h in group.Snapshots)
  {
   var strategy=h.Strategy.ToString();var old=h.Facts.Identity;
   var id=new EsDailyIdentity(old.Schema,t.Namespace,t.EvaluationScopeId,t.OriginalTriggerId,EsDailyCanonicalIdentity.EvaluationId(t.Namespace,t.EvaluationScopeId,t.OriginalTriggerId,strategy,limits),EsDailyCanonicalIdentity.SnapshotId(t.Namespace,t.EvaluationScopeId,t.OriginalTriggerId,strategy,limits),EsDailyCanonicalIdentity.GroupId(t.Namespace,t.EvaluationScopeId,t.OriginalTriggerId,limits),h.Strategy,"Daily",old.BuilderVersion);
   var s=h.Facts with{Identity=id,SnapshotHash=null};if(auditKey is not null)s=s with{Extensions=s.Extensions.SetItem(auditKey,auditValue!)};if(preparedValue is not null)s=s with{Extensions=s.Extensions.SetItem(preparedSourceAudit!.ExtensionKey,preparedValue)};var errors=EsDailyContractStructure.ValidateSnapshot(s,limits);if(!errors.IsEmpty)throw new InvalidDataException(string.Join(";",errors));snapshots.Add(h,s with{SnapshotHash=EsDailySnapshotWire.Hash(s,limits)});
  }
 }
 public EsDailyStrategySnapshot GetSnapshot(EsDailyRuntimeSnapshotHandle h)=>snapshots.TryGetValue(h,out var s)?s:throw new InvalidDataException("Foreign runtime snapshot.");
 public EsDailyOperatorResult GetDecision(EsDailyRuntimeDecision d)=>decisions.TryGetValue(d,out var w)?w:throw new InvalidDataException("Causal decision not materialized.");
 public EsDailyResultReference Reference(EsDailyRuntimeDecision d)
 {
  if(references.TryGetValue(d,out var r))return r;var w=GetDecision(d);var hash=EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(w,EsDailySnapshotJson.CreateOptions())),Limits);r=new(w.DecisionId,hash,w.Operator);references.Add(d,r);return r;
 }
 internal void Record(EsDailyRuntimeDecision d,EsDailyOperatorResult w)=>decisions.Add(d,w);
 public ImmutableArray<EsDailyCheck> MaterializeChecks(ImmutableArray<EsDailyRuntimeCheck> checks)=>checks.Select(c=>new EsDailyCheck(c.RuleCode,c.State,c.Explanation,ToCanonical(c.Actual),ToCanonical(c.Required),c.MissingFields.IsDefault?[]:c.MissingFields)).ToImmutableArray();
 public EsDailyCanonicalValue ToCanonical(object? value)=>EsDailyRuntimeEvidenceValue.ToCanonical(value);
}
