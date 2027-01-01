using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.Selection;
namespace TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
/// <summary>One physical deadline per group, capped by original attempt reserve; no rearming or strategy replay.</summary>
public sealed class SnapshotSelectionLeaseOwner
{
 readonly SnapshotRuntimeProfileBinding binding;readonly AttemptSupervisor owner;readonly object gate=new();readonly Dictionary<string,DateTimeOffset> deadlines=new(StringComparer.Ordinal);
 public SnapshotSelectionLeaseOwner(SnapshotRuntimeProfileBinding binding,AttemptSupervisor owner){if(binding.Resources.Sha256!=owner.Profile.Sha256)throw new InvalidDataException("SNAPSHOT.SELECTION.OWNER_PIN");this.binding=binding;this.owner=owner;}
 public DateTimeOffset Deadline(EsDailyStrategySnapshot snapshot)
 {
  owner.RequireAdmission();lock(gate){if(deadlines.TryGetValue(snapshot.Identity.GroupId,out var prior))return prior;if(deadlines.Count>=binding.Manifest.Selection.MaximumGroups)throw new InvalidOperationException("SNAPSHOT.SELECTION.LEASE_CAPACITY");
   var local=owner.PhysicalTime.GetUtcNow().AddMilliseconds(binding.Manifest.Selection.DeadlineMilliseconds);var original=owner.Identity.HardDeadlineUtc.AddSeconds(-owner.Profile.CleanupReserveSeconds);var result=local<original?local:original;deadlines.Add(snapshot.Identity.GroupId,result);return result;}
 }
 public EsDailySnapshotSelectionCoordinator CreateCoordinator(EsDailyCanonicalLimits limits)=>new(owner.PhysicalTime,Deadline,limits,binding.Manifest.Selection.MaximumGroups,binding.Manifest.Selection.MaximumClaims);
}
