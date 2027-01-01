using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
namespace Ifm.SnapshotFinancialOwnedInvocation;
/// <summary>Only actual publication identities may change; strategy selection and economic data remain exact.</summary>
public static class FinancialMaterializedProtectionReferences
{
 public static IReadOnlyList<string> ReferenceFields{get;}=Array.AsReadOnly(new[]{"profileId","profilePayloadSha256","configurationSha256","implementationSha256","implementationMvid","contentHash"});
 public static EsDailyCanonicalValue Bind(EsDailyStrategySnapshot supplied,EsDailyCanonicalValue actual,EsDailyField<EsDailyResolvedConfiguration> configuration)
 {
  var authored=Read(supplied);var published=EsDailyProtectionConstructionRecipeCodec.Read(actual,EsDailyProtectionConstructionRecipeCodec.Limits);RequireSameSemantics(authored,published);
  if(configuration.Value?.ContentSha256.Value!=published.ConfigurationSha256)throw new InvalidDataException("FINANCIAL.MATERIALIZED.PROTECTION_ACTUAL_CONFIGURATION_REQUIRED");
  return EsDailyProtectionConstructionRecipeCodec.Write(published);
 }
 public static void Require(EsDailyStrategySnapshot before,EsDailyStrategySnapshot after)
 {
  var key=EsDailyProtectionConstructionRecipeCodec.ExtensionKey;
  if(!before.Extensions.ContainsKey(key)&&!after.Extensions.ContainsKey(key))return;
  var original=Read(before);var actual=Read(after);RequireSameSemantics(original,actual);
  if(after.Configuration.Value?.ContentSha256.Value!=actual.ConfigurationSha256)throw new InvalidDataException("FINANCIAL.MATERIALIZED.PROTECTION_CONFIGURATION_CONFLICT");
 }
 static EsDailyProtectionConstructionRecipe Read(EsDailyStrategySnapshot snapshot)=>snapshot.Extensions.TryGetValue(EsDailyProtectionConstructionRecipeCodec.ExtensionKey,out var node)?EsDailyProtectionConstructionRecipeCodec.Read(node,EsDailyProtectionConstructionRecipeCodec.Limits):throw new InvalidDataException("FINANCIAL.MATERIALIZED.ORIGINAL_PROTECTION_RECIPE_REQUIRED");
 static void RequireSameSemantics(EsDailyProtectionConstructionRecipe original,EsDailyProtectionConstructionRecipe actual)
 {
  if(original with{ProfileId=actual.ProfileId,ProfilePayloadSha256=actual.ProfilePayloadSha256,ConfigurationSha256=actual.ConfigurationSha256,ImplementationSha256=actual.ImplementationSha256,ImplementationMvid=actual.ImplementationMvid,ContentHash=actual.ContentHash}!=actual)
   throw new InvalidDataException("FINANCIAL.MATERIALIZED.PROTECTION_DECISION_OR_COST_CHANGE_FORBIDDEN");
 }
}
