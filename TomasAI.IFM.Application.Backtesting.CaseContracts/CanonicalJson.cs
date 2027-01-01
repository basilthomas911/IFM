using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TomasAI.IFM.Application.Backtesting.CaseContracts;

public static class CanonicalJson
{
    public static byte[] Serialize(JsonNode? node)
    {
        using var stream=new MemoryStream();using(var writer=new Utf8JsonWriter(stream))Write(writer,node);
        return stream.ToArray();
    }
    public static string Hash(JsonNode? node)=>Convert.ToHexStringLower(SHA256.HashData(Serialize(node)));
    static void Write(Utf8JsonWriter writer,JsonNode? node)
    {
        if(node is null){writer.WriteNullValue();return;}
        if(node is JsonObject obj){writer.WriteStartObject();foreach(var pair in obj.OrderBy(pair=>pair.Key,StringComparer.Ordinal)){writer.WritePropertyName(pair.Key);Write(writer,pair.Value);}writer.WriteEndObject();return;}
        if(node is JsonArray array){writer.WriteStartArray();foreach(var item in array)Write(writer,item);writer.WriteEndArray();return;}
        using var document=JsonDocument.Parse(node.ToJsonString());var value=document.RootElement;
        if(value.ValueKind==JsonValueKind.Number)
        {
            if(value.TryGetDecimal(out var exact))writer.WriteRawValue(exact.ToString("G29",CultureInfo.InvariantCulture));
            else if(value.TryGetDouble(out var number)&&double.IsFinite(number))writer.WriteRawValue(number.ToString("R",CultureInfo.InvariantCulture));
            else throw new CaseContractException("PKG.NUMBER","/","A finite canonical number is required.");
        }
        else value.WriteTo(writer);
    }
}
