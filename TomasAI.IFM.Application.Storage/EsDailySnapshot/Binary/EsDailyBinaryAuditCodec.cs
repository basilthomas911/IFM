using System.Buffers;
using System.Collections.Immutable;
using MessagePack;
using MessagePack.Formatters;
using MessagePack.Resolvers;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Storage.EsDailySnapshot.Binary;
public static class EsDailyBinaryAuditCodec
{
 public const string Version="EsDaily.BinaryAudit.MessagePack.v1";
 public const int MaximumPayloadBytes=2097152;
 static readonly MessagePackSerializerOptions Options=MessagePackSerializerOptions.Standard.WithResolver(CompositeResolver.Create([new CanonicalFormatter()], [ContractlessStandardResolver.Instance])).WithSecurity(MessagePackSecurity.UntrustedData);
 public static (int Offset,int Length) EncodeInto<T>(EsDailyBinaryAuditBuffer buffer,T value){var start=buffer.WrittenCount;MessagePackSerializer.Serialize(buffer,value,Options);var count=buffer.WrittenCount-start;if(count>MaximumPayloadBytes)throw new InvalidDataException("Binary audit payload limit exceeded.");return(start,count);}
 public static byte[] Encode<T>(T value){var bytes=MessagePackSerializer.Serialize(value,Options);if(bytes.Length>MaximumPayloadBytes)throw new InvalidDataException("Binary audit payload limit exceeded.");return bytes;}
 public static T Decode<T>(ReadOnlyMemory<byte> bytes){if(bytes.IsEmpty||bytes.Length>MaximumPayloadBytes)throw new InvalidDataException("Binary audit payload limit exceeded.");return MessagePackSerializer.Deserialize<T>(bytes,Options);}
 internal sealed class CanonicalFormatter:IMessagePackFormatter<EsDailyCanonicalValue?>
 {
  public void Serialize(ref MessagePackWriter w,EsDailyCanonicalValue? v,MessagePackSerializerOptions options){if(v is null){w.WriteNil();return;}Write(ref w,v,0);}
  static void Write(ref MessagePackWriter w,EsDailyCanonicalValue v,int depth)
  {if(depth>128)throw new InvalidDataException("Binary audit depth limit.");w.WriteArrayHeader(2);switch(v){
   case EsDailyCanonicalValue.Null:w.Write(0);w.WriteNil();break;
   case EsDailyCanonicalValue.Boolean b:w.Write(1);w.Write(b.Value);break;
   case EsDailyCanonicalValue.String s:w.Write(2);w.Write(s.Value);break;
   case EsDailyCanonicalValue.Integer i:w.Write(3);w.Write(i.Value);break;
   case EsDailyCanonicalValue.Decimal d:w.Write(4);w.Write(d.Value);break;
   case EsDailyCanonicalValue.Float64 d:w.Write(5);w.Write(d.Bits);break;
   case EsDailyCanonicalValue.Float32 f:w.Write(6);w.Write(f.Bits);break;
   case EsDailyCanonicalValue.List l:w.Write(7);w.WriteArrayHeader(l.Values.Length);foreach(var x in l.Values)Write(ref w,x,depth+1);break;
   case EsDailyCanonicalValue.Map m:w.Write(8);w.WriteArrayHeader(m.Entries.Length);foreach(var x in m.Entries){w.WriteArrayHeader(2);w.Write(x.Key);Write(ref w,x.Value,depth+1);}break;
   default:throw new InvalidDataException("Unknown typed canonical fact.");
  }}
  public EsDailyCanonicalValue? Deserialize(ref MessagePackReader r,MessagePackSerializerOptions options)=>r.TryReadNil()?null:Read(ref r,0);
  static EsDailyCanonicalValue Read(ref MessagePackReader r,int depth)
  {if(depth>128||r.ReadArrayHeader()!=2)throw new InvalidDataException("Binary audit canonical envelope invalid.");var type=r.ReadInt32();switch(type){
   case 0:r.ReadNil();return new EsDailyCanonicalValue.Null();case 1:return new EsDailyCanonicalValue.Boolean(r.ReadBoolean());case 2:return new EsDailyCanonicalValue.String(r.ReadString()!);case 3:return new EsDailyCanonicalValue.Integer(r.ReadString()!);case 4:return new EsDailyCanonicalValue.Decimal(r.ReadString()!);case 5:return new EsDailyCanonicalValue.Float64(r.ReadUInt64());case 6:return new EsDailyCanonicalValue.Float32(r.ReadUInt32());
   case 7:var n=r.ReadArrayHeader();if(n>100000)throw new InvalidDataException("Binary audit list limit.");var values=ImmutableArray.CreateBuilder<EsDailyCanonicalValue>(n);for(var i=0;i<n;i++)values.Add(Read(ref r,depth+1));return new EsDailyCanonicalValue.List(values.MoveToImmutable());
   case 8:var count=r.ReadArrayHeader();if(count>100000)throw new InvalidDataException("Binary audit map limit.");var entries=ImmutableArray.CreateBuilder<KeyValuePair<string,EsDailyCanonicalValue>>(count);for(var i=0;i<count;i++){if(r.ReadArrayHeader()!=2)throw new InvalidDataException();var key=r.ReadString()!;entries.Add(new(key,Read(ref r,depth+1)));}return new EsDailyCanonicalValue.Map(entries.MoveToImmutable());
   default:throw new InvalidDataException("Unsupported binary canonical type.");
  }}
 }
}

public sealed class EsDailyBinaryAuditBuffer:IBufferWriter<byte>,IDisposable
{
 readonly byte[] data;readonly int maximum;bool disposed;public int WrittenCount{get;private set;}public EsDailyBinaryAuditBuffer(int maximumBytes=33554432){if(maximumBytes<1024||maximumBytes>33554432)throw new ArgumentOutOfRangeException(nameof(maximumBytes));maximum=maximumBytes;data=ArrayPool<byte>.Shared.Rent(maximumBytes);}
 public ReadOnlyMemory<byte> Slice((int Offset,int Length) range)=>data.AsMemory(range.Offset,range.Length);
 public void Advance(int count){if(count<0||count>maximum-WrittenCount)throw new InvalidDataException("Binary audit batch byte limit.");WrittenCount+=count;}
 public Memory<byte> GetMemory(int sizeHint=0){if(sizeHint<0||Math.Max(1,sizeHint)>maximum-WrittenCount)throw new InvalidDataException("Binary audit batch byte limit.");return data.AsMemory(WrittenCount,maximum-WrittenCount);}
 public Span<byte> GetSpan(int sizeHint=0)=>GetMemory(sizeHint).Span;
 public void Dispose(){if(!disposed){disposed=true;ArrayPool<byte>.Shared.Return(data);}}
}
