using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace TomasAI.IFM.Application.Backtesting.CaseData;

/// <summary>Schema generated from the runtime contract; semantic cross-field validation remains authoritative.</summary>
public static class HarnessCaseSchema
{
    public static JsonObject Create()
    {
        var options = new JsonSerializerOptions { RespectRequiredConstructorParameters = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
            Converters = { new JsonStringEnumConverter(allowIntegerValues: false) } };
        var schema = options.GetJsonSchemaAsNode(typeof(HarnessCase)).AsObject();
        schema["$schema"] = "https://json-schema.org/draft/2020-12/schema";
        schema["$id"] = "urn:ifm:backtesting:harness-case:v1";
        schema["x-ifm-semantic-validation"] = "HarnessCaseReader.Validate";
        var properties = schema["properties"]!.AsObject();
        properties["Version"]!["const"] = 1;
        properties["Id"]!["minLength"] = 1; properties["Id"]!["maxLength"] = 128;
        properties["ReferenceManifestSha256"]!["pattern"] = "^[a-f0-9]{64}$";
        foreach (var name in new[] { "Publications", "Sources", "Components", "Roots" }) properties[name]!["maxItems"] = 512;
        properties["Components"]!["minItems"] = 1; properties["Roots"]!["minItems"] = 1;
        return schema;
    }
}
