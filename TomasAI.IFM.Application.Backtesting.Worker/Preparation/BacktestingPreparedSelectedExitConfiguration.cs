using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;

/// <summary>Same qualified financial-root data selection, using the pinned prepared template declaration.
/// Actual policy/profile identity and compiled construction owner are retained; no execution readiness is supplied.</summary>
public static class BacktestingPreparedSelectedExitConfiguration
{
 public static EsDailySnapshotAuxiliaryTarget Apply(BacktestingPreparedStrategyTemplate supplied,EsDailySnapshotAuxiliaryTarget actual,
  bool preparedFillAtrConfigured,EsDailyCanonicalLimits limits)
 {
  if(supplied.PolicyDeclarations?.ProtectionConstruction is not{} declared)return actual;
  if(actual.Configuration is not{Status:EsDailyFieldStatus.Present,Value:{}})return actual; // Preserve actual resolver diagnostic; it cannot enter financial execution.
  var selected=EsDailyProtectionConstructionRecipeCodec.Read(EsDailyProtectionConstructionRecipeCodec.Write(declared),limits);
  if(selected.Schema==EsDailyProtectionConstructionRecipeCodec.Version)return actual;
  var code=Enum.Parse<EsDailyStrategyCode>(supplied.Strategy);
  var original=EsDailyProtectionConstructionRecipeCodec.Read(actual.Extensions![EsDailyProtectionConstructionRecipeCodec.ExtensionKey],limits);
  var configuration=actual.Configuration?.Value??throw new InvalidDataException("BACKTEST.SELECTED_EXIT.ACTUAL_PUBLISHED_CONFIGURATION_REQUIRED");
  if(selected.StrategyCode!=code||original.StrategyCode!=selected.StrategyCode||selected.PolicyId!=original.PolicyId||
   selected.ProfileId!=original.ProfileId||selected.ProfilePayloadSha256!=original.ProfilePayloadSha256||
   selected.ExitPolicyVersion==EsDailyExitPolicyVersions.MorningBullDual&&!preparedFillAtrConfigured)
   throw new InvalidDataException("BACKTEST.SELECTED_EXIT.EXPLICIT_CASE_AND_SOURCE_BINDING_REQUIRED:"+code);
  var hash=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(configuration.ContentSha256.Value+"/"+selected.ContentHash)));
  var updated=configuration with{ContentSha256=EsDailyField<string>.Present(hash)};
  var drawdown=selected.StrategyCode==EsDailyStrategyCode.MorningBear&&selected.ExitPolicyVersion==EsDailyExitPolicyVersions.MorningBear1750
   ?selected.PublishedDrawdownUsd:original.PublishedDrawdownUsd;
  var recipe=EsDailySnapshotProtectionPublication.CreateSelected(selected.StrategyCode,original.PolicyId,original.ProfileId,original.ProfilePayloadSha256,
   hash,drawdown,selected.ExitPolicyVersion!,selected.DeclaredRoundTripCostUsd,selected.CostModelId,selected.CostPriceBasis,limits);
  return actual with{Configuration=actual.Configuration! with{Value=updated},Extensions=actual.Extensions!.SetItem(EsDailyProtectionConstructionRecipeCodec.ExtensionKey,recipe)};
 }
}