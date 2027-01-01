using System.Security.Cryptography;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
/// <summary>Actual compiled construction owner and exact published profile. No Accepted event or synthetic source trail.</summary>
public static class EsDailySnapshotProtectionPublication
{
 static readonly Lazy<string> Implementation=new(()=>Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(typeof(EsDailySnapshotCompositionPolicy).Assembly.Location))));
 /// <summary>Explicit versioned data selection over the same actual compiled owner and published construction profile.</summary>
 public static EsDailyCanonicalValue CreateSelected(EsDailyStrategyCode target,string policyId,string profileId,string profilePayloadHash,
  string configurationHash,decimal? publishedDrawdownUsd,string exitPolicyVersion,decimal? declaredRoundTripCostUsd,
  string? costModelId,string? costPriceBasis,EsDailyCanonicalLimits limits)
 {
  var recipe=EsDailyProtectionConstructionRecipeCodec.Seal(new(EsDailyProtectionConstructionRecipeCodec.SelectedVersion,target,policyId,profileId,profilePayloadHash,configurationHash,
   Implementation.Value,typeof(EsDailySnapshotCompositionPolicy).Assembly.ManifestModule.ModuleVersionId,publishedDrawdownUsd,"")
   {ExitPolicyVersion=exitPolicyVersion,DeclaredRoundTripCostUsd=declaredRoundTripCostUsd,CostModelId=costModelId,CostPriceBasis=costPriceBasis},limits);
  var value=EsDailyProtectionConstructionRecipeCodec.Write(recipe);_=EsDailyProtectionConstructionRecipeCodec.Read(value,limits);return value;
 } public static EsDailyCanonicalValue Create(EsDailyStrategyCode target,string policyId,string profileId,string profilePayloadHash,
  string configurationHash,decimal? publishedDrawdownUsd,EsDailyCanonicalLimits limits)
 {
  var recipe=EsDailyProtectionConstructionRecipeCodec.Seal(new(EsDailyProtectionConstructionRecipeCodec.Version,target,policyId,profileId,profilePayloadHash,configurationHash,Implementation.Value,typeof(EsDailySnapshotCompositionPolicy).Assembly.ManifestModule.ModuleVersionId,publishedDrawdownUsd,""),limits);
  return EsDailyProtectionConstructionRecipeCodec.Write(recipe);
 }
}
