using System;
using System.Data.Common;
using System.IO;
using MessagePack;
using NSubstitute;
using TomasAI.IFM.Framework.Serialization;
using TomasAI.IFM.Framework.Storage.Postgres;
using Xunit;

namespace TomasAI.IFM.Framework.Storage.UnitTests.Postgres;

public sealed class PooledPostgresPayloadTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(4096)]
    public void Fragmented_reads_preserve_exact_serialized_bytes_and_nonzero_ordinal(int maximumRead)
    {
        var value = new byte[1031];
        new Random(42).NextBytes(value);
        var payload = MessagePackBinarySerializer.Shared.Serialize(value);
        Assert.Equal(value, PooledPostgresPayload.Deserialize<byte[]>(Reader(payload, maximumRead), 3));
        Assert.Equal(value, PooledPostgresPayload.Deserialize<ReadOnlyMemory<byte>>(Reader(payload, maximumRead), 3).ToArray());
    }

    [Fact]
    public void Empty_payload_preserves_default_result()
        => Assert.Null(PooledPostgresPayload.Deserialize<byte[]>(Reader([], 1), 3));

    [Fact]
    public void Truncated_payload_is_rejected_instead_of_deserializing_unread_pool_contents()
        => Assert.Throws<EndOfStreamException>(() => PooledPostgresPayload.Deserialize<byte[]>(Reader([1, 2], 1, declaredLength: 5), 3));

    [Fact]
    public void Invalid_messagepack_does_not_prevent_a_subsequent_valid_read()
    {
        Assert.Throws<MessagePackSerializationException>(() => PooledPostgresPayload.Deserialize<byte[]>(Reader([0xc1], 1), 3));
        var payload = MessagePackBinarySerializer.Shared.Serialize(new byte[] { 5, 7, 9 });
        Assert.Equal(new byte[] { 5, 7, 9 }, PooledPostgresPayload.Deserialize<byte[]>(Reader(payload, 1), 3));
    }

    static DbDataReader Reader(byte[] bytes, int maximumRead, int? declaredLength = null)
    {
        var reader = Substitute.For<DbDataReader>();
        reader.GetBytes(Arg.Any<int>(), Arg.Any<long>(), Arg.Any<byte[]?>(), Arg.Any<int>(), Arg.Any<int>())
            .Returns(call =>
            {
                Assert.Equal(3, call.ArgAt<int>(0));
                var buffer = call.ArgAt<byte[]?>(2);
                if (buffer is null) return declaredLength ?? bytes.Length;
                var offset = checked((int)call.ArgAt<long>(1));
                var length = Math.Min(Math.Min(bytes.Length - offset, maximumRead), call.ArgAt<int>(4));
                bytes.AsSpan(offset, length).CopyTo(buffer.AsSpan(call.ArgAt<int>(3), length));
                return length;
            });
        return reader;
    }
}
