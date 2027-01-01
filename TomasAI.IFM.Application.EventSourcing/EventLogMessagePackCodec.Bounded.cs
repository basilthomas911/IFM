using System.Buffers;
using MessagePack;
using MessagePack.Formatters;
using MessagePack.Resolvers;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventModelActor;
namespace TomasAI.IFM.Application.EventSourcing;
public sealed partial class EventLogMessagePackCodec
{
 /// <summary>Opt-in bounded decoding, with a schema-specific nonallocating inspection before typed array allocation. Legacy readers are unchanged.</summary>
 public TEvent DeserializeBounded<TEvent>(long eventVersion,byte[] payload,int maximumEncodedBytes,int maximumDecodedBytes,int maximumDepth,Action<ReadOnlyMemory<byte>> inspect)where TEvent:class,IEvent
 {
  ArgumentNullException.ThrowIfNull(inspect);if(maximumEncodedBytes<=0||maximumDecodedBytes<=0||maximumDepth<=0||payload.Length>maximumEncodedBytes)throw new InvalidDataException("Bounded event byte/depth limit.");
  var reader=new MessagePackReader(payload);if(reader.ReadArrayHeader()!=3||reader.ReadInt32()!=1)throw new InvalidDataException("Unknown binary event envelope.");var nullAggregate=reader.ReadBoolean();
  var security=MessagePackSecurity.UntrustedData.WithMaximumDecompressedSize(maximumDecodedBytes).WithMaximumObjectGraphDepth(maximumDepth);
  var rawOptions=_readOptions.WithSecurity(security).WithResolver(CompositeResolver.Create([new RawFormatter(maximumDecodedBytes)],[_readOptions.Resolver]));
  var raw=MessagePackSerializer.Deserialize<Raw>(ref reader,rawOptions);if(!reader.End)throw new InvalidDataException("Trailing binary event bytes.");inspect(raw.Bytes);
  var value=MessagePackSerializer.Deserialize<TEvent>(raw.Bytes,BaseOptions.WithSecurity(security));
  if(nullAggregate)EventInitHelper.SetProperty<string?>(value,nameof(IEvent.AggregateId),null);EventInitHelper.SetProperty(value,nameof(IEvent.EventId),eventVersion);return value;
 }
 sealed record Raw(byte[] Bytes);
 sealed class RawFormatter(int maximum):IMessagePackFormatter<Raw>
 {
  public void Serialize(ref MessagePackWriter writer,Raw value,MessagePackSerializerOptions options)=>throw new NotSupportedException("Read-only bounded event codec.");
  public Raw Deserialize(ref MessagePackReader reader,MessagePackSerializerOptions options)
  {
   var length=reader.Sequence.Slice(reader.Position).Length;if(length>maximum)throw new InvalidDataException("Decoded event byte limit.");return new(reader.ReadRaw(length).ToArray());
  }
 }
}
