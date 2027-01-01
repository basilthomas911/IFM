using System.Globalization;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
public static class EsDailyOperatorValidityCodec
{
 public const string Version="EsDailyOperatorValidity.v1";
 public const string CheckCode="PIPELINE.VALIDITY.v1";
 public static EsDailyCheck Check(long validUntilNs,string basis)=>new(CheckCode,"Performed","Actual operator validity derived from captured published lifetime/source/effectivity bounds.",new EsDailyCanonicalValue.Map([
  KeyValuePair.Create<string,EsDailyCanonicalValue>("schema",new EsDailyCanonicalValue.String(Version)),KeyValuePair.Create<string,EsDailyCanonicalValue>("clockDomain",new EsDailyCanonicalValue.String("SnapshotSourceDomain")),KeyValuePair.Create<string,EsDailyCanonicalValue>("validUntilNs",new EsDailyCanonicalValue.Integer(validUntilNs.ToString(CultureInfo.InvariantCulture))),KeyValuePair.Create<string,EsDailyCanonicalValue>("basis",new EsDailyCanonicalValue.String(basis))]),new EsDailyCanonicalValue.String("NoResetOfCapturedValidity"),[]);
 public static long Read(IEnumerable<EsDailyCheck> checks){var check=checks.Single(c=>c.RuleCode==CheckCode);var fields=((EsDailyCanonicalValue.Map)check.Actual).Entries.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);if(fields.Count!=4||((EsDailyCanonicalValue.String)fields["schema"]).Value!=Version||((EsDailyCanonicalValue.String)fields["clockDomain"]).Value!="SnapshotSourceDomain")throw new InvalidDataException("Unsupported operator validity evidence.");return long.Parse(((EsDailyCanonicalValue.Integer)fields["validUntilNs"]).Value,CultureInfo.InvariantCulture);}
 public static long Read(EsDailyOperatorResult result)=>Read(result.Checks);
}
