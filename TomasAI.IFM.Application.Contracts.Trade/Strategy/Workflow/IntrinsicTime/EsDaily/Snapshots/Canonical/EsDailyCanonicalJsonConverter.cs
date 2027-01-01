using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed class EsDailyCanonicalJsonConverter : JsonConverter<EsDailyCanonicalValue>
{
 public override EsDailyCanonicalValue Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) { using var d=JsonDocument.ParseValue(ref reader); return ReadNode(d.RootElement); }
 public static EsDailyCanonicalValue ReadNode(JsonElement e)
 {
  if(e.ValueKind!=JsonValueKind.Object) throw new JsonException("Expected typed object.");
  var fields=e.EnumerateObject().ToArray(); if(fields.Select(f=>f.Name).Distinct(StringComparer.Ordinal).Count()!=fields.Length) throw new JsonException("Duplicate node property.");
  var t=e.GetProperty("type").GetString(); var allowed=t=="Null"?new[]{"type"}: t is "Float32" or "Float64"?new[]{"type","bitsHex"}:new[]{"type","value"};
  if(fields.Length!=allowed.Length||fields.Any(f=>!allowed.Contains(f.Name,StringComparer.Ordinal))) throw new JsonException("Unexpected typed fields.");
  string Text()=>e.GetProperty("value").GetString()??throw new JsonException("Null text.");
  ulong Bits(int n) {var s=e.GetProperty("bitsHex").GetString(); if(s is null||s.Length!=n||s.Any(c=>!(c is >= '0' and <= '9' or >= 'a' and <= 'f'))) throw new JsonException("Expected lowercase fixed-width bits."); return ulong.Parse(s,NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture);}
  return t switch {
   "Null"=>new EsDailyCanonicalValue.Null(), "Boolean"=>new EsDailyCanonicalValue.Boolean(e.GetProperty("value").GetBoolean()), "String"=>new EsDailyCanonicalValue.String(Text()),
   "Integer"=>new EsDailyCanonicalValue.Integer(EsDailyCanonical.NormalizeInteger(Text())), "Decimal"=>new EsDailyCanonicalValue.Decimal(EsDailyCanonical.NormalizeDecimal(Text())),
   "Float32"=>new EsDailyCanonicalValue.Float32(checked((uint)Bits(8))), "Float64"=>new EsDailyCanonicalValue.Float64(Bits(16)),
   "List"=>new EsDailyCanonicalValue.List(e.GetProperty("value").EnumerateArray().Select(ReadNode).ToImmutableArray()), "Map"=>ReadMap(e.GetProperty("value")), _=>throw new JsonException("Unknown canonical tag.")};
 }
 private static EsDailyCanonicalValue.Map ReadMap(JsonElement e) {var a=e.EnumerateObject().ToArray(); if(a.Select(x=>x.Name).Distinct(StringComparer.Ordinal).Count()!=a.Length)throw new JsonException("Duplicate map key."); return new(a.Select(x=>KeyValuePair.Create(x.Name,ReadNode(x.Value))).ToImmutableArray());}
 public override void Write(Utf8JsonWriter w,EsDailyCanonicalValue v,JsonSerializerOptions o)
 {
  w.WriteStartObject();w.WriteString("type",v.GetType().Name);
  switch(v) {
   case EsDailyCanonicalValue.Null:break;
   case EsDailyCanonicalValue.Boolean b:w.WriteBoolean("value",b.Value);break;
   case EsDailyCanonicalValue.String s:w.WriteString("value",s.Value);break;
   case EsDailyCanonicalValue.Integer i:w.WriteString("value",EsDailyCanonical.NormalizeInteger(i.Value));break;
   case EsDailyCanonicalValue.Decimal d:w.WriteString("value",EsDailyCanonical.NormalizeDecimal(d.Value));break;
   case EsDailyCanonicalValue.Float32 f:w.WriteString("bitsHex",f.Bits.ToString("x8",CultureInfo.InvariantCulture));break;
   case EsDailyCanonicalValue.Float64 f:w.WriteString("bitsHex",f.Bits.ToString("x16",CultureInfo.InvariantCulture));break;
   case EsDailyCanonicalValue.List l:w.WriteStartArray("value");foreach(var i in l.Values)Write(w,i,o);w.WriteEndArray();break;
   case EsDailyCanonicalValue.Map m:if(m.Entries.Select(x=>x.Key).Distinct(StringComparer.Ordinal).Count()!=m.Entries.Length)throw new JsonException("Duplicate map key.");w.WriteStartObject("value");foreach(var i in m.Entries){w.WritePropertyName(i.Key);Write(w,i.Value,o);}w.WriteEndObject();break;
   default:throw new JsonException("Unknown node.");
  } w.WriteEndObject();
 }
}
