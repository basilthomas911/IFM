using System.Buffers;
namespace Ifm.SnapshotFinancialNativePublication;
internal sealed class NativeJournalBoundedBuffer(int maximum):IBufferWriter<byte>
{
 byte[] buffer=new byte[Math.Min(maximum,1024)];int used;
 public ReadOnlySpan<byte> Written=>buffer.AsSpan(0,used);
 public void Advance(int count){if(count<0||count>buffer.Length-used)throw new InvalidDataException("NATIVE.JOURNAL.MATERIAL_ENCODER_BOUND");used+=count;}
 public Memory<byte> GetMemory(int sizeHint=0){Ensure(sizeHint);return buffer.AsMemory(used);}
 public Span<byte> GetSpan(int sizeHint=0){Ensure(sizeHint);return buffer.AsSpan(used);}
 void Ensure(int hint){if(hint<0)throw new ArgumentOutOfRangeException(nameof(hint));hint=Math.Max(hint,1);if(hint>maximum-used)throw new InvalidDataException("NATIVE.JOURNAL.MATERIAL_ENCODED_BOUND");if(buffer.Length-used<hint)Array.Resize(ref buffer,Math.Min(maximum,Math.Max(checked(used+hint),checked(buffer.Length*2))));}
}
