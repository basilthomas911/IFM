using Ifm.SnapshotPreparedHistoryOwner;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotPreparationController;
/// <summary>Exact external original-file accounting across volumes; no copying or unrelated directory scans.</summary>
public sealed class PreparationSourceResourceMonitor
{
 readonly ResourceWatchdog actual;readonly AttemptSupervisor owner;readonly PreparedReadOnlySourceRecipe sources;readonly WorkerPinnedFile[] additional;
 public PreparationSourceResourceMonitor(AttemptSupervisor owner,PreparedReadOnlySourceRecipe sources,IEnumerable<WorkerPinnedFile> additional){PreparedReadOnlySourceScope.Validate(sources);this.owner=owner;this.sources=sources with{Files=sources.Files.ToArray()};this.additional=additional.DistinctBy(p=>Path.GetFullPath(p.Path),StringComparer.OrdinalIgnoreCase).ToArray();if(this.additional.Length>4096||this.additional.Any(p=>p.Bytes<1||!Path.IsPathFullyQualified(p.Path)))throw new InvalidDataException("PREPARATION.IMMUTABLE_MODULE_SCOPE_REQUIRED");actual=new(owner);}
 public PhysicalResourceSample? LastSample{get;private set;}public DiskEstimate? LastEstimate=>actual.LastEstimate;public long SampleFailures{get;private set;}
 public static void RequireCombined(SupervisionProfile p,long mutable,long originals,long external)
 {if(external<0||mutable<0||originals<0||checked(mutable+external)>p.DiskBytes||checked(originals+external)>p.OriginalRetentionBytes)throw new SupervisionException("PREPARATION.COMBINED_EXTERNAL_ORIGINALS_RESOURCE_BOUND");}
 public IDisposable BeginMonitoringResources(Func<(IReadOnlyList<OwnedProcessIdentity> Processes,IReadOnlyList<OwnedDiskScope> Disks,long RemainingOriginalBytes)> scope)=>new Lease(this,scope);
 sealed class Lease:IDisposable
 {
  readonly object gate=new();readonly PreparationSourceResourceMonitor monitor;readonly Func<(IReadOnlyList<OwnedProcessIdentity> Processes,IReadOnlyList<OwnedDiskScope> Disks,long RemainingOriginalBytes)> scope;ITimer? timer;bool busy,stopped;
  public Lease(PreparationSourceResourceMonitor m,Func<(IReadOnlyList<OwnedProcessIdentity>,IReadOnlyList<OwnedDiskScope>,long)> s){monitor=m;scope=s;timer=m.owner.PhysicalTime.CreateTimer(_=>Tick(),null,TimeSpan.Zero,TimeSpan.FromSeconds(1));}
  void Tick()
  {
   var done=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);lock(gate){if(stopped||busy)return;busy=true;try{monitor.owner.TrackExpectedWait(done.Task);}catch{busy=false;return;}}
   try
   {
    var budget=System.Diagnostics.Stopwatch.StartNew();long external=0;foreach(var pin in monitor.sources.Files){WorkerV2Files.RequireSafePath(pin.Path);var file=new FileInfo(pin.Path);if(file.Length!=pin.Bytes)throw new InvalidDataException("PREPARATION.EXTERNAL_ORIGINAL_LENGTH_CHANGED");external=checked(external+file.Length);if(budget.Elapsed>TimeSpan.FromSeconds(Math.Min(5,monitor.owner.Profile.IoSeconds)))throw new SupervisionException("PREPARATION.EXTERNAL_STAT_BOUND");}
    foreach(var pin in monitor.additional){WorkerV2Files.RequireSafePath(pin.Path);var file=new FileInfo(pin.Path);if(file.Length!=pin.Bytes)throw new InvalidDataException("PREPARATION.IMMUTABLE_MODULE_LENGTH_CHANGED");external=checked(external+file.Length);if(budget.Elapsed>TimeSpan.FromSeconds(Math.Min(5,monitor.owner.Profile.IoSeconds)))throw new SupervisionException("PREPARATION.EXTERNAL_STAT_BOUND");}
    var s=scope();var real=monitor.actual.SampleResources(s.Processes,s.Disks,s.RemainingOriginalBytes);RequireCombined(monitor.owner.Profile,real.DiskBytes,real.OriginalBytes,external);monitor.LastSample=real with{DiskBytes=checked(real.DiskBytes+external),OriginalBytes=checked(real.OriginalBytes+external)};
   }
   catch(Exception e){monitor.SampleFailures++;monitor.owner.FailResource("PREPARATION.ACTUAL_RESOURCE_SAMPLE_FAILED:"+e.GetType().Name);}
   finally{lock(gate)busy=false;done.TrySetResult();}
  }
  public void Dispose(){lock(gate){if(stopped)return;stopped=true;timer?.Dispose();timer=null;}}
 }
}
