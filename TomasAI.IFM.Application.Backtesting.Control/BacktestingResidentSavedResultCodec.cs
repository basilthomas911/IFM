using MessagePack;
using MessagePack.Formatters;
using MessagePack.Resolvers;
using System.Buffers;
using System.Text.Json;
namespace TomasAI.IFM.Application.Backtesting.Control;
/// <summary>Small cold run metadata only; no workflow graph or market-history serializer is reachable.</summary>
public static class BacktestingResidentSavedResultCodec
{
 public const int MaximumBytes=1_048_576;
 static readonly MessagePackSerializerOptions Options=MessagePackSerializerOptions.Standard.WithResolver(CompositeResolver.Create(new IMessagePackFormatter[]{new SummaryFormatter(),new DateFormatter()},new IFormatterResolver[]{ContractlessStandardResolver.Instance})).WithSecurity(MessagePackSecurity.UntrustedData);
 public static byte[] Encode(BacktestingResidentSavedResult result){Validate(result);var bytes=MessagePackSerializer.Serialize(result,Options);if(bytes.Length>MaximumBytes)throw new InvalidDataException("BACKTEST.RESIDENT.RESULT_METADATA_LIMIT");return bytes;}
 public static BacktestingResidentSavedResult Decode(byte[] bytes){if(bytes.Length is<1 or>MaximumBytes)throw new InvalidDataException("BACKTEST.RESIDENT.RESULT_METADATA_LIMIT");var result=MessagePackSerializer.Deserialize<BacktestingResidentSavedResult>(bytes,Options)??throw new InvalidDataException("BACKTEST.RESIDENT.RESULT_METADATA_UNREADABLE");Validate(result);return result;}
 static void Validate(BacktestingResidentSavedResult r)
 {
  if(r.Run is null||!r.Run.IsTerminal||r.Run.RunId==Guid.Empty||r.Run.Generation<1||r.SourceEpoch==Guid.Empty||r.PreparedSessionId==Guid.Empty||r.ConfigurationRevision<1||r.Strategies.IsDefaultOrEmpty||r.Strategies.Length>4||r.DurableReferences is null||r.DurableReferences.SourceEpoch!=r.SourceEpoch||r.DurableReferences.EvaluationScopeId!=r.Run.RunId.ToString("D")&&r.DurableReferences.EvaluationScopeId!="Resident/"+r.Run.RunId.ToString("N")||r.DurableReferences.FinancialDatabase!=""&&r.DurableReferences.FinancialDatabase!="ifm_ram_"+r.Run.RunId.ToString("N"))throw new InvalidDataException("BACKTEST.RESIDENT.RESULT_METADATA_SCOPE_INVALID");
  if(r.DurableReferences.AuditEncodingVersion is not("LegacyJson.v1" or "EsDaily.BinaryAudit.MessagePack.v1")||r.AuditStatus is{} audit&&audit.AuditEncodingVersion!=r.DurableReferences.AuditEncodingVersion)throw new InvalidDataException("BACKTEST.RESIDENT.RESULT_AUDIT_ENCODING_INVALID");
 }
 internal sealed class SummaryFormatter:IMessagePackFormatter<JsonElement>
 {
  public void Serialize(ref MessagePackWriter writer,JsonElement value,MessagePackSerializerOptions options)=>Write(ref writer,value,0);
  static void Write(ref MessagePackWriter w,JsonElement v,int depth){if(depth>64)throw new InvalidDataException("BACKTEST.RESIDENT.RESULT_SUMMARY_DEPTH");switch(v.ValueKind){
   case JsonValueKind.Object:var props=v.EnumerateObject().ToArray();w.WriteMapHeader(props.Length);foreach(var p in props){w.Write(p.Name);Write(ref w,p.Value,depth+1);}break;
   case JsonValueKind.Array:w.WriteArrayHeader(v.GetArrayLength());foreach(var x in v.EnumerateArray())Write(ref w,x,depth+1);break;
   case JsonValueKind.String:w.Write(v.GetString());break;
   case JsonValueKind.True:w.Write(true);break;case JsonValueKind.False:w.Write(false);break;
   case JsonValueKind.Number:if(v.TryGetInt64(out var i))w.Write(i);else if(v.TryGetUInt64(out var u))w.Write(u);else if(v.TryGetDecimal(out var d)){Span<byte> bits=stackalloc byte[16];var parts=decimal.GetBits(d);for(var k=0;k<4;k++)System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bits.Slice(k*4,4),parts[k]);w.WriteExtensionFormat(new ExtensionResult(121,bits.ToArray()));}else w.Write(v.GetDouble());break;
   default:w.WriteNil();break;
  }}
  public JsonElement Deserialize(ref MessagePackReader reader,MessagePackSerializerOptions options){var b=new ArrayBufferWriter<byte>();using(var w=new Utf8JsonWriter(b)){Read(ref reader,w,0);w.Flush();}using var doc=JsonDocument.Parse(b.WrittenMemory);return doc.RootElement.Clone();}
  static void Read(ref MessagePackReader r,Utf8JsonWriter w,int depth){if(depth>64)throw new InvalidDataException("BACKTEST.RESIDENT.RESULT_SUMMARY_DEPTH");switch(r.NextMessagePackType){
   case MessagePackType.Map:var map=r.ReadMapHeader();w.WriteStartObject();for(var i=0;i<map;i++){w.WritePropertyName(r.ReadString()??throw new InvalidDataException("Summary key missing"));Read(ref r,w,depth+1);}w.WriteEndObject();break;
   case MessagePackType.Array:var count=r.ReadArrayHeader();w.WriteStartArray();for(var i=0;i<count;i++)Read(ref r,w,depth+1);w.WriteEndArray();break;
   case MessagePackType.String:w.WriteStringValue(r.ReadString());break;
   case MessagePackType.Boolean:w.WriteBooleanValue(r.ReadBoolean());break;
   case MessagePackType.Integer:if(r.NextCode==MessagePackCode.UInt64)w.WriteNumberValue(r.ReadUInt64());else w.WriteNumberValue(r.ReadInt64());break;
   case MessagePackType.Float:w.WriteNumberValue(r.ReadDouble());break;
   case MessagePackType.Extension:var e=r.ReadExtensionFormat();if(e.TypeCode!=121||e.Data.Length!=16)throw new InvalidDataException("Summary decimal encoding invalid");var data=e.Data.ToArray();var bits=new int[4];for(var i=0;i<4;i++)bits[i]=System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(i*4,4));w.WriteNumberValue(new decimal(bits));break;
   case MessagePackType.Nil:r.ReadNil();w.WriteNullValue();break;
   default:throw new InvalidDataException("Summary scalar encoding invalid");
  }}
 } internal sealed class DateFormatter:IMessagePackFormatter<DateOnly>
 {public void Serialize(ref MessagePackWriter writer,DateOnly value,MessagePackSerializerOptions options)=>writer.Write(value.DayNumber);public DateOnly Deserialize(ref MessagePackReader reader,MessagePackSerializerOptions options)=>DateOnly.FromDayNumber(reader.ReadInt32());}
}
