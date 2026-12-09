using System.Buffers.Binary;
using System.Runtime.InteropServices;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;

namespace TomasAI.IFM.Application.MarketData.Rust.Replay;

/// <summary>Version-one little-endian integer-only process transfer. It carries
/// the same exact source/publication slots as the native ABI, never pointers.</summary>
public static class ReplayProcessWire
{
    /// <summary>Prepares a copied source for this exact epoch.</summary>
    public static byte[] EncodeFrame(ReplayMarketFrame frame, Guid generation)
    {
        RequireLayout(); Span<byte> id = stackalloc byte[16]; generation.TryWriteBytes(id);
        frame.Size = 136; frame.GenerationLow = BinaryPrimitives.ReadUInt64LittleEndian(id);
        frame.GenerationHigh = BinaryPrimitives.ReadUInt64LittleEndian(id[8..]);
        var bytes = new byte[136]; MemoryMarshal.Write(bytes, in frame); return bytes;
    }
    /// <summary>Reads only complete original, unadmitted source frames.</summary>
    public static ReplayMarketFrame[] DecodeArchive(byte[] bytes)
    {
        RequireLayout();
        if (bytes.Length % 136 != 0 || bytes.Length > 512 * 136) throw new InvalidDataException("REPLAY.PROCESS.SOURCE_BATCH_INVALID");
        var rows = MemoryMarshal.Cast<byte, ReplayMarketFrame>(bytes).ToArray();
        if (rows.Any(row => row.Size != 136 || row.GenerationLow != 0 || row.GenerationHigh != 0 || row.Sequence != 0
            || row.Warmup != 0 || row.Reserved != 0 || row.Presence is < 1 or > 3)) throw new InvalidDataException("REPLAY.PROCESS.SOURCE_FRAME_INVALID");
        return rows;
    }
    /// <summary>Verifies generation, sequence and every populated publication.</summary>
    public static ReplayPublications DecodePublications(byte[] bytes, ulong sequence, Guid generation)
    {
        RequireLayout();
        if (bytes.Length != 1336) throw new InvalidDataException("REPLAY.PROCESS.PUBLICATION_BYTES_INVALID");
        var size = BinaryPrimitives.ReadUInt32LittleEndian(bytes); var count = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4));
        var actual = BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(8)); var committed = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(16));
        if (size != 1336 || count > 2 || actual != sequence || committed > 1 || (committed == 1 && count != 0)
            || BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(20)) != 0) throw new InvalidDataException("REPLAY.PROCESS.PUBLICATION_FRAME_INVALID");
        var first = MemoryMarshal.Read<LivePublication>(bytes.AsSpan(24)); var second = MemoryMarshal.Read<LivePublication>(bytes.AsSpan(680));
        Span<byte> id = stackalloc byte[16]; generation.TryWriteBytes(id);
        var low = BinaryPrimitives.ReadUInt64LittleEndian(id); var high = BinaryPrimitives.ReadUInt64LittleEndian(id[8..]);
        Validate(first, count > 0, low, high); Validate(second, count > 1, low, high);
        return new(count, committed == 1, first, second);
    }
    static void Validate(LivePublication value, bool present, ulong low, ulong high)
    {
        if (present && (value.Size != 656 || value.Source.Size != 128 || value.Reserved != 0
            || value.Source.GenerationLow != low || value.Source.GenerationHigh != high || value.Source.Kind is < 1 or > 2))
            throw new InvalidDataException("REPLAY.PROCESS.PUBLICATION_GENERATION_INVALID");
    }
    static void RequireLayout()
    { if (!BitConverter.IsLittleEndian || Marshal.SizeOf<ReplayMarketFrame>() != 136 || Marshal.SizeOf<LivePublication>() != 656) throw new PlatformNotSupportedException("REPLAY.PROCESS.LAYOUT_UNSUPPORTED"); }
}
