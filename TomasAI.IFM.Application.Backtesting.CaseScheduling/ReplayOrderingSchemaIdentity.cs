using System.Security.Cryptography;
using System.Text;
namespace TomasAI.IFM.Application.Backtesting.CaseScheduling;
/// <summary>Binds the registered decoder schema and immutable source bytes.</summary>
public static class ReplayOrderingSchemaIdentity
{
 public static string For(string schemaId,string sourceArtifactSha256)
 {if(string.IsNullOrWhiteSpace(schemaId)||schemaId.Length>128||!ReplayOrderingProfile.IsHash(sourceArtifactSha256))throw new InvalidDataException("ORDER.SCHEMA_SOURCE_IDENTITY_REQUIRED");return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(schemaId+":"+sourceArtifactSha256)));}
}
