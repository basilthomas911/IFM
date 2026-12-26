using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
namespace Ifm.InMemoryCSharp;
public static class CampaignRiskInput
{
 public static EsDailySnapshotSourceView SyntheticModel(EsDailySnapshotSourceView source,EsDailySnapshotCaptureTrigger trigger,string originalCaseSha256)
 {
  var targets=source.Targets.ToImmutableDictionary(p=>p.Key,p=>{
   var s=p.Value;var original=EsDailyCapturedRiskAuthorityCodec.Read(s.Extensions[EsDailyCapturedRiskAuthorityCodec.ExtensionKey]);
   if(original.ProvenanceKind!="SyntheticControlled")throw new InvalidDataException("IM.CAMPAIGN.EXPLICIT_SYNTHETIC_RISK_MODEL_REQUIRED");
   // Typed calculation inputs only, explicitly supported by the normal codec. No grant, reserve, owner or financial adapter exists here.
   // This is a newly declared calculation-only model, not a retimestamped actual financial receipt.
   // Its availability is the synthetic trigger cut; inherited template receipt times are not authority.
   var cut=trigger.KnowledgeCutNs??throw new InvalidDataException("IM.CAMPAIGN.MODEL_CUT_REQUIRED");
   var maximumAge=s.Configuration.Value?.SignalMaximumAge;
   if(cut<=0||cut%100!=0||maximumAge is not{Status:EsDailyFieldStatus.Present,Value:{NumericType:EsDailyNumericType.Int64,Unit:"seconds",ExactText:{} seconds}}||
    !int.TryParse(seconds,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out var validitySeconds)||validitySeconds is <1 or >120)
    throw new InvalidDataException("IM.CAMPAIGN.DECLARED_FINITE_MODEL_VALIDITY_REQUIRED");
   var modelTime=DateTime.UnixEpoch.AddTicks(cut/100);
   var modelCut=EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,"nanoseconds","IM.SyntheticRiskModelCut",
    ExactText:cut.ToString(System.Globalization.CultureInfo.InvariantCulture)));
   var receipt=new EsDailySourceReceipt{SourceId=EsDailyField<string>.Present("SyntheticControlled.FrozenRiskModel/"+originalCaseSha256),SourceVersion=EsDailyField<string>.Present("IM.FaultCampaign.RiskInputs.v2"),
    ObservedNs=modelCut,AvailableNs=modelCut,PayloadSha256=EsDailyField<string>.Present(EsDailyCapturedRiskAuthorityCodec.Hash(original,CampaignPreparation.Limits)),ClockDomain=EsDailyField<string>.Present("UTC")};
   // Declare a new controlled calculation window from the captured signal policy.
   // This never updates a recorded owner receipt or supplies spending authority.
   var model=original with{Namespace=trigger.Namespace,EvaluationScopeId=trigger.EvaluationScopeId,ProducerVersion="IM.FaultCampaign.RiskInputs.v2",ProvenanceKind="SyntheticControlled",Receipt=receipt,
    Authority=original.Authority with{EvaluatedAtUtc=modelTime,ValidUntilUtc=modelTime.AddSeconds(validitySeconds)}};
   return s with{Extensions=s.Extensions.SetItem(EsDailyCapturedRiskAuthorityCodec.ExtensionKey,EsDailyCapturedRiskAuthorityCodec.Write(model))};
  });
  return source with{Targets=targets};
 }
}
