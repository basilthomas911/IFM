using System.Collections.Immutable;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;
namespace TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
/// <summary>Technical permission only; never changes an economic strategy decision.</summary>
public static class SnapshotProfileEffects
{
 public static ImmutableArray<string> Catalog {get;}=["StrategyAudit","StrategyProjection","IsolatedReporting","PreparedHandoffCollection","StrategyContext","FeedObservation","ResearchSimulation","FinancialReservation","BrokerSubmission","OrderMutation","FillMutation","CashMutation","PositionMutation","FinancialRecovery"];
 public static ImmutableArray<string> Allowed(EsDailyProfile profile)=>profile switch {
  EsDailyProfile.SnapshotDecision=>Catalog[..4],
  EsDailyProfile.StatefulSnapshotSequence=>Catalog[..5],
  EsDailyProfile.ApplicationLifecycle=>Catalog[..5].AddRange(Catalog[7..]),
  EsDailyProfile.FeedIntegration=>Catalog[..4].Add("FeedObservation"),
  EsDailyProfile.SnapshotWorkflowResearchComparison=>Catalog[..4].Add("ResearchSimulation"),
  _=>throw new InvalidDataException("SNAPSHOT.PROFILE.UNKNOWN")};
 public static string Hash(EsDailyEffectPolicy value,EsDailyCanonicalLimits limits)
 {
  var node=JsonSerializer.SerializeToElement(value,EsDailySnapshotJson.CreateOptions());
  var body=node.EnumerateObject().Where(p=>p.Name!="contentHash").ToDictionary(p=>p.Name,p=>p.Value.Clone());
  return EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(body)),limits);
 }
 public static EsDailyEffectPolicy Create(EsDailyProfile profile,EsDailyCanonicalLimits limits)
 {
  var allowed=Allowed(profile);var value=new EsDailyEffectPolicy(profile+".Effects.v1","",allowed,Catalog.Except(allowed,StringComparer.Ordinal).ToImmutableArray(),profile==EsDailyProfile.ApplicationLifecycle?"ActualIsolatedOwner":"NotDispatchedByProfile");
  return value with{ContentHash=Hash(value,limits)};
 }
 public static EsDailyHandoffCapability Resolve(EsDailyProfile profile,EsDailyEffectPolicy policy,string expectedPolicyHash,EsDailyCanonicalLimits limits)
 {
  ArgumentNullException.ThrowIfNull(policy);var expected=Create(profile,limits);
  if(expectedPolicyHash!=policy.ContentHash||Hash(policy,limits)!=policy.ContentHash||policy.PolicyId!=expected.PolicyId||policy.HandoffDisposition!=expected.HandoffDisposition
   ||policy.AllowedEffects.IsDefault||policy.ForbiddenEffects.IsDefault||!policy.AllowedEffects.SequenceEqual(expected.AllowedEffects)||!policy.ForbiddenEffects.SequenceEqual(expected.ForbiddenEffects))throw new InvalidDataException("SNAPSHOT.EFFECT_POLICY.INVALID_OR_CONTRADICTORY");
  return new(profile.ToString(),true,profile==EsDailyProfile.ApplicationLifecycle);
 }
}
