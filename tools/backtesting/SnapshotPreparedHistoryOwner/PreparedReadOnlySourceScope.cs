using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
namespace Ifm.SnapshotPreparedHistoryOwner;

public sealed record PreparedReadOnlySourceFile(string Path,long Bytes,string Sha256);
public sealed record PreparedReadOnlySourceRecipe(int Version,string Contract,PreparedReadOnlySourceFile[] Files,
 long ExternalImmutableSourceBytes,long MaximumFileBytes,int MaximumSourceHandles,int StreamingBytes,
 long MaximumNewMutableEvidenceBytes,bool CopyInputs,bool FinancialEffects,bool StrategyEvaluation);
public sealed record PreparedReadOnlySourceReceipt(Guid RunId,long ControlGeneration,Guid SourceGeneration,int ProcessId,
 DateTimeOffset ProcessStartedUtc,string ProcessImageSha256,string RecipeSha256,int HeldReadOnlyHandles,long VerifiedBytes,
 long StreamReadBatches,double PhysicalMilliseconds,bool FinancialReady);

/// <summary>Finite, externally stored immutable input ownership. A receipt is not a lease:
/// the authenticated owner process and this scope must remain alive until all consumers join.</summary>
public sealed class PreparedReadOnlySourceScope:IAsyncDisposable
{
 public const int BufferBytes=128*1024;
 readonly List<FileStream> leases=[];readonly Dictionary<string,PreparedReadOnlySourceFile> boundFiles=new(StringComparer.OrdinalIgnoreCase);readonly AttemptSupervisor owner;readonly Guid run;readonly long generation;bool disposed;
 public PreparedReadOnlySourceReceipt Receipt{get;private set;}=default!;
 PreparedReadOnlySourceScope(AttemptSupervisor owner,Guid run,long generation){this.owner=owner;this.run=run;this.generation=generation;}
 public static void Validate(PreparedReadOnlySourceRecipe value)
 {
  if(value.Version!=1||value.Contract!="NormalPreparedHistory.ReadOnlyOriginals.v1"||value.CopyInputs||value.FinancialEffects||value.StrategyEvaluation||value.Files.Length is <1 or >399||value.Files.Select(x=>System.IO.Path.GetFullPath(x.Path)).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=value.Files.Length||value.Files.Select(x=>x.Sha256).Distinct(StringComparer.Ordinal).Count()!=value.Files.Length||value.MaximumSourceHandles!=value.Files.Length||value.StreamingBytes!=BufferBytes||value.MaximumFileBytes is <1 or >68827318||value.ExternalImmutableSourceBytes!=value.Files.Sum(x=>x.Bytes)||value.ExternalImmutableSourceBytes>4415485490L||value.MaximumNewMutableEvidenceBytes is <1 or >1048576||value.Files.Any(x=>!System.IO.Path.IsPathFullyQualified(x.Path)||x.Bytes<1||x.Bytes>value.MaximumFileBytes||x.Sha256 is not{Length:64}||!x.Sha256.All(char.IsAsciiHexDigitLower)))throw new InvalidDataException("PREPARED.SOURCE.EXPLICIT_FINITE_RECIPE_REQUIRED");
 }
 public static async Task<PreparedReadOnlySourceScope> OpenAsync(PreparedReadOnlySourceRecipe recipe,Guid run,long generation,Guid sourceGeneration,AttemptSupervisor owner,CancellationToken token)
 {
  recipe=recipe with{Files=recipe.Files.ToArray()};Validate(recipe);if(run==Guid.Empty||generation<=0||sourceGeneration==Guid.Empty||owner.Identity.RunId!=run||owner.Identity.Generation!=generation)throw new UnauthorizedAccessException("PREPARED.SOURCE.ACTUAL_OWNER_SCOPE");if(owner.Profile.DiskBytes<checked(recipe.ExternalImmutableSourceBytes+recipe.MaximumNewMutableEvidenceBytes)||owner.Profile.OriginalRetentionBytes<checked(recipe.ExternalImmutableSourceBytes+recipe.MaximumNewMutableEvidenceBytes))throw new InvalidDataException("PREPARED.SOURCE.ORIGINAL_RESOURCE_BUDGET_INSUFFICIENT");owner.RequireAdmission();var result=new PreparedReadOnlySourceScope(owner,run,generation);foreach(var f in recipe.Files)result.boundFiles.Add(Path.GetFullPath(f.Path),f);var watch=Stopwatch.StartNew();long batches=0,bytes=0;
  try
  {
   var buffer=new byte[BufferBytes];foreach(var entry in recipe.Files)
   {
    owner.RequireAdmission();token.ThrowIfCancellationRequested();for(FileSystemInfo? node=new FileInfo(entry.Path);node is not null;node=node is FileInfo file?file.Directory:((DirectoryInfo)node).Parent)if((node.Attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("PREPARED.SOURCE.REPARSE_PATH");
    var lease=new FileStream(entry.Path,FileMode.Open,FileAccess.Read,FileShare.Read,1,FileOptions.Asynchronous|FileOptions.SequentialScan);result.leases.Add(lease);if(lease.Length!=entry.Bytes)throw new InvalidDataException("PREPARED.SOURCE.FILE_LENGTH");using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);long actual=0;
    while(true){owner.RequireAdmission();var count=await owner.RunIoAsync(ct=>lease.ReadAsync(buffer.AsMemory(),ct).AsTask(),token).ConfigureAwait(false);owner.RequireAdmission();batches++;if(count==0)break;actual=checked(actual+count);if(actual>entry.Bytes)throw new InvalidDataException("PREPARED.SOURCE.FILE_GROWTH");hash.AppendData(buffer,0,count);owner.ObserveProgress("PreparedOriginalVerifiedReadBytes",checked(bytes+actual));}
    if(actual!=entry.Bytes||Convert.ToHexStringLower(hash.GetHashAndReset())!=entry.Sha256)throw new InvalidDataException("PREPARED.SOURCE.FILE_HASH");bytes+=actual;lease.Position=0;
   }
   owner.RequireAdmission();using var process=Process.GetCurrentProcess();var image=process.MainModule?.FileName??throw new InvalidDataException("PREPARED.SOURCE.PROCESS_IMAGE_UNKNOWN");using var imageStream=File.OpenRead(image);var imageHash=Convert.ToHexStringLower(SHA256.HashData(imageStream));
   result.Receipt=new(run,generation,sourceGeneration,process.Id,new DateTimeOffset(process.StartTime.ToUniversalTime()),imageHash,Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(recipe))),result.leases.Count,bytes,batches,watch.Elapsed.TotalMilliseconds,false);return result;
  }
  catch{await result.DisposeAsync();throw;}
 }
 public void RequireCurrent(){ObjectDisposedException.ThrowIf(disposed,this);owner.RequireAdmission();if(owner.Identity.RunId!=run||owner.Identity.Generation!=generation||leases.Count!=Receipt.HeldReadOnlyHandles||leases.Any(x=>x.SafeFileHandle.IsClosed))throw new UnauthorizedAccessException("PREPARED.SOURCE.OWNER_OR_LEASE_LOST");}
 public void RequireBoundFile(string path,long bytes,string sha){RequireCurrent();if(!boundFiles.TryGetValue(Path.GetFullPath(path),out var file)||file.Bytes!=bytes||file.Sha256!=sha)throw new UnauthorizedAccessException("PREPARED.SOURCE.UNLEASED_BINDING");}
 public ValueTask DisposeAsync(){if(!disposed){disposed=true;foreach(var file in leases)file.Dispose();leases.Clear();}return ValueTask.CompletedTask;}
}
