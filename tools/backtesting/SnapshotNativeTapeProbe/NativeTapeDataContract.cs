using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Security.Cryptography;
using MessagePack;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
namespace Ifm.SnapshotNativeTape;
public sealed record NativeTapeRow(long Ordinal,long EventNs,long ReceiveNs,string Action,decimal TradePrice,uint Size,decimal Bid,decimal Ask,uint ProviderSequence,string Hash);
public sealed record NativeSeedHeader(string Schema,string Classification,string SourceSha256,string Contract,DateOnly ValueDate,long ThroughOrdinal,long ThroughEventNs,string Policy,string ThresholdBitsHex,string CheckpointSha256);
/// <summary>Pure data contract. No financial authority, session acceptance, broker, strategy workflow or persisted exit journal.</summary>
public static class NativeTapeDataContract
{
 public const string SeedSchema="EsDailyCausalNativeSeed.v1";
 public const int MaximumOriginalBytes=1_048_576,MaximumRecords=4096,MaximumCheckpointBytes=16_384;
 public static string Hash(ReadOnlySpan<byte> value)=>Convert.ToHexStringLower(SHA256.HashData(value));
 public static ImmutableArray<NativeTapeRow> ReadOriginal(byte[] bytes)
 {
  if(bytes.Length is <128 or >MaximumOriginalBytes||!bytes.AsSpan(0,4).SequenceEqual("DBN\x03"u8))throw new InvalidDataException("NATIVE_TAPE.ORIGINAL_BOUNDS");
  var offset=checked(8+BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4)));if(offset!=128)throw new InvalidDataException("NATIVE_TAPE.METADATA_VERSION");var rows=ImmutableArray.CreateBuilder<NativeTapeRow>();
  while(offset<bytes.Length){if(rows.Count>=MaximumRecords)throw new InvalidDataException("NATIVE_TAPE.ROW_BOUND");var size=bytes[offset]*4;if(size!=368||offset+size>bytes.Length||bytes[offset+1]!=10)throw new InvalidDataException("NATIVE_TAPE.COMPLETE_MBP10_REQUIRED");var r=bytes.AsSpan(offset,size);
   rows.Add(new(rows.Count+1,BinaryPrimitives.ReadInt64LittleEndian(r[8..]),BinaryPrimitives.ReadInt64LittleEndian(r[32..]),((char)r[28]).ToString(),BinaryPrimitives.ReadInt64LittleEndian(r[16..])/1_000_000_000m,BinaryPrimitives.ReadUInt32LittleEndian(r[24..]),BinaryPrimitives.ReadInt64LittleEndian(r[48..])/1_000_000_000m,BinaryPrimitives.ReadInt64LittleEndian(r[56..])/1_000_000_000m,BinaryPrimitives.ReadUInt32LittleEndian(r[44..]),Hash(r)));offset+=size;
  }
  return rows.ToImmutable();
 }
 public static FuturesItiSignalV2ReadModel ReadSeed(NativeSeedHeader header,byte[] checkpoint,string sourceSha256,string policy,double threshold)
 {
  if(header.Schema!=SeedSchema||header.Classification!="SyntheticControlled"||header.SourceSha256!=sourceSha256||header.Policy!=policy||header.ThroughOrdinal<1||header.ThroughEventNs<=0||header.ThresholdBitsHex!=BitConverter.DoubleToUInt64Bits(threshold).ToString("x16")||checkpoint.Length is <1 or >MaximumCheckpointBytes||Hash(checkpoint)!=header.CheckpointSha256)throw new InvalidDataException("NATIVE_TAPE.SEED_IDENTITY_OR_BOUNDS");
  var seed=MessagePackSerializer.Deserialize<FuturesItiSignalV2ReadModel>(checkpoint);
  if(seed.ContractId!=header.Contract||seed.ValueDate!=header.ValueDate||BitConverter.DoubleToUInt64Bits(seed.Threshold)!=BitConverter.DoubleToUInt64Bits(threshold)||seed.IntrinsicTime.Kind!=DateTimeKind.Utc||(seed.IntrinsicTime-DateTime.UnixEpoch).Ticks*100>header.ThroughEventNs||!checkpoint.AsSpan().SequenceEqual(MessagePackSerializer.Serialize(seed)))throw new InvalidDataException("NATIVE_TAPE.SEED_SCOPE_OR_FUTURE");return seed;
 }
 public static FuturesItiSignalV2ReadModel VerifyCausalSeed(byte[] original,NativeSeedHeader header,byte[] checkpoint,long expectedCutOrdinal,long expectedCutNs,double threshold)
 {
  if(header.ThroughOrdinal!=expectedCutOrdinal||header.ThroughEventNs!=expectedCutNs||header.SourceSha256!=Hash(original))throw new InvalidDataException("NATIVE_TAPE.SEED_CUT_OR_SOURCE");var rows=ReadOriginal(original);
  if(expectedCutOrdinal<1||expectedCutOrdinal>rows.Length||rows[(int)expectedCutOrdinal-1].EventNs!=expectedCutNs)throw new InvalidDataException("NATIVE_TAPE.CUT_NOT_ORIGINAL");
  var detector=new EsDailyOriginalAsymmetricDetector();var decoded=ReadSeed(header,checkpoint,Hash(original),detector.Policy,threshold);FuturesItiSignalV2ReadModel? current=null;
  foreach(var row in rows.Take((int)expectedCutOrdinal).Where(r=>r.Action=="T"))current=detector.Advance(header.Contract,header.ValueDate,DateTime.UnixEpoch.AddTicks(row.EventNs/100),(double)row.TradePrice,threshold,current)??current;
  if(current is null||!checkpoint.AsSpan().SequenceEqual(MessagePackSerializer.Serialize(current)))throw new InvalidDataException("NATIVE_TAPE.SEED_NOT_DERIVED_FROM_CAUSAL_PREFIX");return decoded;
 }
 public static ImmutableArray<NativeTapeRow> VerifyContinuation(byte[] original,NativeSeedHeader seed,long endInclusive,IReadOnlyList<NativeTapeRow> offered)
 {
  if(Hash(original)!=seed.SourceSha256||endInclusive<=seed.ThroughOrdinal||offered.Count is <1 or >MaximumRecords)throw new InvalidDataException("NATIVE_TAPE.SOURCE_OR_RANGE");var all=ReadOriginal(original);var result=ImmutableArray.CreateBuilder<NativeTapeRow>();long ordinal=seed.ThroughOrdinal,ns=seed.ThroughEventNs,receive=ns;NativeTapeRow? previous=null;
  foreach(var row in offered){if(previous is not null&&row.Ordinal==previous.Ordinal){if(row!=previous)throw new InvalidDataException("NATIVE_TAPE.CONFLICTING_DUPLICATE");continue;}
   if(row.Ordinal!=ordinal+1||row.Ordinal>endInclusive||row.Ordinal>all.Length||row!=all[(int)row.Ordinal-1]||row.EventNs<ns||row.ReceiveNs<row.EventNs||row.ReceiveNs<receive||row.Action is not("T" or "M")||row.Bid<=0||row.Ask<row.Bid||row.Bid%.25m!=0||row.Ask%.25m!=0||row.Action=="T"&&(row.TradePrice<=0||row.TradePrice%.25m!=0||row.Size==0))throw new InvalidDataException("NATIVE_TAPE.GAP_CONFLICT_OR_CAUSALITY");
   result.Add(row);ordinal=row.Ordinal;ns=row.EventNs;receive=row.ReceiveNs;previous=row;
  }
  if(ordinal!=endInclusive)throw new InvalidDataException("NATIVE_TAPE.INCOMPLETE_TAIL");return result.ToImmutable();
 }
}
