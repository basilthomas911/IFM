using System.Globalization;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
internal static class EsDailySnapshotRead
{
 internal sealed class Unavailable(string path,bool configuration=false):Exception("Captured "+(configuration?"configuration":"input")+" unavailable: "+path){public string Path=>path;public bool Configuration=>configuration;}
 internal static T Need<T>(EsDailyField<T> field,string path,bool config=false)where T:class=>field is {Status:EsDailyFieldStatus.Present,Value:not null}?field.Value:throw new Unavailable(path,config);
 internal static decimal Exact(EsDailyField<EsDailyNumber> field,string path,bool config=false){var n=Need(field,path,config);return (n.NumericType is EsDailyNumericType.Decimal or EsDailyNumericType.Int64)&&decimal.TryParse(n.ExactText,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var v)?v:throw new Unavailable(path,config);}
 internal static long Integer(EsDailyField<EsDailyNumber> field,string path,bool config=false){var n=Need(field,path,config);return n.NumericType==EsDailyNumericType.Int64&&long.TryParse(n.ExactText,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out var v)?v:throw new Unavailable(path,config);}
 internal static long DurationNs(EsDailyField<EsDailyNumber> field,string path){var n=Need(field,path,true);var value=Exact(field,path,true);var multiplier=n.Unit switch{"seconds"=>1_000_000_000m,"milliseconds"=>1_000_000m,"nanoseconds"=>1m,_=>throw new Unavailable(path+".DeclaredTimeUnit",true)};var ns=value*multiplier;if(ns<0||ns>long.MaxValue||ns!=decimal.Truncate(ns))throw new Unavailable(path+".NonnegativeExactDuration",true);return (long)ns;}
 internal static EsDailyField<EsDailyNumber> Scalar(EsDailyField<EsDailyPolicyScalars> field,string name){var items=Need(field,"PolicyScalars."+name,true).Items.Where(p=>p.Name==name).ToArray();return items.Length==1?items[0].Value:throw new Unavailable("PolicyScalars."+name,true);}
 internal static double Float(EsDailyField<EsDailyNumber> field,string path){var n=Need(field,path);if(n.NumericType!=EsDailyNumericType.Float64||!ulong.TryParse(n.BitsHex,NumberStyles.HexNumber,CultureInfo.InvariantCulture,out var bits))throw new Unavailable(path);var v=BitConverter.UInt64BitsToDouble(bits);return double.IsFinite(v)?v:throw new Unavailable(path+".Finite");}
}
