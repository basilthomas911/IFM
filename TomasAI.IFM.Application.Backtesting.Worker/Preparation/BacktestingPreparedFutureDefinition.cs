using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;
/// <summary>Cold normal provider projection for an exact retained reference; never substitutes a prepared expiry or changes Securities.</summary>
public static class BacktestingPreparedFutureDefinition
{
 public static bool IsQualified(FuturesContractV3ReadModel d,string contract)=>d.ContractId==contract&&d.SchemaVersion>=1&&d.Symbol=="ES"&&d.Dataset=="GLBX.MDP3"&&d.MultiplierValue is >0&&d.TickSize is >0&&d.DefinitionDigest is{Length:64}&&d.LastTradingUtc is{} last&&last.Offset==TimeSpan.Zero;
 public static FuturesContractV3ReadModel Project(FuturesContractV3ReadModel retained,InstrumentDefinitionSelection provider,DateTimeOffset at)
 {
  if(provider.Deleted||provider.InstrumentClass!="F"||provider.Root!="ES"||provider.Dataset!=retained.Dataset||provider.DefinitionDigest!=retained.DefinitionDigest||provider.InstrumentId!=retained.InstrumentId||provider.PublisherId!=retained.PublisherId||provider.RawSymbol!=retained.RawSymbol||provider.DefinitionTimestampUtc>at||provider.ActivationUtc>at||provider.ExpirationUtc is null||provider.ExpirationUtc<=at)
   throw new InvalidDataException("BACKTEST.FINANCIAL.EXACT_ASOF_PROVIDER_REFERENCE_REQUIRED");
  var projected=StoredFuturesContractDiscovery.Project(provider,[retained]);
  if(projected.ContractId!=retained.ContractId||projected.Symbol!=retained.Symbol||projected.Currency!=retained.Currency||projected.Exchange!=retained.Exchange||projected.MultiplierValue!=retained.MultiplierValue||projected.TickSize!=retained.TickSize||projected.LastTradingUtc is not{} end||end.Offset!=TimeSpan.Zero)
   throw new InvalidDataException("BACKTEST.FINANCIAL.PROVIDER_REFERENCE_ECONOMICS_MISMATCH");
  return projected;
 }
 public static void RequireFinal(EsDailySnapshotAuxiliaryTarget target,string contract)
 {
  var expiry=target.Configuration?.Value?.ConstructionSettings.Value?.Items.SingleOrDefault(v=>v.Name=="ContractLastTradingNs")?.Value;
  if(expiry is not{Status:EsDailyFieldStatus.Present,Value:{NumericType:EsDailyNumericType.Int64,Unit:"nanoseconds",ProducerVersion:"ExactFutureDefinition.v1"},SourceReceipt:{} receipt}||!long.TryParse(expiry.Value.ExactText,out var ns)||ns<=0||receipt.SourceId.Value!=contract||receipt.ClockDomain.Value!="UTC"||receipt.PayloadSha256.Value is not{Length:64})
   throw new InvalidDataException("BACKTEST.FINANCIAL.FINAL_EXACT_FUTURE_DEFINITION_UNAVAILABLE");
 }
 public static void RequireSelectedExit(BacktestingPreparedStrategyTemplate supplied,EsDailySnapshotAuxiliaryTarget target,EsDailyCanonicalLimits limits)
 {
  if(supplied.PolicyDeclarations?.ProtectionConstruction is not{Schema:EsDailyProtectionConstructionRecipeCodec.SelectedVersion} expected)return;
  if(!target.Extensions.TryGetValue(EsDailyProtectionConstructionRecipeCodec.ExtensionKey,out var node))throw new InvalidDataException("BACKTEST.FINANCIAL.FINAL_SELECTED_EXIT_UNAVAILABLE");
  var actual=EsDailyProtectionConstructionRecipeCodec.Read(node,limits);
  if(actual.ExitPolicyVersion!=expected.ExitPolicyVersion||actual.DeclaredRoundTripCostUsd!=expected.DeclaredRoundTripCostUsd||actual.CostModelId!=expected.CostModelId||actual.CostPriceBasis!=expected.CostPriceBasis||actual.PublishedDrawdownUsd!=expected.PublishedDrawdownUsd)
   throw new InvalidDataException("BACKTEST.FINANCIAL.FINAL_SELECTED_EXIT_MISMATCH");
 }
}
