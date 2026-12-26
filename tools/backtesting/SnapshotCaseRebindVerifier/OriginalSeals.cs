using System.Security.Cryptography;
using System.Text.Json;
namespace Ifm.SnapshotCaseRebindVerifier;
public static partial class RebindVerifier
{
 public static object VerifyOriginalSeal(string root,string expectedSha256)
 {
  var bytes=ReadFile(Path.Combine(root,"source-receipt.json"),4*1024*1024);if(Hash(bytes)!=expectedSha256)throw new InvalidDataException("Original immutable source seal hash conflict.");
  using var doc=JsonDocument.Parse(bytes);var files=doc.RootElement.GetProperty("Files");if(files.GetArrayLength()>10000)throw new InvalidDataException("Original seal count bound.");long total=0;
  foreach(var file in files.EnumerateArray())
  {
   var path=Path.GetFullPath(Path.Combine(root,file.GetProperty("Path").GetString()!));if(!path.StartsWith(Path.GetFullPath(root)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Original seal path escaped.");
   using var stream=File.OpenRead(path);total=checked(total+stream.Length);if(stream.Length!=file.GetProperty("Bytes").GetInt64()||stream.Length>512*1024*1024||total>2L*1024*1024*1024||Convert.ToHexStringLower(SHA256.HashData(stream))!=file.GetProperty("Sha256").GetString())throw new InvalidDataException("Original immutable file length/hash conflict.");
  }
  return new{Root=root,ReceiptSha256=expectedSha256,Files=files.GetArrayLength(),VerifiedBytes=total};
 }
}
