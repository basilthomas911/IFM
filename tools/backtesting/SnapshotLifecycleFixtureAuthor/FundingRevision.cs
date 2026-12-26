using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
internal static class FundingRevision
{
 internal static EsDailyStrategySnapshot Apply(EsDailyStrategySnapshot value,EsDailyCanonicalLimits limits)
 {
  var options=EsDailySnapshotJson.CreateOptions();var fields=((EsDailyCanonicalValue.Map)value.Extensions["ES.Daily.ResolvedRiskPolicy.v1"]).Entries.ToDictionary(x=>x.Key,x=>x.Value);
  var original=RiskParameterSet.Read(((EsDailyCanonicalValue.String)fields["payloadJson"]).Value);
  var policy=original with{Version=checked(original.Version+1),MarginPerGrossContract=50000m};policy.Validate();
  fields["payloadJson"]=new EsDailyCanonicalValue.String(policy.Serialize());fields["payloadSha256"]=new EsDailyCanonicalValue.String(policy.Hash());
  var captured=EsDailyCapturedRiskAuthorityCodec.Read(value.Extensions[EsDailyCapturedRiskAuthorityCodec.ExtensionKey]);
  captured=captured with{ProducerVersion="SyntheticControlled.SP12.Funding.v2",Authority=captured.Authority with{AvailableCash=100000,RiskCapital=100000,PerTradeLossBudget=100000m*policy.PerTradeRiskFraction}};
  var financial=value.FinancialObservation.Value!;var config=value.Configuration.Value!;
  var revised=config with{RiskPolicy=EsDailyField<string>.Present(policy.Hash()),FundingSettings=EsDailyField<EsDailyPolicyScalars>.Present(new(){Items=[new("MarginPerGrossContract",Money(50000)),new("VariationReservePerGrossContract",Money(1000)),new("FeePerGrossContract",Money(1))]}),ContentSha256=EsDailyField<string>.Missing("Recomputed below from complete controlled configuration")};
  revised=revised with{ContentSha256=EsDailyField<string>.Present(EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(revised,options)),limits))};
  var originalRecipe=EsDailyProtectionConstructionRecipeCodec.Read(value.Extensions[EsDailyProtectionConstructionRecipeCodec.ExtensionKey],limits);
  var recipe=EsDailyProtectionConstructionRecipeCodec.Seal(originalRecipe with{ConfigurationSha256=revised.ContentSha256.Value!,ContentHash=""},limits);
  var receipt=new EsDailySourceReceipt{SourceId=EsDailyField<string>.Present("SyntheticControlled.SP12.FundingConfiguration"),SourceVersion=EsDailyField<string>.Present("2"),AvailableNs=value.ObservationCut.Value!.KnowledgeCutNs,PayloadSha256=revised.ContentSha256,ClockDomain=EsDailyField<string>.Present("Original.UTC")};
  return value with{SnapshotHash=null,Configuration=value.Configuration with{Value=revised,SourceReceipt=receipt},FinancialObservation=value.FinancialObservation with{Value=financial with{Cash=Money(100000),AvailableCapital=Money(100000)}},Extensions=value.Extensions.SetItem("ES.Daily.ResolvedRiskPolicy.v1",new EsDailyCanonicalValue.Map(fields.ToImmutableArray())).SetItem(EsDailyCapturedRiskAuthorityCodec.ExtensionKey,EsDailyCapturedRiskAuthorityCodec.Write(captured)).SetItem(EsDailyProtectionConstructionRecipeCodec.ExtensionKey,EsDailyProtectionConstructionRecipeCodec.Write(recipe))};
 }
 static EsDailyField<EsDailyNumber> Money(decimal value)=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Decimal,"USD","SyntheticControlled.SP12.Funding.v2",value.ToString(CultureInfo.InvariantCulture)));
}
