using System.Buffers;
using System.Diagnostics;
using NATS.Client.Core;
using TomasAI.IFM.Framework.Messaging.Nats;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Serializers;
using TomasAI.IFM.Shared.EventModelActor;
using static TomasAI.IFM.Framework.Messaging.NatsJetStream.UnitTests.NatsOwnedQueryMessageTests;

namespace TomasAI.IFM.Framework.Messaging.Nats.UnitTests;

public sealed class MessageOriginHeadersTests
{
    [Fact]
    public void Replay_frame_uses_explicit_V3_without_changing_payload_or_ordinary_V2()
    {
        var ordinary = Origin();
        var origin = new MessageOrigin(ordinary.OriginatedAtUtc, ordinary.ClockDomainId, ordinary.RunId,
            ordinary.Generation, ordinary.CausationId, Guid.NewGuid(), Guid.NewGuid());
        var query = Query(); var before = Serialize(query);
        MessageOrigins.Restore(query, origin);
        var headers = MessageOriginHeaders.Add(null, origin)!;
        Assert.True(headers.ContainsKey(MessageOriginHeaders.ReplayHeader));
        Assert.False(headers.ContainsKey(MessageOriginHeaders.BinaryHeader));
        Assert.Equal(origin, MessageOriginHeaders.Read(headers)); Assert.Equal(before, Serialize(query));
        MessageOriginHeaders.Add(headers, ordinary);
        Assert.False(headers.ContainsKey(MessageOriginHeaders.ReplayHeader));
        Assert.Equal(ordinary, MessageOriginHeaders.Read(headers));
    }

    [Fact]
    public void Replay_header_rejects_conflicting_or_mislabeled_metadata_versions()
    {
        var ordinary = Origin();
        var origin = new MessageOrigin(ordinary.OriginatedAtUtc, ordinary.ClockDomainId, ordinary.RunId,
            ordinary.Generation, ordinary.CausationId, Guid.NewGuid(), Guid.NewGuid());
        var mixed = MessageOriginHeaders.Add(null, origin)!;
        mixed[MessageOriginHeaders.BinaryHeader] = MessageOriginBinary.Serialize(ordinary);
        Assert.Throws<InvalidDataException>(() => MessageOriginHeaders.Read(mixed));
        var wrongVersion = new NatsHeaders { [MessageOriginHeaders.BinaryHeader] = MessageOriginBinary.Serialize(origin) };
        Assert.Throws<InvalidDataException>(() => MessageOriginHeaders.Read(wrongVersion));
        wrongVersion = new NatsHeaders { [MessageOriginHeaders.ReplayHeader] = MessageOriginBinary.Serialize(ordinary) };
        Assert.Throws<InvalidDataException>(() => MessageOriginHeaders.Read(wrongVersion));
    }

    [Fact]
    public void V2_preserves_legacy_reading_and_rejects_conflicts_or_corruption()
    {
        var origin = Origin();
        var legacy = new NatsHeaders { [MessageOriginHeaders.Header] = MessageOriginJson.Serialize(origin)! };
        Assert.Equal(origin, MessageOriginHeaders.Read(legacy));
        var binary = MessageOriginHeaders.Add(null, origin)!;
        Assert.True(binary.ContainsKey(MessageOriginHeaders.BinaryHeader));
        Assert.False(binary.ContainsKey(MessageOriginHeaders.Header));
        binary[MessageOriginHeaders.Header] = MessageOriginJson.Serialize(origin)!;
        Assert.Equal(origin, MessageOriginHeaders.Read(binary));
        binary[MessageOriginHeaders.Header] = MessageOriginJson.Serialize(new MessageOrigin(origin.OriginatedAtUtc.AddDays(1), "other"))!;
        Assert.Throws<InvalidDataException>(() => MessageOriginHeaders.Read(binary));
        Assert.Throws<InvalidDataException>(() => MessageOriginBinary.Deserialize("bad"));
    }
    [Fact]
    public void MetadataRoundTripsWithoutActivityOrBodyChanges()
    {
        var origin = Origin();
        Assert.Null(Activity.Current);
        var query = Query();
        var before = Serialize(query);
        MessageOrigins.Restore(query, origin);
        var headers = MessageOriginHeaders.Add(null, origin);
        Assert.Equal(origin, MessageOriginHeaders.Read(headers));
        Assert.Equal(before, Serialize(query));
        Assert.Null(MessageOriginHeaders.Read(null));
        Assert.Null(MessageOriginHeaders.Add(null, null));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("not-json")]
    public void MalformedOriginFailsExplicitly(string value)
    {
        var headers = new NatsHeaders { [MessageOriginHeaders.Header] = value };
        Assert.Throws<InvalidDataException>(() => MessageOriginHeaders.Read(headers));
    }

    [Fact]
    public void PooledQueryRetainsOriginAfterPayloadRelease()
    {
        var query = Query();
        var bytes = Serialize(query);
        var owner = NatsMemoryOwner<byte>.Allocate(bytes.Length);
        bytes.CopyTo(owner.Span);
        var origin = Origin();
        var source = new NatsMsg<NatsMemoryOwner<byte>>(query.Subject.ToString(), null,
            default, MessageOriginHeaders.Add(null, origin), owner, default!, default);
        using var message = new NatsOwnedQueryMessage(source, query.Subject);
        var decoded = message.AsQuery<TestQuery, TestQueryResult>();
        message.ReleasePayload();
        Assert.Equal(origin, message.Origin);
        Assert.Equal(origin, MessageOrigins.Get(decoded!));
        Assert.Equal(origin, new ActorMessageInfo(message, decoded!).Origin);
    }

    static MessageOrigin Origin() => new(new DateTimeOffset(2026, 11, 9, 12, 0, 0, TimeSpan.Zero),
        "test-business", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

    static TestQuery Query() => new()
    {
        Subject = new ActorSubject(ActorType.Query, "TestQuery", "Get", "42"),
        Value = 42
    };

    static byte[] Serialize(TestQuery query)
    {
        var writer = new ArrayBufferWriter<byte>();
        NatsMessagePackSerializer<TestQuery>.Default.Serialize(writer, query);
        return writer.WrittenSpan.ToArray();
    }
}
