using System.Globalization;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Exact original-ordinal completed-second facts. No eligibility or accepted-decision dependency.</summary>
public static class EsDailySnapshotPressurePublication
{
 public static EsDailyField<EsDailyPressureFacts> Create(EsDailyFactOnlyNativePublication source,int? originalDirection)
 {
  if(source.PressureFacts is not {} facts)return EsDailyField<EsDailyPressureFacts>.Missing("Original pressure window primitives were not retained.");
  if(source.Facts.Frame.OriginalSourceOrdinal is null||facts.SignalNs!=source.Facts.Frame.EventNs||facts.MaximumSourceNs>facts.SignalNs)return new(){Status=EsDailyFieldStatus.SourceFault,Reason="Pressure primitives do not identify the original captured source ordinal/time."};
  var receipt=new EsDailySourceReceipt{SourceId=Text("EsDailyPriceVolume.Measure"),SourceVersion=Text("OriginalCompletedSecondPressure.v1"),SourceEpoch=Text(source.Facts.SourceEpoch.ToString("D")),SourceOrdinal=N(source.Facts.Frame.OriginalSourceOrdinal!.Value,"recordOrdinal"),EventNs=N(facts.SignalNs),KnownThroughNs=N(facts.MaximumSourceNs),AvailableNs=N(source.Facts.AvailableNs),PayloadSha256=string.IsNullOrEmpty(source.OriginalInputSha256)?new():Text(source.OriginalInputSha256),ClockDomain=Text("UTC")};
  var result=originalDirection is -1 or 1?EsDailyPriceVolume.Evaluate(facts,originalDirection.Value):null;
  var fallback=result is null?null:result.Qualified?null:"UnqualifiedPV";
  return EsDailyField<EsDailyPressureFacts>.Present(new(){RecentStartExclusiveNs=N(facts.SignalNs-30_000_000_000),RecentEndInclusiveNs=N(facts.SignalNs),BaselineStartExclusiveNs=N(facts.SignalNs-1_830_000_000_000),BaselineEndInclusiveNs=N(facts.SignalNs-30_000_000_000),RecentVolume=F(facts.RecentVolume,"contracts"),BaselineVolume=F(facts.BaselineVolume,"contracts"),BaselineUsableSeconds=F(facts.BaselineCoverageSeconds,"seconds"),Activity=result?.Activity is {} activity?F(activity,"ratio"):new(),Efficiency=result is {} r?F(r.Efficiency,"ratio"):new(),GapThresholdSeconds=N(60,"seconds"),GapVolume=F(facts.RecentGapVolume,"contracts"),GapVolumeShare=result?.GapVolumeShare is {} share?F(share,"ratio"):new(),Qualification=result is null?EsDailyField<string>.Missing("Original wave direction is unavailable; no assumed directional pressure."):Text(result.Qualified?"Qualified":"Unqualified"),FallbackReason=fallback is null?new():Text(fallback),MaximumSourceNs=N(facts.MaximumSourceNs),Receipt=EsDailyField<EsDailySourceReceipt>.Present(receipt)},receipt);
 }
 static EsDailyField<string> Text(string s)=>EsDailyField<string>.Present(s);
 static EsDailyField<EsDailyNumber> N(long value,string unit="nanoseconds")=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,unit,"OriginalCompletedSecondPressure.v1",ExactText:value.ToString(CultureInfo.InvariantCulture)));
 static EsDailyField<EsDailyNumber> F(double value,string unit)=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Float64,unit,"OriginalCompletedSecondPressure.v1",BitsHex:BitConverter.DoubleToUInt64Bits(value).ToString("x16",CultureInfo.InvariantCulture)));
}
