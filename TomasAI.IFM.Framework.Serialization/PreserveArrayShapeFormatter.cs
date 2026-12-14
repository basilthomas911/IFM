using System.Buffers;
using System.Reflection;
using System.Runtime.CompilerServices;
using MessagePack;
using MessagePack.Formatters;
using MessagePack.Resolvers;

namespace TomasAI.IFM.Framework.Serialization;

/// <summary>Retains a decoded shorter numbered-array shape while appended fields remain nil.
/// New objects and non-nil appended fields always use the current complete contract.</summary>
/// <remarks>No original payload is cached and no business value is replaced. The weak association
/// records only the original field count; record copies naturally become current-version writes.</remarks>
public sealed class PreserveArrayShapeFormatter<T> : IMessagePackFormatter<T> where T : class
{
    // This resolver builds the numbered formatter directly, bypassing the type-level
    // custom-formatter attribute. Nested values still use the caller's resolver/options.
    static readonly IMessagePackFormatter<T> Inner = DynamicObjectResolver.Instance.GetFormatter<T>()
        ?? throw new InvalidOperationException($"No numbered formatter for {typeof(T)}.");
    static readonly int CurrentCount = typeof(T).GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
        .Select(member => member.GetCustomAttribute<KeyAttribute>()?.IntKey).OfType<int>().Max() + 1;
    static readonly ConditionalWeakTable<T, OriginalShape> Shapes = new();
    sealed record OriginalShape(int Count);

    public void Serialize(ref MessagePackWriter writer, T value, MessagePackSerializerOptions options)
    {
        if (value is null || !Shapes.TryGetValue(value, out var shape))
        {
            Inner.Serialize(ref writer, value!, options);
            return;
        }
        var buffer = new ArrayBufferWriter<byte>();
        var temporary = new MessagePackWriter(buffer) { CancellationToken = writer.CancellationToken, OldSpec = writer.OldSpec };
        Inner.Serialize(ref temporary, value, options);
        temporary.Flush();
        var reader = new MessagePackReader(buffer.WrittenMemory);
        var count = reader.ReadArrayHeader();
        var fields = reader;
        for (var i = 0; i < shape.Count; i++) reader.Skip();
        for (var i = shape.Count; i < count; i++)
        {
            if (!reader.TryReadNil())
            {
                writer.WriteRaw(buffer.WrittenSpan);
                return; // Never discard newly populated recovery or other appended state.
            }
        }
        writer.WriteArrayHeader(shape.Count);
        for (var i = 0; i < shape.Count; i++) writer.WriteRaw(fields.ReadRaw());
    }

    public T Deserialize(ref MessagePackReader reader, MessagePackSerializerOptions options)
    {
        var header = reader;
        var count = header.TryReadNil() ? CurrentCount : header.ReadArrayHeader();
        var value = Inner.Deserialize(ref reader, options);
        if (value is not null && count < CurrentCount) Shapes.Add(value, new(count));
        return value!;
    }
}
