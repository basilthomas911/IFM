using System.Buffers;
using System.Text.Json;
using MessagePack;
using MessagePack.Formatters;
using MessagePack.Resolvers;
using TomasAI.IFM.Domain.Reference.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Framework.Serialization;
namespace Ifm.SnapshotNativeJournalOwner;
public sealed record NativeJournalInstrumentSource(string Dataset,ushort Publisher,uint Instrument);
public static partial class NativeJournalPostgresObservation
{
 public static bool IsReferenceIdentity(JsonElement row,EsDailySessionEntityId session,NativeJournalInstrumentSource source)
 {
  try{var key=row.GetProperty("identity_key").GetString();using var binding=JsonDocument.Parse(row.GetProperty("binding").GetString()!,new JsonDocumentOptions{MaxDepth=8});var b=binding.RootElement;
   return source.Publisher>0&&source.Instrument>0&&b.EnumerateObject().Count()==7&&
    key is not null&&(key=="ifm:"+session.Contract||key==$"provider:{source.Dataset}:{source.Publisher}:{source.Instrument}")&&
    b.GetProperty("ContractId").GetString()==session.Contract&&b.GetProperty("Dataset").GetString()==source.Dataset&&b.GetProperty("PublisherId").GetUInt16()==source.Publisher&&b.GetProperty("InstrumentId").GetUInt32()==source.Instrument&&b.GetProperty("Symbol").GetString()=="ES"&&b.GetProperty("SecurityType").GetString() is "Futures" or "FUT";
  }catch(Exception e)when(e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException){return false;}
 }
 public static bool IsReferenceVersion(JsonElement row,EsDailySessionEntityId session,NativeJournalInstrumentSource source)
 {
  try{
   var hex=row.GetProperty("payload").GetString();if(hex is null||!hex.StartsWith("\\x",StringComparison.Ordinal)||hex.Length is <4 or >262146||row.GetProperty("contract_id").GetString()!=session.Contract)return false;
   var bytes=Convert.FromHexString(hex[2..]);if(bytes.Length is <1 or >131072)return false;
   var security=MessagePackSecurity.UntrustedData.WithMaximumDecompressedSize(131072).WithMaximumObjectGraphDepth(64);
   var raw=MessagePackSerializer.Deserialize<ReferenceRaw>(bytes,MessagePackBinarySerializer.Options.WithSecurity(security).WithResolver(CompositeResolver.Create([new ReferenceRawFormatter()],[MessagePackBinarySerializer.Options.Resolver]))).Bytes;
   var reader=new MessagePackReader(raw);var nodes=32768;Skip(ref reader,0,ref nodes);if(!reader.End)return false;
   var value=MessagePackSerializer.Deserialize<ReferenceContractVersion>(raw,MessagePackBinarySerializer.ContentOptions.WithSecurity(security));
   if(value is not{Option:null,Convention:null,Future:{}}||value.Future.ContractId!=session.Contract||value.Future.Symbol!="ES"||value.Future.Currency!="USD"||value.Future.Multiplier!="50"||value.Future.SecurityType is not("Futures" or "FUT")||value.Future.Dataset!=source.Dataset||value.Future.PublisherId!=source.Publisher||value.Future.InstrumentId!=source.Instrument)return false;
   var prepared=PreparedReferenceVersion.Prepare(value.Future);
   return prepared.Reference.Digest==row.GetProperty("digest").GetString()&&prepared.Reference.Version==row.GetProperty("version").GetString();
  }catch(Exception e)when(e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or InvalidDataException or MessagePackSerializationException or ArgumentException){return false;}
 }
 sealed record ReferenceRaw(byte[] Bytes);
 sealed class ReferenceRawFormatter:IMessagePackFormatter<ReferenceRaw>
 {
  public void Serialize(ref MessagePackWriter writer,ReferenceRaw value,MessagePackSerializerOptions options)=>throw new NotSupportedException();
  public ReferenceRaw Deserialize(ref MessagePackReader reader,MessagePackSerializerOptions options){var raw=reader.ReadRaw();if(raw.Length>131072)throw new InvalidDataException("JOURNAL.OBSERVATION.REFERENCE_DECODED_BOUND");return new(raw.ToArray());}
 }
}

