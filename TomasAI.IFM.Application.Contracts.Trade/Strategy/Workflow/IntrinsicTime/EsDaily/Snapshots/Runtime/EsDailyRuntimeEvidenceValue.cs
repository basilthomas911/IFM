using System.Collections;
using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
/// <summary>Boundary-only conversion of recorded typed check evidence.</summary>
internal static class EsDailyRuntimeEvidenceValue
{
 public static EsDailyCanonicalValue ToCanonical(object? v)=>Project(v,0);
 static EsDailyCanonicalValue Project(object? v,int depth)
 {
  if(depth>64)throw new InvalidDataException("Runtime evidence depth limit exceeded.");if(v is null)return new EsDailyCanonicalValue.Null();if(v is EsDailyCanonicalValue c)return c;
  if(v is EsDailyNumber n)return EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(n,EsDailySnapshotJson.CreateOptions()));
  if(v is string s)return new EsDailyCanonicalValue.String(s);if(v is bool b)return new EsDailyCanonicalValue.Boolean(b);if(v is decimal d)return new EsDailyCanonicalValue.Decimal(d.ToString(CultureInfo.InvariantCulture));if(v is double f)return new EsDailyCanonicalValue.Float64(BitConverter.DoubleToUInt64Bits(f));if(v is float r)return new EsDailyCanonicalValue.Float32(BitConverter.SingleToUInt32Bits(r));
  if(v is sbyte or byte or short or ushort or int or uint or long or ulong)return new EsDailyCanonicalValue.Integer(Convert.ToString(v,CultureInfo.InvariantCulture)!);if(v is Guid id)return new EsDailyCanonicalValue.String(id.ToString("D"));if(v is Enum e){if(!Enum.IsDefined(e.GetType(),e))throw new InvalidDataException("Unknown evidence enum.");return new EsDailyCanonicalValue.String(e.ToString());}
  if(v is DateOnly date)return new EsDailyCanonicalValue.String(date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture));if(v is DateTime utc)return new EsDailyCanonicalValue.String(utc.ToString("O",CultureInfo.InvariantCulture));if(v is DateTimeOffset offset)return new EsDailyCanonicalValue.String(offset.ToString("O",CultureInfo.InvariantCulture));
  var type=v.GetType();var entries=ImmutableArray.CreateBuilder<KeyValuePair<string,EsDailyCanonicalValue>>();
  if(v is IDictionary dict){foreach(DictionaryEntry x in dict){if(x.Key is not string key)throw new InvalidDataException("String map keys required.");entries.Add(KeyValuePair.Create(key,Project(x.Value,depth+1)));}return new EsDailyCanonicalValue.Map(entries.ToImmutable());}
  var map=type.GetInterfaces().Any(i=>i.IsGenericType&&(i.GetGenericTypeDefinition()==typeof(IReadOnlyDictionary<,>)||i.GetGenericTypeDefinition()==typeof(IDictionary<,>))&&i.GetGenericArguments()[0]==typeof(string));
  if(map&&v is IEnumerable pairs){foreach(var x in pairs){var t=x!.GetType();entries.Add(KeyValuePair.Create((string)t.GetProperty("Key")!.GetValue(x)!,Project(t.GetProperty("Value")!.GetValue(x),depth+1)));}return new EsDailyCanonicalValue.Map(entries.ToImmutable());}
  if(v is IEnumerable values){var list=ImmutableArray.CreateBuilder<EsDailyCanonicalValue>();foreach(var x in values)list.Add(Project(x,depth+1));return new EsDailyCanonicalValue.List(list.ToImmutable());}
  foreach(var p in type.GetProperties(BindingFlags.Instance|BindingFlags.Public)){if(p.GetIndexParameters().Length!=0||p.GetMethod is null)continue;var ignore=p.GetCustomAttribute<JsonIgnoreAttribute>();if(ignore?.Condition==JsonIgnoreCondition.Always)continue;var x=p.GetValue(v);if(ignore?.Condition==JsonIgnoreCondition.WhenWritingNull&&x is null)continue;if(ignore?.Condition==JsonIgnoreCondition.WhenWritingDefault&&(x is null||(p.PropertyType.IsValueType&&Equals(x,Activator.CreateInstance(p.PropertyType)))))continue;entries.Add(KeyValuePair.Create(p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name??JsonNamingPolicy.CamelCase.ConvertName(p.Name),Project(x,depth+1)));}
  return new EsDailyCanonicalValue.Map(entries.ToImmutable());
 }
}
