using System.Text.Json;
using System.Text.Json.Nodes;
namespace TomasAI.IFM.Application.Backtesting.CaseControl.Hosting;
public static class StrictControlJson
{
    public static JsonObject Parse(ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length is <2 or >4194304)throw new JsonException("Bounded JSON object required.");
        _=new System.Text.UTF8Encoding(false,true).GetString(bytes);
        var reader=new Utf8JsonReader(bytes,new JsonReaderOptions{MaxDepth=32});var objects=new Stack<HashSet<string>>();
        while(reader.Read())
        {
            if(reader.TokenType==JsonTokenType.StartObject)objects.Push(new(StringComparer.Ordinal));
            else if(reader.TokenType==JsonTokenType.EndObject)objects.Pop();
            else if(reader.TokenType==JsonTokenType.PropertyName&&!objects.Peek().Add(reader.GetString()!))throw new JsonException("Duplicate JSON member.");
        }
        return JsonNode.Parse(bytes,documentOptions:new(){MaxDepth=32})?.AsObject()??throw new JsonException("Object required.");
    }
}
