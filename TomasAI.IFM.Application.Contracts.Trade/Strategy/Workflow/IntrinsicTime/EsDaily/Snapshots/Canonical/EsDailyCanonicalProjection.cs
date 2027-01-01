using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public static partial class EsDailyCanonical
{
 public static EsDailyCanonicalValue ParseTaggedJson(ReadOnlyMemory<byte> json,EsDailyCanonicalLimits limits)
 {
  Runtime.EsDailyRuntimeHotPathScope.RequireBoundary("Canonical.ParseTaggedJson");
  ArgumentNullException.ThrowIfNull(limits);
  if(json.Length>limits.MaxBytes)throw new InvalidDataException("JSON transport byte limit exceeded.");
  if(limits.MaxDepth<1||limits.MaxBytes<1||limits.MaxCollectionCount<0)throw new ArgumentOutOfRangeException(nameof(limits));
  _=new System.Text.UTF8Encoding(false,true).GetCharCount(json.Span);
  using var d=JsonDocument.Parse(json,new JsonDocumentOptions{MaxDepth=limits.MaxDepth});
  var result=EsDailyCanonicalJsonConverter.ReadNode(d.RootElement); _=Encode(result,limits); return result;
 }
 /// <summary>Project lossless schema JSON. Only the outer snapshotHash is optionally excluded.</summary>
 public static EsDailyCanonicalValue SnapshotValue(EsDailyStrategySnapshot snapshot){Runtime.EsDailyRuntimeHotPathScope.RequireBoundary("Canonical.SnapshotValue");return FromJson(JsonSerializer.SerializeToElement(snapshot,EsDailySnapshotJson.CreateOptions()),true);}
 public static EsDailyCanonicalValue SnapshotValueFromJson(JsonElement json){Runtime.EsDailyRuntimeHotPathScope.RequireBoundary("Canonical.SnapshotValueFromJson");return SnapshotValue(JsonSerializer.Deserialize<EsDailyStrategySnapshot>(json,EsDailySnapshotJson.CreateOptions())??throw new JsonException("Null snapshot."));}
 public static EsDailyCanonicalValue FromJson(JsonElement element,bool excludeOuterHash=false){Runtime.EsDailyRuntimeHotPathScope.RequireBoundary("Canonical.FromJson");return Project(element,excludeOuterHash);}
 private static EsDailyCanonicalValue Project(JsonElement e,bool excludeHash)
 {
  switch(e.ValueKind) {
   case JsonValueKind.Null:return new EsDailyCanonicalValue.Null();
   case JsonValueKind.True:return new EsDailyCanonicalValue.Boolean(true);
   case JsonValueKind.False:return new EsDailyCanonicalValue.Boolean(false);
   case JsonValueKind.String:return new EsDailyCanonicalValue.String(e.GetString()!);
   case JsonValueKind.Number:return new EsDailyCanonicalValue.Integer(NormalizeInteger(e.GetRawText()));
   case JsonValueKind.Array:return new EsDailyCanonicalValue.List(e.EnumerateArray().Select(x=>Project(x,false)).ToImmutableArray());
   case JsonValueKind.Object:
    var properties=e.EnumerateObject().ToArray();
    if(properties.Select(p=>p.Name).Distinct(StringComparer.Ordinal).Count()!=properties.Length)throw new JsonException("Duplicate payload property.");
    if(e.TryGetProperty("type",out var t)&&t.ValueKind==JsonValueKind.String&&t.GetString() is "Null" or "Boolean" or "String" or "Integer" or "Decimal" or "Float32" or "Float64" or "List" or "Map")return EsDailyCanonicalJsonConverter.ReadNode(e);
    var nt=e.TryGetProperty("numericType",out var n)?n.GetString():null;
    EsDailyCanonicalValue Value(JsonProperty p) {
     if(p.Name=="exactText"&&p.Value.ValueKind==JsonValueKind.String&&nt is "Int64" or "Decimal")return nt=="Int64"?new EsDailyCanonicalValue.Integer(NormalizeInteger(p.Value.GetString()!)):new EsDailyCanonicalValue.Decimal(NormalizeDecimal(p.Value.GetString()!));
     if(p.Name=="bitsHex"&&p.Value.ValueKind==JsonValueKind.String&&nt is "Float32" or "Float64") {
      var s=p.Value.GetString()!;if(s.Length!=(nt=="Float32"?8:16)||s.Any(c=>!(c is >= '0' and <= '9' or >= 'a' and <= 'f')))throw new JsonException("Invalid original float bits.");
      var bits=ulong.Parse(s,NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture);return nt=="Float32"?new EsDailyCanonicalValue.Float32(checked((uint)bits)):new EsDailyCanonicalValue.Float64(bits);
     }
     return Project(p.Value,false);
    }
    return new EsDailyCanonicalValue.Map(properties.Where(p=>!excludeHash||p.Name!="snapshotHash").Select(p=>KeyValuePair.Create(p.Name,Value(p))).ToImmutableArray());
   default:throw new JsonException("Unsupported JSON structure.");
  }
 }
}


