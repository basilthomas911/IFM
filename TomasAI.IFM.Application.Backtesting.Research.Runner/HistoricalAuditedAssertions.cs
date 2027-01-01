using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Research;
namespace TomasAI.IFM.Application.Backtesting.Research.Runner;
public sealed record ResearchReadbackSubject(Guid RunId,long Generation,string GroupId,string ProducerDescriptorSha256,string ProfileSha256,string PackageSha256);
/// <summary>Independent post-run expectation. This type is never accepted by a snapshot producer or operator.</summary>
public sealed record ResearchAuditedFieldAssertion(string AssertionId,string Layer,EsDailyStrategyCode Target,EsDailyOperator? Operator,
 bool ReadSnapshot,string JsonPointer,EsDailyCanonicalValue Expected,string ExpectedArtifactSha256,ResearchComparisonQualification Qualification,string? ReviewedDifferenceReference=null);
public sealed record ResearchAuditedAssertionReport(string Contract,ResearchReadbackSubject Subject,
 ImmutableArray<ResearchLayerDifference> Differences,ResearchLayerDifference? FirstUnexplainedMismatch,ResearchLayerDifference? FirstUnavailableEvidence,
 ResearchComparisonVerdict Verdict,bool ObservedMarketAndFinancialParityQualified=false);
/// <summary>Compares independent assertions with actual audit readback; never feeds expected values into strategy evaluation.</summary>
public static class HistoricalAuditedAssertions
{
 public static ResearchAuditedAssertionReport Compare(ResearchReadbackSubject subject,EsDailyHistoricalAuditReadback actual,
  IReadOnlyList<ResearchAuditedFieldAssertion> assertions,EsDailyCanonicalLimits limits)
 {
  if(assertions.Count>limits.MaxCollectionCount||assertions.Select(a=>a.AssertionId).Distinct(StringComparer.Ordinal).Count()!=assertions.Count)throw new InvalidDataException("RESEARCH.ASSERTION.IDENTITY_OR_COUNT_BOUND");
  var anchored=subject.RunId!=Guid.Empty&&subject.Generation>0&&Hash(subject.ProducerDescriptorSha256)&&Hash(subject.ProfileSha256)&&Hash(subject.PackageSha256)&&actual.Version==1&&actual.Contract=="EsDailyHistoricalAuditReadback.v1"&&actual.RunId==subject.RunId&&actual.Generation==subject.Generation&&actual.GroupId==subject.GroupId&&actual.ProducerDescriptorSha256==subject.ProducerDescriptorSha256&&actual.ProfileSha256==subject.ProfileSha256&&actual.PackageSha256==subject.PackageSha256&&actual.QueryOwner=="SnapshotRuntime.SourceOwnedPostgres.v1"&&!string.IsNullOrWhiteSpace(actual.QueryReceiptId)&&!string.IsNullOrWhiteSpace(actual.ActualReadReceipt.SourceId.Value)&&Positive(actual.ActualReadReceipt.ObservedNs)&&Positive(actual.ActualReadReceipt.AvailableNs)&&!actual.RecordedDecisions.IsDefault&&actual.MissingOrConflictingEvidence.IsEmpty&&actual.RecordedDecisions.All(r=>r.Result.Identity.GroupId==subject.GroupId&&Recorded(r,limits));
  var differences=ImmutableArray.CreateBuilder<ResearchLayerDifference>();
  foreach(var assertion in assertions){
   var qualification=assertion.Qualification;EsDailyCanonicalValue? observed=null;string? eventHash=null;
   if(anchored&&qualification.Scope!=ResearchComparisonScope.ObservedMarketAndFinancial){
    var records=actual.RecordedDecisions.Where(r=>r.Result.Identity.StrategyCode==assertion.Target&&(assertion.Operator is null||r.Result.Operator==assertion.Operator)).ToArray();
    if(assertion.ReadSnapshot){var snapshots=records.Where(r=>r.RecordedSnapshot is not null).Select(r=>r.RecordedSnapshot!).DistinctBy(s=>s.SnapshotHash).ToArray();if(snapshots.Length==1){observed=Read(JsonSerializer.SerializeToElement(snapshots[0],EsDailySnapshotJson.CreateOptions()),assertion.JsonPointer);eventHash=records[0].EventPayloadSha256;}}
    else if(records.Length==1){observed=Read(JsonSerializer.SerializeToElement(records[0].Result,EsDailySnapshotJson.CreateOptions()),assertion.JsonPointer);eventHash=records[0].EventPayloadSha256;}
   }
   if(!Hash(assertion.ExpectedArtifactSha256)||!Hash(eventHash)||observed is null)qualification=qualification with{SourcesComplete=false};
   var difference=HistoricalLayerComparison.Discrete(assertion.Layer,assertion.AssertionId+":"+assertion.JsonPointer,EsDailyCanonical.Hash(assertion.Expected,limits),observed is null?null:EsDailyCanonical.Hash(observed,limits),qualification,assertion.ReviewedDifferenceReference) with{Expected=Summary(assertion.Expected,limits),Actual=observed is null?null:Summary(observed,limits)};
   differences.Add(difference with{Explanation=difference.Explanation+" Expected artifact="+assertion.ExpectedArtifactSha256+"; actual persisted event payload="+(eventHash??"unavailable")+"."});
  }
  var ledger=differences.ToImmutable();return new("HistoricalAuditedAssertions.v1",subject,ledger,ledger.FirstOrDefault(d=>d.Verdict==ResearchComparisonVerdict.UnexplainedMismatch),ledger.FirstOrDefault(d=>d.Verdict==ResearchComparisonVerdict.NotQualifiedForScope),HistoricalLayerComparison.Overall(ledger));
 }
 static EsDailyCanonicalValue? Read(JsonElement root,string pointer)
 {
  if(pointer.Length>2048||!pointer.StartsWith("/",StringComparison.Ordinal))return null;var current=root;
  foreach(var token in pointer[1..].Split('/')){var key=token.Replace("~1","/",StringComparison.Ordinal).Replace("~0","~",StringComparison.Ordinal);if(current.ValueKind==JsonValueKind.Object){if(!current.TryGetProperty(key,out var next))return null;current=next;}else if(current.ValueKind==JsonValueKind.Array&&int.TryParse(key,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out var index)&&index>=0&&index<current.GetArrayLength())current=current[index];else return null;}
  return EsDailyCanonical.FromJson(current);
 }
 static string Summary(EsDailyCanonicalValue value,EsDailyCanonicalLimits limits)=>value switch{EsDailyCanonicalValue.Null=>"null",EsDailyCanonicalValue.Boolean b=>b.Value?"true":"false",EsDailyCanonicalValue.String s when s.Value.Length<=128=>JsonSerializer.Serialize(s.Value),EsDailyCanonicalValue.Integer i when i.Value.Length<=128=>i.Value,EsDailyCanonicalValue.Decimal d when d.Value.Length<=128=>d.Value,EsDailyCanonicalValue.Float64 f=>"float64bits:"+f.Bits.ToString("x16",System.Globalization.CultureInfo.InvariantCulture),EsDailyCanonicalValue.Float32 f=>"float32bits:"+f.Bits.ToString("x8",System.Globalization.CultureInfo.InvariantCulture),_=>"canonical-sha256:"+EsDailyCanonical.Hash(value,limits)};
 static bool Hash(string? value)=>value is{Length:64}&&value.All(Uri.IsHexDigit);
 static bool Positive(EsDailyField<EsDailyNumber> value)=>value.Status==EsDailyFieldStatus.Present&&long.TryParse(value.Value?.ExactText,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out var n)&&n>0;
 static bool Recorded(EsDailyHistoricalRecordedDecision row,EsDailyCanonicalLimits limits)=>Guid.TryParse(row.PersistedEventReceipt.EventId.Value,out var id)&&id!=Guid.Empty&&Positive(row.PersistedEventReceipt.StreamRevision)&&Hash(row.EventPayloadSha256)&&row.EventPayloadSha256==row.PersistedEventReceipt.PayloadSha256.Value&&row.RecordedSnapshot is {} snapshot&&snapshot.Identity==row.Result.Identity&&snapshot.SnapshotHash==row.Result.SnapshotHash&&EsDailySnapshotWire.Hash(snapshot,limits)==row.Result.SnapshotHash&&EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(row.Result,EsDailySnapshotJson.CreateOptions())),limits)==row.ResultContentSha256;
}


