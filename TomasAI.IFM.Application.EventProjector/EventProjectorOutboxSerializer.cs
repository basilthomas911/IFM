using MessagePack;
using MessagePack.Resolvers;
using System.Security.Cryptography;
using System.Text;
using System.Reflection;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.EventProjector;

static class EventProjectorOutboxSerializer
{
    // Copy fields without invoking deserialization constructors, some of which
    // normalize historical null metadata. Only the copied identity and its
    // object-owned provenance association are changed; payload references are read-only.
    static readonly Func<object, object> Copy = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)!
        .CreateDelegate<Func<object, object>>();
    static readonly MessagePackSerializerOptions Options = MessagePackSerializerOptions.Standard
        .WithResolver(ContractlessStandardResolver.Instance)
        .WithCompression(MessagePackCompression.Lz4BlockArray);

    public static EventProjectorOutboxMessage Serialize(
        IEvent domainEvent,
        EventProjectorEffectIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        ArgumentNullException.ThrowIfNull(identity);
        var eventType = domainEvent.GetType();
        // A processing publication may be the very same object whose original
        // bytes are already committed. Outbox identity must never rewrite that
        // domain fact or change the next target/retry's source proof.
        var publication = (IEvent)Copy(domainEvent);
        // Preserve the legacy deterministic identity only for a source which
        // never supplied one, and only on the isolated outbound object.
        if (publication.Id == Guid.Empty)
            EventInitHelper.SetProperty(publication, nameof(IEvent.Id), CreateDeterministicEventId(identity.MessageId));
        MessageOrigins.DerivePublication(domainEvent, publication, "Projector.Outbox.Publication.v1", identity.MessageId);
        return new EventProjectorOutboxMessage(
            identity,
            EventWriteIdentityRegistry.Default.GetIdentity(eventType).EventTypeName,
            MessagePackSerializer.Serialize(eventType, publication, Options),
            MessageOrigins.Get(publication));
    }

    public static IEvent Deserialize(string eventTypeName, byte[] payload)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventTypeName);
        ArgumentNullException.ThrowIfNull(payload);
        Type eventType;
        try { eventType = EventTypeRegistry.Default.ResolveRequired(eventTypeName); }
        catch (InvalidDataException error) { throw new InvalidOperationException($"Outbox event type '{eventTypeName}' does not implement {nameof(IEvent)}.", error); }
        if (!typeof(IEvent).IsAssignableFrom(eventType))
            throw new InvalidOperationException($"Outbox event type '{eventType.FullName}' does not implement {nameof(IEvent)}.");
        return (IEvent)(MessagePackSerializer.Deserialize(eventType, payload, Options)
            ?? throw new InvalidOperationException($"Outbox payload for '{eventType.FullName}' deserialized to null."));
    }

    static Guid CreateDeterministicEventId(string messageId)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes(messageId), hash);
        return new Guid(hash[..16]);
    }

    internal static string ReplayPayloadHash(string eventType, byte[] payload)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes(eventType + "\0")); hash.AppendData(payload);
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}
