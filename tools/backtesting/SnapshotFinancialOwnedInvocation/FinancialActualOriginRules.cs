using System.Globalization;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotFinancialOwnedInvocation;
public static class FinancialActualOriginRules
{
 public const string Producer="ActualNativeJournal.PostAcknowledgement.v1";
 public static EsDailyStrategySnapshot BindOriginFields(EsDailyStrategySnapshot template,FinancialActualActionOriginReceipt origin)
 {
  if(template.ObservationCut.Value is not{} cut||template.ObservationCut.Status!=EsDailyFieldStatus.Present)return template;
  EsDailyField<EsDailyNumber> Number(long value,string unit)=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,unit,Producer,value.ToString(CultureInfo.InvariantCulture)));
  var present=origin.Status==EsDailyFieldStatus.Present;
  var epoch=present?EsDailyField<string>.Present(origin.NativeTradeEpoch.ToString("D")):new EsDailyField<string>{Status=origin.Status,Reason=origin.Reason};
  var ordinal=present?Number(origin.NativeOrdinal!.Value,cut.SourceOrdinal.Value?.Unit??"recordOrdinal"):new EsDailyField<EsDailyNumber>{Status=origin.Status,Reason=origin.Reason};
  var ns=present?Number(origin.EventNs!.Value,cut.ExchangeEventNs.Value?.Unit??"nanoseconds"):new EsDailyField<EsDailyNumber>{Status=origin.Status,Reason=origin.Reason};
  return template with{ObservationCut=template.ObservationCut with{Value=cut with{SourceEpoch=epoch,SourceOrdinal=ordinal,ExchangeEventNs=ns}}};
 }
 public static void RequireReceipt(FinancialOwnedSubject subject,Guid nativeEpoch,FinancialMaterializedAction authored,FinancialActualActionOriginReceipt origin)
 {
  if(origin.Version!=1||origin.Contract!="FinancialActualActionOriginReceipt.v1"||origin.Subject!=subject||origin.ActionId!=authored.ActionId||origin.ActualOriginalRawOrdinal!=authored.OriginalRawOrdinal||origin.ActualAvailableNs!=authored.SourceAvailableNs||origin.ActualApplySequence==0||origin.ActualSourceCausalFrameId==Guid.Empty||origin.NativeTradeEpoch!=nativeEpoch||nativeEpoch==Guid.Empty)throw new InvalidDataException("FINANCIAL.ACTION.ACTUAL_ACK_SUBJECT_AND_AUTHORED_TIMING_REQUIRED");
  if(origin.Status==EsDailyFieldStatus.Present){if(origin.NativeOrdinal is not>0||origin.EventNs is not>0||origin.OriginalCommandId is not{} command||command==Guid.Empty||origin.OriginalCommandSha256 is not{Length:64} hash||!hash.All(char.IsAsciiHexDigitLower)||origin.CommittedEventId is not{} committed||committed==Guid.Empty||origin.CommittedStreamRevision is not>0||origin.CommittedOwnerStream!=subject.SourceSessionId)throw new InvalidDataException("FINANCIAL.ACTION.ACTUAL_COMMITTED_NATIVE_ASSOCIATION_REQUIRED");}
  else if(origin.Status is not(EsDailyFieldStatus.NotCaptured or EsDailyFieldStatus.SourceFault)||string.IsNullOrWhiteSpace(origin.Reason)||origin.NativeOrdinal is not null||origin.EventNs is not null||origin.OriginalCommandId is not null||origin.OriginalCommandSha256 is not null||origin.CommittedEventId is not null||origin.CommittedStreamRevision is not null||origin.CommittedOwnerStream is not null)throw new InvalidDataException("FINANCIAL.ACTION.MISSING_ORIGIN_MUST_REMAIN_EXPLICITLY_MISSING");
 }
 public static void RequireOnlyActualOriginChanges(EsDailyStrategySnapshot before,EsDailyStrategySnapshot after,FinancialActualActionOriginReceipt origin,EsDailyCanonicalLimits limits)
 {
  var expected=BindOriginFields(before,origin);expected=expected with{SnapshotHash=EsDailyCanonical.Hash(EsDailyCanonical.SnapshotValue(expected),limits)};
  if(!JsonElement.DeepEquals(JsonSerializer.SerializeToElement(expected,EsDailySnapshotJson.CreateOptions()),JsonSerializer.SerializeToElement(after,EsDailySnapshotJson.CreateOptions())))throw new InvalidDataException("FINANCIAL.ACTION.UNLISTED_POST_ACK_SNAPSHOT_CHANGE");
 }
 public static string[] ChangedPaths(EsDailyStrategySnapshot before,EsDailyStrategySnapshot after)
 {
  var paths=new List<string>();void Walk(JsonElement a,JsonElement b,string path){
   if(a.ValueKind!=b.ValueKind){paths.Add(path);return;}
   if(a.ValueKind==JsonValueKind.Object){var l=a.EnumerateObject().ToDictionary(x=>x.Name,x=>x.Value,StringComparer.Ordinal);var r=b.EnumerateObject().ToDictionary(x=>x.Name,x=>x.Value,StringComparer.Ordinal);foreach(var key in l.Keys.Union(r.Keys,StringComparer.Ordinal).Order(StringComparer.Ordinal)){var next=path+"/"+key.Replace("~","~0").Replace("/","~1");if(!l.TryGetValue(key,out var x)||!r.TryGetValue(key,out var y))paths.Add(next);else Walk(x,y,next);}}
   else if(a.ValueKind==JsonValueKind.Array){if(a.GetArrayLength()!=b.GetArrayLength()){paths.Add(path);return;}for(var j=0;j<a.GetArrayLength();j++)Walk(a[j],b[j],path+"/"+j);}
   else if(a.GetRawText()!=b.GetRawText())paths.Add(path);
  }
  Walk(JsonSerializer.SerializeToElement(before,EsDailySnapshotJson.CreateOptions()),JsonSerializer.SerializeToElement(after,EsDailySnapshotJson.CreateOptions()),"");return paths.ToArray();
 }

}

