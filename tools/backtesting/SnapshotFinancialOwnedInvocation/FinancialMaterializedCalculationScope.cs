using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
namespace Ifm.SnapshotFinancialOwnedInvocation;
/// <summary>Retags only an explicitly controlled calculation's evaluation scope. It supplies no financial authority.</summary>
public static class FinancialMaterializedCalculationScope
{
 public const string Path="/extensions/ES.Daily.CapturedRiskSizingAuthority.v1/value/evaluationScopeId/value";
 public static EsDailyCanonicalValue Bind(EsDailyStrategySnapshot before,EsDailyIdentity identity)
 {
  var original=EsDailyCapturedRiskAuthorityCodec.Read(before.Extensions[EsDailyCapturedRiskAuthorityCodec.ExtensionKey]);
  if(original.ProvenanceKind!="SyntheticControlled")return before.Extensions[EsDailyCapturedRiskAuthorityCodec.ExtensionKey];
  if(original.Namespace!=before.Identity.Namespace||original.EvaluationScopeId!=before.Identity.EvaluationScopeId||original.Contract!=before.InstrumentSession.Value?.Contract.Value||identity.Namespace!=before.Identity.Namespace||!Guid.TryParseExact(identity.EvaluationScopeId,"D",out _))throw new InvalidDataException("FINANCIAL.MATERIALIZED.EXACT_CONTROLLED_CALCULATION_SCOPE_REQUIRED");
  return EsDailyCapturedRiskAuthorityCodec.Write(original with{EvaluationScopeId=identity.EvaluationScopeId});
 }
 public static void Require(EsDailyStrategySnapshot before,EsDailyStrategySnapshot after)
 {
  var key=EsDailyCapturedRiskAuthorityCodec.ExtensionKey;if(!before.Extensions.ContainsKey(key)&&!after.Extensions.ContainsKey(key))return;
  if(!before.Extensions.TryGetValue(key,out var old)||!after.Extensions.TryGetValue(key,out var actual))throw new InvalidDataException("FINANCIAL.MATERIALIZED.CALCULATION_ROSTER_CHANGED");
  var a=EsDailyCapturedRiskAuthorityCodec.Read(old);if(a.ProvenanceKind!="SyntheticControlled"){if(EsDailyCanonical.Hash(old,EsDailyProtectionConstructionRecipeCodec.Limits)!=EsDailyCanonical.Hash(actual,EsDailyProtectionConstructionRecipeCodec.Limits))throw new InvalidDataException("FINANCIAL.MATERIALIZED.RECORDED_CALCULATION_CHANGED");return;}
  var expected=Bind(before,after.Identity);if(EsDailyCanonical.Hash(expected,EsDailyProtectionConstructionRecipeCodec.Limits)!=EsDailyCanonical.Hash(actual,EsDailyProtectionConstructionRecipeCodec.Limits))throw new InvalidDataException("FINANCIAL.MATERIALIZED.CALCULATION_BUSINESS_INPUT_CHANGED");
 }
}

