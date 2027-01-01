using System.Collections.Immutable;
using System.Globalization;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
public sealed record EsDailySelectedNativeEntry(string SnapshotHash,long Ordinal,decimal Price,decimal? Fraction,decimal? LogicalTarget,int WaveDirection,int OrderDirection);
public static class EsDailySelectedNativeEntryCodec
{
 public const string Version="EsDailySelectedNativeEntry.v1";
 public const string CheckCode="TS.NATIVE_ENTRY.v1";
 public static EsDailyCanonicalValue.Map Write(EsDailySelectedNativeEntry e)
 {
  EsDailyCanonicalValue D(decimal? v)=>v is{}n?new EsDailyCanonicalValue.Decimal(n.ToString(CultureInfo.InvariantCulture)):new EsDailyCanonicalValue.Null();
  EsDailyCanonicalValue I(long n)=>new EsDailyCanonicalValue.Integer(n.ToString(CultureInfo.InvariantCulture));
  return new(new Dictionary<string,EsDailyCanonicalValue>{{"schema",new EsDailyCanonicalValue.String(Version)},{"snapshotHash",new EsDailyCanonicalValue.String(e.SnapshotHash)},{"ordinal",I(e.Ordinal)},{"price",D(e.Price)},{"fraction",D(e.Fraction)},{"logicalTarget",D(e.LogicalTarget)},{"waveDirection",I(e.WaveDirection)},{"orderDirection",I(e.OrderDirection)}}.ToImmutableArray());
 }
 public static EsDailySelectedNativeEntry Read(EsDailyOperatorResult selection)
 {
  if(selection.Operator!=EsDailyOperator.TradeSelection||selection.ExecutionStatus!=EsDailyExecutionStatus.Evaluated||selection.BusinessDecision!=EsDailyBusinessDecision.Selected)throw new InvalidDataException("Actual Selected result required.");
  var check=selection.CandidateAssessment?.Checks.Single(c=>c.RuleCode==CheckCode)??throw new InvalidDataException("Actual native-entry decision evidence required.");
  var fields=((EsDailyCanonicalValue.Map)check.Actual).Entries.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);
  string S(string key)=>((EsDailyCanonicalValue.String)fields[key]).Value;long I(string key)=>long.Parse(((EsDailyCanonicalValue.Integer)fields[key]).Value,CultureInfo.InvariantCulture);
  decimal? D(string key)=>fields[key] is EsDailyCanonicalValue.Null?null:decimal.Parse(((EsDailyCanonicalValue.Decimal)fields[key]).Value,CultureInfo.InvariantCulture);
  if(fields.Count!=8||S("schema")!=Version||S("snapshotHash")!=selection.SnapshotHash)throw new InvalidDataException("Native-entry codec/version/snapshot conflict.");
  return new(S("snapshotHash"),I("ordinal"),D("price")??throw new InvalidDataException("Missing native source price."),D("fraction"),D("logicalTarget"),checked((int)I("waveDirection")),checked((int)I("orderDirection")));
 }
}
