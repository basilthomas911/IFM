using System.Collections.Immutable;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;

/// <summary>Explicit synthetic prepared reference input, following the existing IM policy projection.
/// This does not qualify the imported Securities row or claim live as-of availability.</summary>
public static class BacktestingPreparedReferenceConfiguration
{
 public static EsDailySnapshotAuxiliaryTarget Apply(BacktestingPreparedSourceClassification classification,
  BacktestingPreparedStrategyTemplate supplied,string contract,EsDailySnapshotAuxiliaryTarget actual)
 {
  if(classification!=BacktestingPreparedSourceClassification.SyntheticControlled)return actual;
  if(actual.Configuration is not{Status:EsDailyFieldStatus.Present,Value:{} configuration} configured)return actual;
  var expiry=supplied.Configuration.Value?.ConstructionSettings.Value?.Items.SingleOrDefault(item=>item.Name=="ContractLastTradingNs")
   ??throw new InvalidDataException("BACKTEST.PREPARED_REFERENCE.EXACT_INPUT_REQUIRED");
  if(expiry.Value is not{Status:EsDailyFieldStatus.Present,Value:{NumericType:EsDailyNumericType.Int64,Unit:"nanoseconds",ProducerVersion:"ExactFutureDefinition.v1"},SourceReceipt:{} receipt}
   ||receipt.SourceId.Value!=contract||receipt.ClockDomain.Value!="UTC"||receipt.PayloadSha256.Value is not{Length:64})
   throw new InvalidDataException("BACKTEST.PREPARED_REFERENCE.EXACT_CONTRACT_RECEIPT_REQUIRED");
  var original=configuration.ConstructionSettings;
  var settings=(original.Value??new()) with{Items=(original.Value?.Items??[]).Where(item=>item.Name!="ContractLastTradingNs").Append(expiry).ToImmutableArray()};
  var note=EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(new{
   Classification=classification.ToString(),Contract=contract,supplied.Provenance,
   AvailabilityModel="Immutable modeled static preparation input; original receipt availability retained unchanged. Not live as-of reference qualification.",
   OriginalField=expiry,ImportedSecuritiesReferenceUnchanged=true
  },EsDailySnapshotJson.CreateOptions()));
  return actual with{Configuration=configured with{Value=configuration with{ConstructionSettings=original with{Value=settings}}},
   Extensions=actual.Extensions.SetItem("ES.Daily.SyntheticPreparedReference.v1",note)};
 }
}
