using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotNormalQualification;

/// <summary>Read-only authenticated process membership; image leases and kernel reads reuse the qualified SP09 sampler.</summary>
public sealed record NormalAuditProcessMembershipDiagnostic(string Classification,int ObservedParentPid,long ObservedParentStartedUtcTicks,string ObservedParentImage,int ObservedChildPid,long ObservedChildStartedUtcTicks,string ObservedChildImage,int SnapshotParentPid,string SnapshotImage);
public sealed class NormalAuditOwnedProcessSampler : IDisposable
{
 const int MaximumProcesses=64,MaximumTreeDepth=16,MaximumSnapshotProcesses=32768;
 readonly object gate=new();readonly TimeSpan duration;
 readonly Dictionary<int,WorkerProcessIdentity> identities=[];
 readonly Dictionary<int,int> pgParents=[];
 readonly List<NormalAuditProcessMembershipDiagnostic> membershipDiagnostics=[];
 public NormalAuditProcessMembershipDiagnostic[] MembershipDiagnostics{get{lock(gate)return membershipDiagnostics.ToArray();}}
 readonly Dictionary<string,(string Hash,FileStream Handle)> images=new(StringComparer.OrdinalIgnoreCase);
 (Guid Run,long Generation)? subject;bool disposed;
 public NormalAuditOwnedProcessSampler(TimeSpan? maximumScanDuration=null)
 {duration=maximumScanDuration??TimeSpan.FromSeconds(5);if(duration<=TimeSpan.Zero||duration>TimeSpan.FromSeconds(5))throw new ArgumentOutOfRangeException(nameof(maximumScanDuration));}
 public IReadOnlyList<OwnedProcessIdentity> Read(CaseOwnedResourceObservationScope backendScope,IReadOnlyList<WorkerProcessIdentity> additionalOwnedChildren)
 {
  ArgumentNullException.ThrowIfNull(backendScope);ArgumentNullException.ThrowIfNull(additionalOwnedChildren);
  lock(gate)
  {
   ObjectDisposedException.ThrowIf(disposed,this);if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException("Windows Toolhelp sampler required");
   if(backendScope.RunId==Guid.Empty||backendScope.Generation<1||backendScope.Processes.Length>MaximumProcesses||additionalOwnedChildren.Count>MaximumProcesses)throw new SupervisionException("SUPERVISION.NORMAL_PROCESS_SCOPE_SUBJECT");
   var current=(backendScope.RunId,backendScope.Generation);if(subject is{} priorSubject&&priorSubject!=current)throw new SupervisionException("SUPERVISION.NORMAL_PROCESS_SCOPE_CHANGED");subject=current;
   var watch=Stopwatch.StartNew();void Bound(){if(watch.Elapsed>duration)throw new SupervisionException("SUPERVISION.PROCESS_SCOPE_SCAN_TIMEOUT");}
   var result=new Dictionary<int,OwnedProcessIdentity>();
   void Add(WorkerProcessIdentity pin,bool required)
   {
    Bound();if(pin.ProcessId<=0||pin.ProcessStartedUtcTicks<=0||!Path.IsPathFullyQualified(pin.ExecutablePath)||pin.ExecutableSha256.Length!=64||!pin.ExecutableSha256.All(char.IsAsciiHexDigitLower))throw new SupervisionException("SUPERVISION.PROCESS_PIN_SHAPE");
    var live=ReadLive(pin.ProcessId);if(live is null){if(required)throw new SupervisionException("SUPERVISION.REQUIRED_PROCESS_EXITED");return;}
    RequireExactKernelIdentity(pin,live.Value);
    if(identities.TryGetValue(pin.ProcessId,out var prior)&&prior!=pin)throw new SupervisionException("SUPERVISION.PROCESS_PIN_CHANGED");
    if(identities.Count>=256&&!identities.ContainsKey(pin.ProcessId))throw new SupervisionException("SUPERVISION.PROCESS_IDENTITY_HISTORY_BOUND");
    var path=Path.GetFullPath(pin.ExecutablePath);
    if(images.TryGetValue(path,out var held)){if(held.Hash!=pin.ExecutableSha256)throw new SupervisionException("SUPERVISION.PROCESS_IMAGE_PIN_CHANGED");}
    else
    {
     if(images.Count>=16)throw new SupervisionException("SUPERVISION.PROCESS_IMAGE_BOUND");WorkerV2Files.RequireSafePath(path);
     var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
     try{if(file.Length is <1 or >536870912)throw new SupervisionException("SUPERVISION.PROCESS_IMAGE_BYTE_BOUND");using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);var bytes=new byte[65536];int n;while((n=file.Read(bytes))>0){Bound();hash.AppendData(bytes,0,n);}if(Convert.ToHexStringLower(hash.GetHashAndReset())!=pin.ExecutableSha256)throw new SupervisionException("SUPERVISION.PROCESS_IMAGE_HASH");images.Add(path,(pin.ExecutableSha256,file));}catch{file.Dispose();throw;}
    }
    identities[pin.ProcessId]=pin;var requiredAlive=required||result.GetValueOrDefault(pin.ProcessId)?.RequiredAlive==true;result[pin.ProcessId]=new(pin.ProcessId,pin.ProcessStartedUtcTicks,requiredAlive);if(result.Count>MaximumProcesses)throw new SupervisionException("SUPERVISION.PROCESS_SCOPE_BOUND");Bound();
   }
   foreach(var process in backendScope.Processes)Add(new(process.ProcessId,process.StartedUtcTicks,process.ExecutablePath,process.ExecutableSha256),process.RequiredAlive);
   foreach(var process in additionalOwnedChildren)Add(process,process.ProcessId==Environment.ProcessId);
   var roots=backendScope.Processes.Where(p=>Path.GetFileName(p.ExecutablePath).Equals("postgres.exe",StringComparison.OrdinalIgnoreCase)).ToArray();
   if(roots.Length>1)throw new SupervisionException("SUPERVISION.NORMAL_POSTMASTER_AMBIGUOUS");
   if(roots.Length==1)
   {
    var root=roots[0];var tree=ReadTree(Bound);if(!tree.ContainsKey(root.ProcessId))throw new SupervisionException("SUPERVISION.POSTMASTER_SNAPSHOT_ABSENT");
    var pending=new Queue<(int Pid,int Depth,long Started)>();pending.Enqueue((root.ProcessId,0,root.StartedUtcTicks));var visited=new HashSet<int>{root.ProcessId};
    while(pending.TryDequeue(out var parent))
    {
     var candidates=tree.Values.Where(p=>p.Parent==parent.Pid).ToArray();if(candidates.Length==0)continue;
     var observedParent=ReadLive(parent.Pid)??throw new SupervisionException("SUPERVISION.PG_PARENT_NOT_OBSERVED:"+JsonSerializer.Serialize(new{ObservedParentPid=parent.Pid,ExpectedParentStartedUtcTicks=parent.Started,ExpectedParentImage=root.ExecutablePath}));
     foreach(var child in candidates)
     {
      Bound();if(ReadLive(child.Pid) is not{} live)continue;
      bool included;NormalAuditProcessMembershipDiagnostic diagnostic;
      try{included=QualifyDescendant(new(parent.Pid,parent.Started,root.ExecutablePath,root.ExecutableSha256),observedParent,child.Pid,child.Parent,child.Image,live,out diagnostic);}catch(SupervisionException){var rejected=new NormalAuditProcessMembershipDiagnostic("RejectedPgDescendantIdentity",parent.Pid,observedParent.Started,observedParent.Image,child.Pid,live.Started,live.Image,child.Parent,child.Image);if(membershipDiagnostics.Count<128&&!membershipDiagnostics.Contains(rejected))membershipDiagnostics.Add(rejected);throw;}
      if(!included){if(!membershipDiagnostics.Contains(diagnostic)){if(membershipDiagnostics.Count>=128)throw new SupervisionException("SUPERVISION.PG_MEMBERSHIP_DIAGNOSTIC_BOUND");membershipDiagnostics.Add(diagnostic);}continue;}
      if(!visited.Add(child.Pid))throw new SupervisionException("SUPERVISION.PG_PROCESS_CYCLE");if(parent.Depth>=MaximumTreeDepth)throw new SupervisionException("SUPERVISION.PG_PROCESS_DEPTH");
      if(pgParents.TryGetValue(child.Pid,out var oldParent)&&oldParent!=parent.Pid)throw new SupervisionException("SUPERVISION.PG_PARENT_CHAIN_CHANGED");if(pgParents.Count>=256&&!pgParents.ContainsKey(child.Pid))throw new SupervisionException("SUPERVISION.PG_PARENT_HISTORY_BOUND");pgParents[child.Pid]=parent.Pid;
      Add(new(child.Pid,live.Started,root.ExecutablePath,root.ExecutableSha256),false);pending.Enqueue((child.Pid,parent.Depth+1,live.Started));
     }
    }
   }
   foreach(var pin in identities.Values.ToArray())if(ReadLive(pin.ProcessId) is{} live){RequireExactKernelIdentity(pin,live);if(!result.ContainsKey(pin.ProcessId))throw new SupervisionException("SUPERVISION.LIVE_PROCESS_LOST_OWNERSHIP_CHAIN");}
   Bound();return result.Values.ToArray();
  }
 }
 public static bool QualifyDescendant(WorkerProcessIdentity expectedParent,(long Started,string Image) observedParent,int childPid,int snapshotParent,string snapshotImage,(long Started,string Image) child,out NormalAuditProcessMembershipDiagnostic diagnostic)
 {diagnostic=new("ObservedPgDescendant",expectedParent.ProcessId,observedParent.Started,observedParent.Image,childPid,child.Started,child.Image,snapshotParent,snapshotImage);if(expectedParent.ProcessStartedUtcTicks!=observedParent.Started||!SamePath(expectedParent.ExecutablePath,observedParent.Image)||snapshotParent!=expectedParent.ProcessId)throw new SupervisionException("SUPERVISION.PG_PARENT_IDENTITY:"+JsonSerializer.Serialize(diagnostic));if(child.Started<observedParent.Started){diagnostic=diagnostic with{Classification="ExcludedStalePpid_ChildPredatesCurrentParent"};return false;}if(!SamePath(child.Image,expectedParent.ExecutablePath)||!snapshotImage.Equals(Path.GetFileName(expectedParent.ExecutablePath),StringComparison.OrdinalIgnoreCase))throw new SupervisionException("SUPERVISION.PG_DESCENDANT_IDENTITY:"+JsonSerializer.Serialize(diagnostic));return true;}
 static bool SamePath(string a,string b)=>Path.GetFullPath(a).Equals(Path.GetFullPath(b),StringComparison.OrdinalIgnoreCase);
 internal sealed record TreeEntry(int Pid,int Parent,string Image);
 public void Dispose(){lock(gate){if(disposed)return;disposed=true;foreach(var image in images.Values)image.Handle.Dispose();images.Clear();}}
        internal static Dictionary<int, TreeEntry> ReadTree(Action bound)
        {
            using var snapshot = CreateToolhelp32Snapshot(2, 0);
            if (snapshot.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error(), "Process snapshot failed");
            var result = new Dictionary<int, TreeEntry>(); var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf<ProcessEntry>() };
            if (!Process32First(snapshot, ref entry)) { if (Marshal.GetLastWin32Error() != 18) throw new Win32Exception(Marshal.GetLastWin32Error(), "Process snapshot read failed"); return result; }
            do {
                bound(); if (result.Count >= MaximumSnapshotProcesses) throw new SupervisionException("SUPERVISION.GLOBAL_PROCESS_SCAN_BOUND");
                var id = checked((int)entry.Pid); if (!result.TryAdd(id, new(id, checked((int)entry.ParentPid), entry.Image))) throw new SupervisionException("SUPERVISION.PROCESS_SNAPSHOT_DUPLICATE");
                entry.Size = (uint)Marshal.SizeOf<ProcessEntry>();
            } while (Process32Next(snapshot, ref entry));
            if (Marshal.GetLastWin32Error() != 18) throw new Win32Exception(Marshal.GetLastWin32Error(), "Process snapshot continuation failed");
            return result;
        }
        internal static void RequireExactKernelIdentity(WorkerProcessIdentity pin, (long Started, string Image) live)
        {
            if (live.Started != pin.ProcessStartedUtcTicks || !SamePath(live.Image, pin.ExecutablePath)) throw new SupervisionException("SUPERVISION.LIVE_PROCESS_IDENTITY_REUSED");
        }
        internal static (long Started, string Image)? ReadLive(int pid)
        {
            using var process = OpenProcess(0x1000, false, pid);
            if (process.IsInvalid) {
                var error = Marshal.GetLastWin32Error();
                if (error is 87 or 1168) return null;
                throw new Win32Exception(error, "Process identity could not be authenticated");
            }
            if (!GetExitCodeProcess(process, out var status)) throw new Win32Exception(Marshal.GetLastWin32Error(), "Process exit state unavailable");
            if (status != 259) return null;
            if (!GetProcessTimes(process, out var created, out _, out _, out _)) throw new Win32Exception(Marshal.GetLastWin32Error(), "Process creation time unavailable");
            var text = new StringBuilder(32768); var capacity = (uint)text.Capacity;
            if (!QueryFullProcessImageName(process, 0, text, ref capacity)) {
                var error = Marshal.GetLastWin32Error();
                if (GetExitCodeProcess(process, out status) && status != 259) return null;
                throw new Win32Exception(error, "Process image unavailable");
            }
            var fileTime = checked(((long)created.High << 32) | created.Low);
            return (DateTime.FromFileTimeUtc(fileTime).Ticks, Path.GetFullPath(text.ToString()));
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct ProcessEntry {
            public uint Size, Usage, Pid; public nuint DefaultHeap; public uint ModuleId, Threads, ParentPid; public int BasePriority; public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Image;
        }
        [StructLayout(LayoutKind.Sequential)] struct FileTime { public uint Low, High; }
        [DllImport("kernel32.dll", SetLastError = true)] static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags, uint pid);
        [DllImport("kernel32.dll", EntryPoint = "Process32FirstW", CharSet = CharSet.Unicode, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] static extern bool Process32First(SafeFileHandle snapshot, ref ProcessEntry entry);
        [DllImport("kernel32.dll", EntryPoint = "Process32NextW", CharSet = CharSet.Unicode, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] static extern bool Process32Next(SafeFileHandle snapshot, ref ProcessEntry entry);
        [DllImport("kernel32.dll", SetLastError = true)] static extern SafeFileHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int pid);
        [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] static extern bool GetExitCodeProcess(SafeFileHandle process, out uint exitCode);
        [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] static extern bool GetProcessTimes(SafeFileHandle process, out FileTime created, out FileTime exited, out FileTime kernel, out FileTime user);
        [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] static extern bool QueryFullProcessImageName(SafeFileHandle process, uint flags, StringBuilder image, ref uint size);
}
