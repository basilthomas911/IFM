using System.Buffers;
using MessagePack;
using MessagePack.Formatters;

namespace TomasAI.IFM.Framework.Serialization;

/// <summary>Appends nullable extensions without changing legacy numbered-array bytes or hashes.</summary>
public sealed class NullableTailArrayFormatter<T>(int legacyCount) : IMessagePackFormatter<T> where T : class
{
    readonly PreserveArrayShapeFormatter<T> inner = new();

    public void Serialize(ref MessagePackWriter writer, T value, MessagePackSerializerOptions options)
    {
        if (value is null) { writer.WriteNil(); return; }
        var buffer = new ArrayBufferWriter<byte>();
        var temporary = new MessagePackWriter(buffer) { CancellationToken = writer.CancellationToken, OldSpec = writer.OldSpec };
        inner.Serialize(ref temporary, value, options);
        temporary.Flush();
        var reader = new MessagePackReader(buffer.WrittenMemory);
        var count = reader.ReadArrayHeader();
        var fields = reader;
        var retained = Math.Min(count, legacyCount);
        for (var i = 0; i < count; i++)
        {
            var nil = reader.TryReadNil();
            if (!nil) reader.Skip();
            if (i >= legacyCount && !nil) retained = i + 1;
        }
        writer.WriteArrayHeader(retained);
        for (var i = 0; i < retained; i++) writer.WriteRaw(fields.ReadRaw());
    }

    public T Deserialize(ref MessagePackReader reader, MessagePackSerializerOptions options)
        => inner.Deserialize(ref reader, options);
}
