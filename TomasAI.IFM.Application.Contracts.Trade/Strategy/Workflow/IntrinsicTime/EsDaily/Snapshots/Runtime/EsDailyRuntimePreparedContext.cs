using System.Collections;
using System.Collections.Immutable;
using System.Globalization;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
public sealed class EsDailyRuntimePreparedBinding
{
 public EsDailyStrategyCode Strategy {get;}
 public EsDailyStrategySnapshot Facts {get;}
 public EsDailyField<EsDailyResolvedConfiguration> Configuration=>Facts.Configuration;
 public EsDailyField<EsDailyCatalogAssignment> Catalog=>Facts.Catalog;
 public ImmutableDictionary<string,EsDailyCanonicalValue> Extensions=>Facts.Extensions;
 public EsDailyRuntimePreparedBinding(EsDailyStrategyCode strategy,EsDailyStrategySnapshot facts){Strategy=strategy;Facts=facts;}
 public static EsDailyRuntimePreparedBinding Missing(EsDailyStrategyCode strategy,string reason)
 {var trigger=new Capture.EsDailySnapshotCaptureTrigger("RuntimePreparation","Unavailable",Guid.Empty);return new(strategy,EsDailyRuntimeCaptureOwner.MissingFacts(trigger,strategy,reason));}
}
/// <summary>Preparation-only construction. Shared history is never flattened per event.</summary>
public sealed class EsDailyRuntimePreparedContext
{
 public ImmutableDictionary<EsDailyStrategyCode,EsDailyRuntimePreparedBinding> Bindings {get;}
 public ImmutableDictionary<EsDailyNumber,EsDailyRuntimeNumber> Numbers {get;}
 public EsDailyRuntimePreparedContext(IEnumerable<EsDailyRuntimePreparedBinding> bindings)
 {
  var entries=ImmutableDictionary.CreateBuilder<EsDailyStrategyCode,EsDailyRuntimePreparedBinding>();foreach(var b in bindings){if(entries.ContainsKey(b.Strategy))entries[b.Strategy]=EsDailyRuntimePreparedBinding.Missing(b.Strategy,"Conflicting duplicate prepared strategy binding.");else entries[b.Strategy]=b;}foreach(var strategy in Enum.GetValues<EsDailyStrategyCode>())if(!entries.ContainsKey(strategy))entries[strategy]=EsDailyRuntimePreparedBinding.Missing(strategy,"Prepared strategy binding is unavailable.");Bindings=entries.ToImmutable();var numbers=ImmutableDictionary.CreateBuilder<EsDailyNumber,EsDailyRuntimeNumber>(ReferenceEqualityComparer.Instance);var seen=new HashSet<object>(ReferenceEqualityComparer.Instance);
  // This reflection walk occurs once during explicit preparation/load, never during capture or evaluation.
  void Prepare(object? value){if(value is null or string or Enum or Guid or DateOnly or DateTime or DateTimeOffset or TimeSpan or TimeOnly or decimal||value.GetType().IsPrimitive)return;if(!seen.Add(value))return;if(value is EsDailyNumber n){numbers[n]=EsDailyRuntimeNumber.Parse(n);return;}if(value is IEnumerable sequence){foreach(var item in sequence)Prepare(item);return;}foreach(var p in value.GetType().GetProperties(System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.Instance))if(p.GetIndexParameters().Length==0)Prepare(p.GetValue(value));}
  foreach(var b in Bindings.Values){Prepare(b.Configuration);Prepare(b.Catalog);Prepare(b.Facts.Preparation);Prepare(b.Facts.MorningBull.Value?.Guard);Prepare(b.Facts.MorningBull.Value?.History);Prepare(b.Facts.AfternoonBullFade.Value?.History);Prepare(b.Facts.AfternoonBearExtension.Value?.History);}
  Numbers=numbers.ToImmutable();
 }
 public EsDailyRuntimePreparedContext(IEnumerable<EsDailyStrategySnapshot> facts):this(facts.Select(f=>new EsDailyRuntimePreparedBinding(f.Identity.StrategyCode,f))){}
 EsDailyRuntimePreparedContext(ImmutableDictionary<EsDailyStrategyCode,EsDailyRuntimePreparedBinding> bindings,ImmutableDictionary<EsDailyNumber,EsDailyRuntimeNumber> numbers)
 {Bindings=bindings;Numbers=numbers;}
 /// <summary>Cold current-runtime configuration overlay. Share prepared history/numeric caches rather than walking history again per financial Run.</summary>
 public EsDailyRuntimePreparedContext WithConfigurations(IEnumerable<EsDailyStrategySnapshot> facts)
 {
  var updates=facts.ToImmutableDictionary(f=>f.Identity.StrategyCode);var bindings=Bindings.ToBuilder();var numbers=Numbers.ToBuilder();var seen=new HashSet<object>(ReferenceEqualityComparer.Instance);
  void Add(object? value){if(value is null or string or Enum or Guid or DateOnly or DateTime or DateTimeOffset or TimeSpan or TimeOnly or decimal||value.GetType().IsPrimitive)return;if(!seen.Add(value))return;if(value is EsDailyNumber n){if(!numbers.ContainsKey(n))numbers[n]=EsDailyRuntimeNumber.Parse(n);return;}if(value is IEnumerable sequence){foreach(var item in sequence)Add(item);return;}foreach(var p in value.GetType().GetProperties(System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.Instance))if(p.GetIndexParameters().Length==0)Add(p.GetValue(value));}
  foreach(var strategy in Enum.GetValues<EsDailyStrategyCode>())
  {
   var prior=Bindings[strategy];if(!updates.TryGetValue(strategy,out var update))continue;
   var current=prior.Facts with{Configuration=update.Configuration,Catalog=update.Catalog,Extensions=update.Extensions};
   bindings[strategy]=new(strategy,current);Add(current.Configuration);Add(current.Catalog);Add(current.Extensions);
  }
  return new(bindings.ToImmutable(),numbers.ToImmutable());
 }
 public EsDailyRuntimePreparedBinding For(EsDailyStrategyCode strategy)=>Bindings[strategy];
}
public readonly record struct EsDailyRuntimeNumber(EsDailyNumericType Type,bool Parsed,long Int64,decimal Decimal,double Float64,string? Error)
{
 public static EsDailyRuntimeNumber Parse(EsDailyNumber source)
 {
  switch(source.NumericType){
   case EsDailyNumericType.Int64:if(source.BitsHex is null&&Exact(source.ExactText,false)&&long.TryParse(source.ExactText,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out var i))return new(source.NumericType,true,i,i,i,null);break;
   case EsDailyNumericType.Decimal:if(source.BitsHex is null&&Exact(source.ExactText,true)&&decimal.TryParse(source.ExactText,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var d))return new(source.NumericType,true,0,d,(double)d,null);break;
   case EsDailyNumericType.Float64:if(source.ExactText is null&&Hex(source.BitsHex,16)&&ulong.TryParse(source.BitsHex,NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out var b))return new(source.NumericType,true,0,0,BitConverter.UInt64BitsToDouble(b),null);break;
   case EsDailyNumericType.Float32:if(source.ExactText is null&&Hex(source.BitsHex,8)&&uint.TryParse(source.BitsHex,NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out var s))return new(source.NumericType,true,0,0,BitConverter.UInt32BitsToSingle(s),null);break;
  }
  return new(source.NumericType,false,0,0,0,"Invalid original numeric representation.");
 }
 static bool Hex(string? text,int size){if(text?.Length!=size)return false;foreach(var c in text)if(!(c is >= '0' and <= '9' or >= 'a' and <= 'f'))return false;return true;}
 static bool Exact(string? text,bool fraction){if(string.IsNullOrEmpty(text))return false;var i=text[0]=='-'?1:0;if(i==text.Length)return false;if(text[i]=='0'&&i+1<text.Length&&text[i+1]!='.')return false;var digit=false;var dot=false;for(;i<text.Length;i++){var c=text[i];if(c is >= '0' and <= '9'){digit=true;continue;}if(fraction&&c=='.'&&!dot&&digit&&i+1<text.Length){dot=true;digit=false;continue;}return false;}return digit;}
}
/// <summary>Known values shared across events; new event numbers decoded no more than once per handle.</summary>
public sealed class EsDailyRuntimeNumericView(ImmutableDictionary<EsDailyNumber,EsDailyRuntimeNumber> prepared)
{
 readonly Dictionary<EsDailyNumber,EsDailyRuntimeNumber> dynamicValues=new(ReferenceEqualityComparer.Instance);
 public EsDailyRuntimeNumber Read(EsDailyNumber number){if(prepared.TryGetValue(number,out var known))return known;if(dynamicValues.TryGetValue(number,out known))return known;known=EsDailyRuntimeNumber.Parse(number);dynamicValues.Add(number,known);return known;}
}
