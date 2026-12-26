using System.Security.Cryptography;
using System.Text.Json;
using MessagePack;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
namespace Ifm.NativeJournalCommandDecode;
public static class CommandDecoder
{
 public const int MaximumCommandBytes=1048576,MaximumCommands=4096;
 public const long MaximumTotalBytes=67108864;
 public static object Decode(JsonElement receipt)
 {
  var m=receipt.GetProperty("OriginalCommand");
  if(m.GetProperty("Schema").GetString()!="IFM.SP16.OriginalFrozenSourceCommand.v1"||m.GetProperty("Encoding").GetString()!="GenerateFuturesItiSignalCommand.MessagePack.Standard.v1")throw new InvalidDataException("COMMAND.EXACT_SCHEMA_ENCODING");
  var declared=m.GetProperty("Bytes").GetInt32();var text=m.GetProperty("Base64").GetString()!;
  if(declared is <1 or >MaximumCommandBytes||text.Length>4*((MaximumCommandBytes+2)/3))throw new InvalidDataException("COMMAND.BYTE_BOUND");
  var raw=Convert.FromBase64String(text);var hash=Convert.ToHexStringLower(SHA256.HashData(raw));
  if(raw.Length!=declared||hash!=m.GetProperty("Sha256").GetString()||hash!=receipt.GetProperty("FrozenCommandSha256").GetString())throw new InvalidDataException("COMMAND.ORIGINAL_BYTES_HASH");
  Validate(raw);
  var command=MessagePackSerializer.Deserialize<GenerateFuturesItiSignalCommand>(raw,MessagePackSerializerOptions.Standard.WithSecurity(MessagePackSecurity.UntrustedData.WithMaximumObjectGraphDepth(64)));
  if(!MessagePackSerializer.Serialize(command).AsSpan().SequenceEqual(raw))throw new InvalidDataException("COMMAND.EXACT_TYPED_ROUNDTRIP");
  var observation=command.EsDailyInputs?.Observation??command.MorningObservation;
  if(command.CommandId!=receipt.GetProperty("OriginalCommandId").GetGuid()||command.SourceCursor is null||command.SourceCursor.Epoch!=receipt.GetProperty("NativeTradeEpoch").GetGuid()||command.SourceCursor.Ordinal!=receipt.GetProperty("NativeTradeOrdinal").GetInt64()||observation is null||observation.SourceId!=receipt.GetProperty("OriginalPublicationId").GetGuid()||observation.EventTimestampNanoseconds!=receipt.GetProperty("OriginalEventNs").GetInt64())throw new InvalidDataException("COMMAND.EXACT_RECEIPT_IDENTITIES");
  return new{CommandId=command.CommandId,command.ContractId,command.ValueDate,TimePeriod=command.TimePeriod.ToString(),command.Timestamp,TimestampKind=command.Timestamp.Kind.ToString(),FuturesPrice=command.FuturesPrice.ToString("R",System.Globalization.CultureInfo.InvariantCulture),command.InputsFrozen,command.RequireDailyAtr,DailyAtrPresent=command.DailyAtr is not null,command.SourceCaptureRequired,command.SourceEventId,command.VerifiedEpochStart,command.SourceCursor,Observation=observation,OriginalBytes=raw.Length,OriginalSha256=hash,DeliveryProvenance="NotSerialized.InspectActualOwnerReceipt"};
 }
 public static void Validate(ReadOnlyMemory<byte> raw)
 {
  var reader=new MessagePackReader(raw);var nodes=100000;
  if(reader.ReadArrayHeader()!=23)throw new InvalidDataException("COMMAND.EXACT_23_FIELDS");
  for(var i=0;i<23;i++)Skip(ref reader,1,ref nodes);
  if(!reader.End)throw new InvalidDataException("COMMAND.TRAILING_BYTES");
 }
 static void Skip(ref MessagePackReader r,int depth,ref int nodes)
 {
  if(depth>64||--nodes<0)throw new InvalidDataException("COMMAND.COMPLEXITY_BOUND");
  if(r.NextMessagePackType==MessagePackType.Array){var n=r.ReadArrayHeader();if(n>8192)throw new InvalidDataException("COMMAND.COLLECTION_BOUND");for(var i=0;i<n;i++)Skip(ref r,depth+1,ref nodes);}
  else if(r.NextMessagePackType==MessagePackType.Map){var n=r.ReadMapHeader();if(n>8192)throw new InvalidDataException("COMMAND.COLLECTION_BOUND");for(var i=0;i<n;i++){Skip(ref r,depth+1,ref nodes);Skip(ref r,depth+1,ref nodes);}}
  else r.Skip();
 }
 public static int Main(string[] args)
 {
  if(args.Length!=2||File.Exists(args[1]))throw new InvalidDataException("COMMAND.FRESH_OUTPUT_AND_INPUT_REQUIRED");
  var file=new FileInfo(args[0]);if(file.Length is <1 or >134217728)throw new InvalidDataException("COMMAND.INPUT_BOUND");
  var bytes=File.ReadAllBytes(args[0]);using var doc=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=96});
  var source=doc.RootElement.GetProperty("ActualSource");var commands=source.GetProperty("ActualOriginalCommands");
  if(commands.GetArrayLength() is <1 or >MaximumCommands)throw new InvalidDataException("COMMAND.COUNT_BOUND");
  var results=new List<object>();long total=0;
  foreach(var receipt in commands.EnumerateArray()){
   total=checked(total+receipt.GetProperty("OriginalCommand").GetProperty("Bytes").GetInt32());if(total>MaximumTotalBytes)throw new InvalidDataException("COMMAND.TOTAL_BOUND");results.Add(Decode(receipt));
  }
  using var output=new FileStream(args[1],FileMode.CreateNew,FileAccess.Write,FileShare.None);
  string AssemblyHash(Type type)=>Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(type.Assembly.Location)));
  JsonSerializer.Serialize(output,new{Schema="IFM.SP16.ActualFrozenCommandDecode.v1",InputSha256=Convert.ToHexStringLower(SHA256.HashData(bytes)),DecoderAssemblySha256=AssemblyHash(typeof(CommandDecoder)),CommandContractAssemblySha256=AssemblyHash(typeof(GenerateFuturesItiSignalCommand)),MessagePackAssemblySha256=AssemblyHash(typeof(MessagePackSerializer)),CommandCount=results.Count,TotalOriginalBytes=total,Commands=results,StrategyEvaluations=0,DatabaseOperations=0,NativeStarts=0});output.Flush(true);return 0;
 }
}
