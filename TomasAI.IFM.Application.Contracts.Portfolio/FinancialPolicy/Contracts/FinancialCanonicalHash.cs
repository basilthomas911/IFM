using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;

namespace TomasAI.IFM.Domain.Portfolio.Shared.Financial;

/// <summary>Semantic hashing is independent of MessagePack transport encoding and current process culture.</summary>
public static class FinancialCanonicalHash
{
    /// <summary>One canonical requirement-vector identity shared by Risk, financial admission and clients.</summary>
    public static string Requirements(CapacityRequirements value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var ordered = value with
        {
            ContentHash = string.Empty,
            Exposures = value.Exposures.OrderBy(x => x.ScopeKind).ThenBy(x => x.ScopeKey, StringComparer.Ordinal)
                .ThenBy(x => x.Measure).ThenBy(x => x.Unit).ToArray()
        };
        // The vector contains only strings, integers, enums and decimals. Emit canonical bytes directly
        // without materializing a JSON DOM and sorting every exposure's property names on each submission.
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(ordered, VectorOptions)));
    }

    static readonly JsonSerializerOptions VectorOptions = CreateVectorOptions();

    static JsonSerializerOptions CreateVectorOptions()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(info =>
        {
            if (info.Type != typeof(CapacityRequirements) && info.Type != typeof(CapacityExposure)) return;
            var order = 0;
            foreach (var property in info.Properties.OrderBy(p => p.Name, StringComparer.Ordinal))
                property.Order = order++;
        });
        return new() { TypeInfoResolver = resolver, Converters = { new CanonicalDecimalWriter() } };
    }

    sealed class CanonicalDecimalWriter : JsonConverter<decimal>
    {
        public override decimal Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => reader.GetDecimal();

        public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options)
        {
            Span<byte> bytes = stackalloc byte[48];
            if (!value.TryFormat(bytes, out var written, "G29", CultureInfo.InvariantCulture))
                throw new JsonException("Failed to format capacity amount.");
            writer.WriteRawValue(bytes[..written], skipInputValidation: true);
        }
    }

    static readonly JsonSerializerOptions Options = CreateOptions();
    static JsonSerializerOptions CreateOptions()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(info =>
        {
            if (info.Type != typeof(PortfolioOrderCandidate) && info.Type != typeof(PortfolioExecutionOrderInstruction)) return;
            // Absent execution settings in historical requests mean Day/Normal. Preserve their
            // semantic hash while including every nondefault choice in the approved identity.
            foreach (var property in info.Properties)
            {
                if (string.Equals(property.Name,nameof(PortfolioOrderCandidate.TimeInForce),StringComparison.Ordinal))
                    property.ShouldSerialize = (_, value) => value is string text && !string.Equals(text,"Day",StringComparison.Ordinal);
                if (string.Equals(property.Name,nameof(PortfolioOrderCandidate.AlgorithmPace),StringComparison.Ordinal))
                    property.ShouldSerialize = (_, value) => value is string text && !string.Equals(text,"Normal",StringComparison.Ordinal);
            }
        });
        return new() { TypeInfoResolver = resolver, Converters = { new CanonicalUtcDateTimeConverter() } };
    }
    public static string Request<T>(IFinancialRequest<T> request) 
    {
        ArgumentNullException.ThrowIfNull(request);
        return Compute(new
    {
        request.PortfolioId,
        request.OperationId,
        request.ExpectedFinancialRevision,
        request.RequestedAtUtc,
        request.ExpiresAtUtc,
        request.Body,
        Principal = request.Access.Principal
    });
    }

    public static string Compute<T>(T value)
    {
        var element = JsonSerializer.SerializeToElement(value, Options);
        var text = new StringBuilder(); WriteCanonicalJson(element, text);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    // MessagePack timestamps deserialize as UTC, including optional/default DateTime values.
    // Semantic identity must not depend on the DateTime.Kind of an otherwise identical instant.
    sealed class CanonicalUtcDateTimeConverter : JsonConverter<DateTime>
    {
        public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.GetDateTime();
        public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
            => writer.WriteStringValue(value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc));
    }

    static void WriteCanonicalJson(JsonElement value, StringBuilder output)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                output.Append('{'); var first = true;
                foreach (var property in value.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    if (!first)
                    {
                        output.Append(',');
                    }
                    first = false;
                    output.Append(JsonSerializer.Serialize(property.Name)).Append(':'); WriteCanonicalJson(property.Value, output);
                }
                output.Append('}'); break;
            case JsonValueKind.Array:
                output.Append('['); var initial = true;
                foreach (var item in value.EnumerateArray())
                {
                    if (!initial)
                    {
                        output.Append(',');
                    }
                    initial = false;
                    WriteCanonicalJson(item, output);
                }
                output.Append(']'); break;
            case JsonValueKind.Number:
                output.Append(value.GetDecimal().ToString("G29", CultureInfo.InvariantCulture)); break;
            default: output.Append(value.GetRawText()); break;
        }
    }
}
