using Ifm.SnapshotNativeFeedOwner;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotNativeMappingProbe;
public static class NativeMappingAccess
{
 public static CaseAccessPolicy Policy(NativeFeedOwnedRequest request,WorkerPinnedFile admission)
 {
  CaseAccessRule Read(string capability,string path,long bytes,string hash)=>new(capability,"read",path,false,bytes,hash);
  return new(1,new(request.RunId,request.Generation,request.ControllerEpoch,request.SubmittedRequestSha256,request.CaseSha256),[
   new("owned-file","read",request.MutableDirectory,true),new("owned-file","write",request.MutableDirectory,true),new("owned-file","provision",request.MutableDirectory,true),
   Read("owned-file",admission.Path,admission.Bytes,admission.Sha256),
   Read("owned-file",request.OriginalDefinitions.Path,request.OriginalDefinitions.Bytes,request.OriginalDefinitions.Sha256),
   Read("owned-file",request.PreparedDefinitions.PreparedPath,request.PreparedDefinitions.PreparedLength,request.PreparedDefinitions.PreparedSha256),
   Read("native-process",request.Executable.Path,request.Executable.Bytes,request.Executable.Sha256),
   new("native-process","provision",request.Executable.Path),
   Read("native-archive",request.Archive.Path,request.Archive.Bytes,request.Archive.Sha256)]);
 }
}

