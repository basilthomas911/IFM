using System.Buffers;
using System.Security.Cryptography;

namespace TomasAI.IFM.Framework.Messaging.NatsJetStream;

/// <summary>Owns the single immutable serialization used for causal hashing and
/// publication. Bounded before allocation; retained until the transport finishes.</summary>
internal sealed class ReplayWireBuffer : IBufferWriter<byte>, IDisposable
{
    const int MaximumBytes = 1024 * 1024;
    byte[]? buffer = ArrayPool<byte>.Shared.Rent(512);
    int written;
    internal ReadOnlyMemory<byte> WrittenMemory => (buffer ?? throw new ObjectDisposedException(nameof(ReplayWireBuffer))).AsMemory(0, written);
    internal string Sha256 => Convert.ToHexStringLower(SHA256.HashData(WrittenMemory.Span));
    public void Advance(int count)
    {
        ObjectDisposedException.ThrowIf(buffer is null, this);
        if (count < 0 || count > Math.Min(buffer!.Length, MaximumBytes) - written) throw new ArgumentOutOfRangeException(nameof(count));
        written += count;
    }
    public Memory<byte> GetMemory(int sizeHint = 0) { Ensure(sizeHint); return buffer!.AsMemory(written, Math.Min(buffer.Length, MaximumBytes) - written); }
    public Span<byte> GetSpan(int sizeHint = 0) { Ensure(sizeHint); return buffer!.AsSpan(written, Math.Min(buffer.Length, MaximumBytes) - written); }
    void Ensure(int hint)
    {
        ObjectDisposedException.ThrowIf(buffer is null, this);
        if (hint < 0) throw new ArgumentOutOfRangeException(nameof(hint));
        hint = Math.Max(hint, 1);
        if (hint > MaximumBytes - written) throw new InvalidDataException("REPLAY.WIRE_PAYLOAD_LIMIT_EXCEEDED");
        if (buffer!.Length - written >= hint) return;
        var replacement = ArrayPool<byte>.Shared.Rent(Math.Min(MaximumBytes, Math.Max(written + hint, buffer.Length * 2)));
        buffer.AsSpan(0, written).CopyTo(replacement);
        ArrayPool<byte>.Shared.Return(buffer, clearArray: true); buffer = replacement;
    }
    public void Dispose()
    {
        var released = Interlocked.Exchange(ref buffer, null);
        if (released is not null) ArrayPool<byte>.Shared.Return(released, clearArray: true);
    }
}
