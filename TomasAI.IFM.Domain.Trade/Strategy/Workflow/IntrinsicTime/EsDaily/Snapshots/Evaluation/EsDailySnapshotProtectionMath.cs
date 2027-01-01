using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
/// <summary>Frozen protection geometry only; no setup eligibility, historical reads or replay.</summary>
public static class EsDailySnapshotProtectionMath
{
 public static bool Matches(EsDailyStrategySnapshot snapshot,EsDailyComposedSnapshotCandidate candidate)
 {
  try{return Matches(snapshot.Identity.StrategyCode,EsDailySnapshotEconomicRules.Number(EsDailySnapshotEconomicRules.Wave(snapshot).LockedThreshold,"FrozenProtection.LockedThreshold"),candidate);}
  catch(EsDailySnapshotEconomicRules.Missing){return false;}
 }
 public static bool Matches(EsDailyStrategyCode target,double threshold,EsDailyComposedSnapshotCandidate candidate)
 =>MatchesValues(target,threshold,EsDailyCandidateValues.FromWire(candidate));
 internal static bool MatchesValues(EsDailyStrategyCode target,double threshold,EsDailyCandidateValues candidate)
 {
  if(!double.IsFinite(threshold)||threshold<=0)return false;
  var dual=EsDailyExitPolicyVersions.IsMorningBullDual(candidate.ExitPolicyVersion);
  var bear1750=candidate.ExitPolicyVersion==EsDailyExitPolicyVersions.MorningBear1750;
  if(candidate.ExitPolicyVersion is not null&&!(dual&&target==EsDailyStrategyCode.MorningBull||bear1750&&target==EsDailyStrategyCode.MorningBear))return false;
  if(dual&&(candidate.DeclaredRoundTripCostUsd is not >=0||string.IsNullOrWhiteSpace(candidate.CostModelId)||string.IsNullOrWhiteSpace(candidate.CostPriceBasis)||candidate.NativeExitRule!=candidate.ExitPolicyVersion))return false;
  var expected=target switch{EsDailyStrategyCode.MorningBull=>dual?(EsDailyExitPolicyVersions.IsEntryThresholdDual(candidate.ExitPolicyVersion)?EsDailySnapshotProtectionKind.FullTThenEntryThresholdCostFloor:EsDailySnapshotProtectionKind.FullTThenEntryAtrCostFloor):EsDailySnapshotProtectionKind.FullTTrailNativeUp,EsDailyStrategyCode.MorningBear=>EsDailySnapshotProtectionKind.CashDrawdownNativeDown,EsDailyStrategyCode.AfternoonBullFade=>EsDailySnapshotProtectionKind.FullTTrailMidpoint,_=>EsDailySnapshotProtectionKind.Trail15ActualFillMinus7_5};
  var trail=target==EsDailyStrategyCode.MorningBear?(bear1750?35m:40m):target==EsDailyStrategyCode.AfternoonBearExtension?15m:EsDailyCalculations.ExecutableTrailDistance(threshold);
  return candidate.OrderDirection==(target==EsDailyStrategyCode.MorningBull?1:-1)&&candidate.ProtectionKind==expected&&candidate.TrailDistance==trail&&
   (target!=EsDailyStrategyCode.MorningBear||threshold==15&&candidate.DrawdownUsd==(bear1750?1750m:2000m))&&
   (target!=EsDailyStrategyCode.AfternoonBearExtension||threshold==15&&candidate.ActualFillTargetOffset==-7.5m)&&
   (target!=EsDailyStrategyCode.AfternoonBullFade||candidate.LogicalTarget is {} midpoint&&candidate.ExecutableTarget==decimal.Floor(midpoint/.25m)*.25m);
 }
}

