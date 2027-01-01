using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TomasAI.IFM.Application.Backtesting.CaseData;

/// <summary>Preserves strict nested case validation when embedded in an older worker envelope.</summary>
public sealed class HarnessCaseConverter : JsonConverter<HarnessCase>
{
    public override HarnessCase Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var json = JsonDocument.ParseValue(ref reader);
        return HarnessCaseReader.Read(Encoding.UTF8.GetBytes(json.RootElement.GetRawText()));
    }

    public override void Write(Utf8JsonWriter writer, HarnessCase value, JsonSerializerOptions options)
    {
        using var json = JsonDocument.Parse(HarnessCaseReader.Write(value));
        json.WriteTo(writer);
    }
}
