using System.Buffers;
using System.Security.Cryptography;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;

namespace TomasAI.IFM.Framework.Messaging.Nats.UnitTests;

public sealed class ReplayWireBufferTests
{
    [Fact]
    public void Growth_preserves_exact_published_bytes_and_hash()
    {
        using var wire = new ReplayWireBuffer();
        var first = Enumerable.Range(0, 500).Select(value => (byte)value).ToArray();
        var second = Enumerable.Range(0, 8000).Select(value => (byte)(value * 3)).ToArray();
        wire.Write(first); wire.Write(second);
        var expected = first.Concat(second).ToArray();
        Assert.Equal(expected, wire.WrittenMemory.ToArray());
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(expected)), wire.Sha256);
    }

    [Fact]
    public void Capacity_is_checked_before_growth_and_disposal_invalidates_ownership()
    {
        var wire = new ReplayWireBuffer();
        try
        {
            wire.Advance(wire.GetMemory(1024 * 1024).Length);
            Assert.Throws<InvalidDataException>(() => wire.GetMemory(1));
            Assert.Throws<ArgumentOutOfRangeException>(() => wire.Advance(1));
            Assert.Equal(1024 * 1024, wire.WrittenMemory.Length);
        }
        finally { wire.Dispose(); }
        Assert.Throws<ObjectDisposedException>(() => wire.GetMemory());
        Assert.Throws<ObjectDisposedException>(() => _ = wire.Sha256);
        wire.Dispose();
    }
}
