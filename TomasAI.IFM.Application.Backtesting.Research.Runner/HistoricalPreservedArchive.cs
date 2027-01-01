using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
namespace TomasAI.IFM.Application.Backtesting.Research.Runner;
public sealed record PreservedResearchFile(string OriginalPath,long Bytes,string Sha256,string ArchiveBlob);
/// <summary>Reads content-addressed SP14 copies only; original source paths are identities, never I/O targets.</summary>
public sealed class HistoricalPreservedArchive
{
 const int MaximumManifestBytes=64*1024*1024;const int MaximumArchiveFiles=100000;
 readonly string root;readonly ImmutableDictionary<string,PreservedResearchFile> files;
 public string ManifestSha256{get;}
 public HistoricalPreservedArchive(string archiveRoot,string expectedManifestSha256)
 {
  if(expectedManifestSha256 is not{Length:64}||!expectedManifestSha256.All(Uri.IsHexDigit))throw new InvalidDataException("RESEARCH.ARCHIVE_MANIFEST_PIN_REQUIRED");
  root=Path.GetFullPath(archiveRoot);using var manifest=new FileStream(Path.Combine(root,"archive-manifest.json"),FileMode.Open,FileAccess.Read,FileShare.Read);if(manifest.Length is <1 or >MaximumManifestBytes)throw new InvalidDataException("RESEARCH.ARCHIVE_MANIFEST_BYTE_LIMIT");var bytes=new byte[checked((int)manifest.Length)];manifest.ReadExactly(bytes);ManifestSha256=Convert.ToHexStringLower(SHA256.HashData(bytes));
  if(ManifestSha256!=expectedManifestSha256)throw new InvalidDataException("RESEARCH.ARCHIVE_MANIFEST_HASH_CONFLICT");
  using var document=JsonDocument.Parse(bytes);if(document.RootElement.GetProperty("Schema").GetString()!="IFM.LegacyResearch.VerifiedArchive.v1")throw new InvalidDataException("RESEARCH.ARCHIVE_SCHEMA_UNSUPPORTED");
  var index=ImmutableDictionary.CreateBuilder<string,PreservedResearchFile>(StringComparer.OrdinalIgnoreCase);
  var records=document.RootElement.GetProperty("ArchiveFiles");if(records.GetArrayLength()>MaximumArchiveFiles)throw new InvalidDataException("RESEARCH.ARCHIVE_FILE_COUNT_LIMIT");
  foreach(var row in records.EnumerateArray()){
   var hash=row.GetProperty("Sha256").GetString()!;var blob=row.GetProperty("ArchiveBlob").GetString()!;
   if(hash.Length!=64||!hash.All(Uri.IsHexDigit)||blob!="blobs/"+hash[..2]+"/"+hash||row.GetProperty("CopySha256").GetString()!=hash||!row.GetProperty("OriginalStableDuringCopy").GetBoolean()||!row.GetProperty("DeclaredExpectedHashMatches").GetBoolean())throw new InvalidDataException("RESEARCH.ARCHIVE_COPY_RECEIPT_INVALID");
   var original=row.GetProperty("OriginalPath").GetString()!;index.Add(Normalize(original),new(original,row.GetProperty("Bytes").GetInt64(),hash,blob));
  }files=index.ToImmutable();
 }
 public PreservedResearchFile Reference(string originalPath)=>files.TryGetValue(Normalize(originalPath),out var entry)?entry:throw new FileNotFoundException("Original source is absent from pinned archive.",originalPath);
 public FileStream OpenVerified(string originalPath)
 {
  var entry=Reference(originalPath);var stream=new FileStream(Path.Combine(root,entry.ArchiveBlob.Replace('/',Path.DirectorySeparatorChar)),FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.RandomAccess);
  try{if(stream.Length!=entry.Bytes||Convert.ToHexStringLower(SHA256.HashData(stream))!=entry.Sha256)throw new InvalidDataException("RESEARCH.ARCHIVE_BLOB_HASH_CONFLICT");stream.Position=0;return stream;}catch{stream.Dispose();throw;}
 }
 static string Normalize(string original)=>original.Replace('/','\\');
}
