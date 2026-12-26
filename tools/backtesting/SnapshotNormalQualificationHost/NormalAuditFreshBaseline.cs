using Ifm.SnapshotControllerProbe;
namespace Ifm.SnapshotNormalQualification;

/// <summary>A new owned database must contain no source OR projection rows before the first append.</summary>
public static class NormalAuditFreshBaseline
{
 public static void Require(PrivateSnapshotObservationResult baseline)
 {
  if(!baseline.ObservedAllTables || !baseline.NoFinancialMutation || baseline.HasFinancialEffects
     || baseline.HasUnclassifiedRows || baseline.SourceEvents.Length!=0 || baseline.TotalRows!=0)
   throw new InvalidDataException("NORMAL.AUDIT.FRESH_EMPTY_BASELINE_REQUIRED");
 }
}
