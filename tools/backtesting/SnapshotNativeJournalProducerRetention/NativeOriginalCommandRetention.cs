using System.Security.Cryptography;
namespace Ifm.SnapshotNativeJournalProducer;
public sealed record NativeOriginalCommandMaterial(string Schema,string Encoding,int Bytes,string Sha256,string Base64);
/// <summary>Code-owned finite material encoding. Retains the already-frozen original bytes,
/// before actual consumption; it does not reconstruct a command or authorize any business work.</summary>
internal static class NativeOriginalCommandRetention
{
 internal const int MaximumCommandBytes=1048576;
 internal const long MaximumAggregateBytes=67108864;
 internal static NativeOriginalCommandMaterial Prepare(byte[] frozen,long alreadyRetained)
 {
  if(frozen.Length is <1 or >MaximumCommandBytes||alreadyRetained<0||alreadyRetained>MaximumAggregateBytes-frozen.Length)throw new InvalidDataException("NATIVE.PRODUCER.ORIGINAL_COMMAND_MATERIAL_BOUND");
  return new("IFM.SP16.OriginalFrozenSourceCommand.v1","GenerateFuturesItiSignalCommand.MessagePack.Standard.v1",frozen.Length,Convert.ToHexStringLower(SHA256.HashData(frozen)),Convert.ToBase64String(frozen));
 }
}
