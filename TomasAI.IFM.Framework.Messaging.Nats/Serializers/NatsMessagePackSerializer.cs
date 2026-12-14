using System.Buffers;
using MessagePack;
using MessagePack.Resolvers;
using NATS.Client.Core;

namespace TomasAI.IFM.Framework.Messaging.NatsJetStream.Serializers;

/// <summary>
/// Serializes a typed payload directly into NATS's pooled output writer.
/// </summary>
/// <typeparam name="T">The payload type carried on the wire.</typeparam>
public sealed class NatsMessagePackSerializer<T> : INatsSerializer<T>
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1000", Justification = "The NATS generic serializer exposes one cached instance per payload type to avoid serializer allocation per message.")]
    public static NatsMessagePackSerializer<T> Default { get; } = new();

    static MessagePackSerializerOptions Options => TomasAI.IFM.Framework.Serialization.MessagePackBinarySerializer.Options;

    NatsMessagePackSerializer()
    {
    }

    public T? Deserialize(in ReadOnlySequence<byte> buffer)
    {
        using var trace = TomasAI.IFM.Framework.Serialization.SerializationTelemetry.Source.StartActivity("serialization.nats.deserialize");
        if (buffer.IsEmpty)
            return default;
        try
        {
            var value = MessagePackSerializer.Deserialize<T>(buffer, Options);
            NatsMessagingMetrics.RecordTypedDeserialization();
            return value;
        }
        catch
        {
            NatsMessagingMetrics.RecordSerializationFailure();
            throw;
        }
    }

    public void Serialize(IBufferWriter<byte> bufferWriter, T value)
    {
        using var trace = TomasAI.IFM.Framework.Serialization.SerializationTelemetry.Source.StartActivity("serialization.nats.serialize");
        try
        {
            MessagePackSerializer.Serialize(bufferWriter, value, Options);
            NatsMessagingMetrics.RecordTypedSerialization();
        }
        catch
        {
            NatsMessagingMetrics.RecordSerializationFailure();
            throw;
        }
    }

    public INatsSerializer<T> CombineWith(INatsSerializer<T> next)
        => throw new NotSupportedException("MessagePack serializer composition is not supported.");
}
