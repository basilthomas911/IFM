using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
namespace TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;

public sealed record ControlOwnerPathProofMeasurements(bool Held,int AnchoredDirectories,long FreshDirectLeafChecks,long FullAncestorChecks,string Mechanism="WindowsHeldDirectoryIdentity_DenyReplacement_FreshHandleReparseChecks_NoTtl");
public sealed partial class VersionedControlStore
{
 OwnerPathProof? ownerPathProof;long directLeafChecks,fullAncestorChecks;
 public ControlOwnerPathProofMeasurements OwnerPathProofMeasurements
 {get{lock(Gates.GetOrAdd(Path.TrimEndingDirectorySeparator(root),static _=>new object()))return new(ownerPathProof is not null,ownerPathProof?.Count??0,Interlocked.Read(ref directLeafChecks),Interlocked.Read(ref fullAncestorChecks));}}
 void ValidateCurrentDirectLeaf(string path)
 {
  var proof=ownerPathProof;
  if(proof is not null&&string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)),Path.TrimEndingDirectorySeparator(root),StringComparison.OrdinalIgnoreCase))
  {
   proof.RequireHeld();Interlocked.Increment(ref directLeafChecks);
   if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new ControlStoreException("CONTROL.STORE.REPARSE_POINT");return;
  }
  Interlocked.Increment(ref fullAncestorChecks);RejectLinks(path);
 }
 void ValidateCurrentMutationLock(string path)
 {
  // The lock exists from Open's first mutation. A missing leaf is not recreated
  // under the optimized proof; callers fail rather than split a lock namespace.
  if(ownerPathProof is not null)ValidateCurrentDirectLeaf(path);
  else{Interlocked.Increment(ref fullAncestorChecks);RejectWritePath(path);}
 }
 sealed class OwnerPathProof:IDisposable
 {
  readonly List<SafeFileHandle> handles=[];public int Count=>handles.Count;
  public static OwnerPathProof? TryAcquire(string root)
  {
   if(!OperatingSystem.IsWindows())return null;var proof=new OwnerPathProof();
   try
   {
    var paths=new Stack<string>();for(var part=new DirectoryInfo(root);part is not null;part=part.Parent){if(paths.Count>=64)throw new IOException("Bounded directory ancestry required");paths.Push(part.FullName);}
    while(paths.TryPop(out var path))
    {
     // Read-only metadata access + share READ denies modifying/replacing an
     // anchored directory while permitting independent child-file operations.
     var handle=CreateFile(path,0x80,1,IntPtr.Zero,3,0x02200000,IntPtr.Zero);
     if(handle.IsInvalid){handle.Dispose();throw new IOException("Unable to retain immutable directory identity");}
     proof.handles.Add(handle);
     if(!GetFileInformationByHandleEx(handle,9,out var info,(uint)Marshal.SizeOf<AttributeTag>())||(info.Attributes&0x400)!=0||(info.Attributes&0x10)==0)
      throw new IOException("Directory ancestry cannot be qualified as non-reparse");
    }
    return proof;
   }
   catch(Exception error)when(error is IOException or UnauthorizedAccessException){proof.Dispose();return null;} // Original full validation remains mandatory on fallback.
  }
  public void RequireHeld()
  {
   if(handles.Count==0)throw new ControlStoreException("CONTROL.STORE.DIRECTORY_PROOF_LOST");
   foreach(var handle in handles)
   {
    if(handle.IsClosed||handle.IsInvalid||!GetFileInformationByHandleEx(handle,9,out var info,(uint)Marshal.SizeOf<AttributeTag>()))throw new ControlStoreException("CONTROL.STORE.DIRECTORY_PROOF_LOST");
    if((info.Attributes&0x400)!=0||(info.Attributes&0x10)==0)throw new ControlStoreException("CONTROL.STORE.REPARSE_POINT");
   }
  }
  public void Dispose(){foreach(var handle in handles)handle.Dispose();handles.Clear();}
  [StructLayout(LayoutKind.Sequential)]struct AttributeTag{public uint Attributes;public uint Tag;}
  [DllImport("kernel32.dll",EntryPoint="CreateFileW",CharSet=CharSet.Unicode,SetLastError=true)]static extern SafeFileHandle CreateFile(string file,uint access,uint share,IntPtr security,uint creation,uint flags,IntPtr template);
  [DllImport("kernel32.dll",SetLastError=true)]static extern bool GetFileInformationByHandleEx(SafeFileHandle file,int informationClass,out AttributeTag information,uint size);
 }
}
