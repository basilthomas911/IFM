using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
namespace Ifm.SnapshotFinancialNormalRoot;
/// <summary>Combines an explicitly pinned case selection with genuine published configuration; never supplies execution readiness.</summary>
public static class FinancialPreparedSelectedExitConfiguration
{
 public const string DeclarationKey="ES.Daily.SelectedExitDeclaration.v1";
 public static EsDailySnapshotAuxiliaryTarget Apply(EsDailyStrategySnapshot supplied,EsDailySnapshotAuxiliaryTarget actual,
  bool preparedFillAtrConfigured,EsDailyCanonicalLimits limits)
 {
  if(!supplied.Extensions.TryGetValue(EsDailyProtectionConstructionRecipeCodec.ExtensionKey,out var node))return actual;
  var selected=EsDailyProtectionConstructionRecipeCodec.Read(node,limits);if(selected.Schema==EsDailyProtectionConstructionRecipeCodec.Version)return actual;
  var original=EsDailyProtectionConstructionRecipeCodec.Read(actual.Extensions![EsDailyProtectionConstructionRecipeCodec.ExtensionKey],limits);
  var configuration=actual.Configuration?.Value??throw new InvalidDataException("FINANCIAL.SELECTED_EXIT.ACTUAL_PUBLISHED_CONFIGURATION_REQUIRED");
  if(selected.StrategyCode!=supplied.Identity.StrategyCode||original.StrategyCode!=selected.StrategyCode||selected.PolicyId!=original.PolicyId||selected.ProfileId!=original.ProfileId||selected.ProfilePayloadSha256!=original.ProfilePayloadSha256||
   selected.ExitPolicyVersion==EsDailyExitPolicyVersions.MorningBullDual&&!preparedFillAtrConfigured)
   throw new InvalidDataException("FINANCIAL.SELECTED_EXIT.EXPLICIT_CASE_AND_SOURCE_BINDING_REQUIRED");
  var hash=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(configuration.ContentSha256.Value+"/"+selected.ContentHash)));
  var updated=configuration with{ContentSha256=EsDailyField<string>.Present(hash)};
  var drawdown=selected.StrategyCode==EsDailyStrategyCode.MorningBear&&selected.ExitPolicyVersion==EsDailyExitPolicyVersions.MorningBear1750
   ?selected.PublishedDrawdownUsd:original.PublishedDrawdownUsd;
  var recipe=EsDailySnapshotProtectionPublication.CreateSelected(selected.StrategyCode,original.PolicyId,original.ProfileId,original.ProfilePayloadSha256,hash,
   drawdown,selected.ExitPolicyVersion!,selected.DeclaredRoundTripCostUsd,selected.CostModelId,selected.CostPriceBasis,limits);
  return actual with{Configuration=actual.Configuration! with{Value=updated},Extensions=actual.Extensions!.SetItem(EsDailyProtectionConstructionRecipeCodec.ExtensionKey,recipe)};
 }
}
