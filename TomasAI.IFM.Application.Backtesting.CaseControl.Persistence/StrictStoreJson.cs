using System.Text.Json;
using System.Text.Json.Nodes;
namespace TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
internal static class StrictStoreJson
{
    internal static JsonObject Object(byte[] bytes,IEnumerable<string>? allowed=null)
    {
        using var document=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=48});Check(document.RootElement);
        if(document.RootElement.ValueKind!=JsonValueKind.Object)throw new ControlStoreException("CONTROL.STORE.JSON_OBJECT_REQUIRED");
        if(allowed is not null){var names=allowed.ToHashSet(StringComparer.Ordinal);foreach(var property in document.RootElement.EnumerateObject())if(!names.Contains(property.Name))throw new ControlStoreException("CONTROL.STORE.UNKNOWN_FIELD");}
        return JsonNode.Parse(bytes)!.AsObject();
    }
    internal static JsonObject Object(string json,IEnumerable<string>? allowed=null)=>Object(System.Text.Encoding.UTF8.GetBytes(json),allowed);
    static void Check(JsonElement element)
    {
        if(element.ValueKind==JsonValueKind.Object)
        {
            var names=new HashSet<string>(StringComparer.Ordinal);foreach(var property in element.EnumerateObject()){if(!names.Add(property.Name))throw new ControlStoreException("CONTROL.STORE.DUPLICATE_JSON_FIELD");Check(property.Value);}
        }
        else if(element.ValueKind==JsonValueKind.Array)foreach(var value in element.EnumerateArray())Check(value);
    }
}
