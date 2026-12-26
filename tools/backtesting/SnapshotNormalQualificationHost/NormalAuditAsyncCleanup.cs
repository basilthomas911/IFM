using TomasAI.IFM.Application.Backtesting.CaseSupervision;
namespace Ifm.SnapshotNormalQualification;
public static class NormalAuditAsyncCleanup
{
 public static async Task<string?> CompleteAsync(AttemptSupervisor owner,string? primary,params IAsyncDisposable?[] resources)
 {
  var failure=primary;
  foreach(var resource in resources)
  {
   if(resource is null)continue;
   try{await owner.RunCleanupAsync(async _=>{await resource.DisposeAsync();return true;},CancellationToken.None);}
   catch(Exception error){var detail=error.ToString();if(detail.Length>8192)detail=detail[..8192];failure=(failure is null?"":failure+"\n")+"Cleanup: "+detail;}
  }
  return failure;
 }
}
