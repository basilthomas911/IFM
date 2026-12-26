using System.Diagnostics;
using System.Runtime.CompilerServices;
[assembly:InternalsVisibleTo("TomasAI.IFM.Application.Backtesting.CaseSupervision.UnitTests")]
namespace TomasAI.IFM.Application.Backtesting.CaseSupervision;
[method:System.Text.Json.Serialization.JsonConstructor]
public sealed record OwnedProcessIdentity(int Pid,long StartedUtcTicks,bool RequiredAlive=true){public OwnedProcessIdentity(int pid,long ticks):this(pid,ticks,true){}}
public sealed record DiskEstimate(long StagingBytes,long MutableBytes,long OriginalBytes,long TemporaryBytes,long IndexAndCompressionScratchBytes)
{public long Total=>checked(StagingBytes+MutableBytes+OriginalBytes+TemporaryBytes+IndexAndCompressionScratchBytes);}
public sealed record PhysicalResourceSample(DateTimeOffset AtUtc,long PrivateMemoryBytes,long DiskBytes,long OriginalBytes,long TemporaryBytes,long AvailableBytes,TimeSpan ProcessCpuTime,int Files,int ScanAttempts=1,TimeSpan ObservationDuration=default);
public enum ResourceDiskKind{Staging,Mutable,Originals,Temporary,Scratch}
public sealed record OwnedDiskScope(string Path,ResourceDiskKind Kind);
public sealed record ResourceScanBounds(int MaximumEntries=100000,int MaximumDepth=64,TimeSpan? MaximumDuration=null);
public sealed class ResourceWatchdog
{
 readonly AttemptSupervisor owner;readonly ResourceScanBounds bounds;readonly Action<string>? beforeStat;readonly TimeSpan duration;public DiskEstimate? LastEstimate{get;private set;}public PhysicalResourceSample? LastSample{get;private set;}public long SampleFailures{get;private set;}
 public ResourceWatchdog(AttemptSupervisor supervisor):this(supervisor,new(),null){}
 public ResourceWatchdog(AttemptSupervisor supervisor,ResourceScanBounds bounds):this(supervisor,bounds,null){}
 internal ResourceWatchdog(AttemptSupervisor supervisor,ResourceScanBounds bounds,Action<string>? beforeStat){owner=supervisor;this.bounds=bounds;this.beforeStat=beforeStat;duration=bounds.MaximumDuration??TimeSpan.FromSeconds(Math.Min(5,owner.Profile.IoSeconds));if(bounds.MaximumEntries is <1 or >100000||bounds.MaximumDepth is <1 or >64||duration<=TimeSpan.Zero||duration>TimeSpan.FromSeconds(Math.Min(5,owner.Profile.IoSeconds)))throw new SupervisionException("SUPERVISION.SCAN_BOUNDS");}
 public IDisposable BeginMonitoring(OwnedProcessIdentity identity,string staging,string mutable,string originals,string temporary,string scratch,Func<long>? remainingMandatoryOriginalBytes=null,TimeProvider? physicalTime=null)=>StartMonitor(()=>Sample(identity,staging,mutable,originals,temporary,scratch,remainingMandatoryOriginalBytes?.Invoke()??0),physicalTime);
 public IDisposable BeginMonitoringResources(Func<(IReadOnlyList<OwnedProcessIdentity> Processes,IReadOnlyList<OwnedDiskScope> Disks,long RemainingOriginalBytes)> scope,TimeProvider? physicalTime=null)=>StartMonitor(()=>{var value=scope();return SampleResources(value.Processes,value.Disks,value.RemainingOriginalBytes);},physicalTime);
 IDisposable StartMonitor(Func<PhysicalResourceSample> sample,TimeProvider? physicalTime)=>new MonitorLease(this,sample,physicalTime??TimeProvider.System);
 sealed class MonitorLease:IDisposable,IAsyncDisposable
 {
  readonly object gate=new();readonly ResourceWatchdog watch;readonly Func<PhysicalResourceSample> sample;readonly TimeProvider time;ITimer? timer;bool disposed,busy;Task activeSample=Task.CompletedTask;
  public MonitorLease(ResourceWatchdog watch,Func<PhysicalResourceSample> sample,TimeProvider time){this.watch=watch;this.sample=sample;this.time=time;timer=time.CreateTimer(_=>Tick(),null,TimeSpan.Zero,TimeSpan.FromSeconds(1));}
  void Tick(){var physical=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);lock(gate){if(disposed||busy)return;busy=true;try{watch.owner.TrackExpectedWait(physical.Task);activeSample=physical.Task;}catch{busy=false;return;}}
   using var deadline=time.CreateTimer(_=>watch.owner.FailResource("SUPERVISION.RESOURCE_OBSERVATION_TIMEOUT"),null,watch.duration,Timeout.InfiniteTimeSpan);
   try{watch.LastSample=sample();}catch(Exception e){watch.SampleFailures++;watch.owner.FailResource(e is SupervisionException s?s.Code:"SUPERVISION.RESOURCE_OBSERVATION_FAILED:"+e.GetType().Name);}finally{lock(gate)busy=false;physical.TrySetResult();}}
  public void Dispose(){lock(gate)disposed=true;timer?.Dispose();}
  public async ValueTask DisposeAsync(){Dispose();Task actual;lock(gate)actual=activeSample;await actual.ConfigureAwait(false);}
 }
 public void Preflight(DiskEstimate estimate,string volumePath)
 {
  if(new[]{estimate.StagingBytes,estimate.MutableBytes,estimate.OriginalBytes,estimate.TemporaryBytes,estimate.IndexAndCompressionScratchBytes}.Any(x=>x<0))throw new SupervisionException("SUPERVISION.DISK_ESTIMATE");
  LastEstimate=estimate;var available=new DriveInfo(Path.GetPathRoot(Path.GetFullPath(volumePath))!).AvailableFreeSpace;
  if(estimate.Total>owner.Profile.DiskBytes||estimate.OriginalBytes>owner.Profile.OriginalRetentionBytes||estimate.TemporaryBytes+estimate.IndexAndCompressionScratchBytes>owner.Profile.TemporaryBytes||estimate.Total>available-owner.Profile.FreeSpaceReserveBytes)Reject("SUPERVISION.DISK_PREFLIGHT");
 }
 public PhysicalResourceSample Sample(OwnedProcessIdentity identity,string staging,string mutable,string originals,string temporary,string scratch,long remainingMandatoryOriginalBytes=0)=>SampleResources(new[]{identity},new[]{new OwnedDiskScope(staging,ResourceDiskKind.Staging),new OwnedDiskScope(mutable,ResourceDiskKind.Mutable),new OwnedDiskScope(originals,ResourceDiskKind.Originals),new OwnedDiskScope(temporary,ResourceDiskKind.Temporary),new OwnedDiskScope(scratch,ResourceDiskKind.Scratch)},remainingMandatoryOriginalBytes);
 public PhysicalResourceSample SampleResources(IReadOnlyList<OwnedProcessIdentity> processes,IReadOnlyList<OwnedDiskScope> scopes,long remainingMandatoryOriginalBytes=0)
 {
  var watch=Stopwatch.StartNew();var roots=scopes.Select(s=>Path.GetFullPath(s.Path)).ToArray();
  if(scopes.Count is <1 or >64||scopes.Any(s=>!Enum.IsDefined(s.Kind))||processes.Count is <1 or >64)Reject("SUPERVISION.RESOURCE_ROSTER_BOUND");
  foreach(var root in roots)for(string? ancestor=root;ancestor is not null;ancestor=Path.GetDirectoryName(ancestor))if((File.Exists(ancestor)||Directory.Exists(ancestor))&&(File.GetAttributes(ancestor)&FileAttributes.ReparsePoint)!=0)throw new SupervisionException("SUPERVISION.DISK_REPARSE");
  if(roots.Distinct(OperatingSystem.IsWindows()?StringComparer.OrdinalIgnoreCase:StringComparer.Ordinal).Count()!=roots.Length)throw new SupervisionException("SUPERVISION.DISK_ROOT_DUPLICATE");
  if(roots.Any(r=>!Path.GetPathRoot(r)!.Equals(Path.GetPathRoot(roots[0]),OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal)))throw new SupervisionException("SUPERVISION.MULTIVOLUME_PROFILE_REQUIRED");
  if(processes.GroupBy(p=>p.Pid).Any(g=>g.Select(p=>p.StartedUtcTicks).Distinct().Count()>1))Reject("SUPERVISION.PROCESS_IDENTITY");
  long memory=0;TimeSpan cpu=TimeSpan.Zero;foreach(var identity in processes.DistinctBy(p=>p.Pid)){try{using var process=Process.GetProcessById(identity.Pid);if(process.StartTime.ToUniversalTime().Ticks!=identity.StartedUtcTicks){if(!identity.RequiredAlive)continue;Reject("SUPERVISION.PROCESS_IDENTITY");}process.Refresh();memory=checked(memory+process.PrivateMemorySize64);cpu+=process.TotalProcessorTime;}catch(ArgumentException)when(!identity.RequiredAlive){}catch(InvalidOperationException)when(!identity.RequiredAlive){}}
  int count=0,entries=0,attempt=0;long[] sizes=[];
  void Bound(int depth){if(++entries>bounds.MaximumEntries||depth>bounds.MaximumDepth||watch.Elapsed>duration)Reject("SUPERVISION.DISK_SCAN_BOUND");}
  while(true){attempt++;count=0;sizes=new long[roots.Length];var directories=new Stack<(string Path,int Depth)>(roots.Where(r=>!roots.Any(parent=>parent!=r&&Inside(r,parent))).Select(r=>(r,0)));
   try{while(directories.Count>0){var (dir,depth)=directories.Pop();Bound(depth);if(File.Exists(dir)){Bound(depth);var index=Enumerable.Range(0,roots.Length).Where(i=>Inside(dir,roots[i])).OrderByDescending(i=>roots[i].Length).First();sizes[index]=checked(sizes[index]+new FileInfo(dir).Length);count++;continue;}if(!Directory.Exists(dir))continue;if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)Reject("SUPERVISION.DISK_REPARSE");foreach(var f in Directory.EnumerateFiles(dir)){Bound(depth+1);beforeStat?.Invoke(f);if((File.GetAttributes(f)&FileAttributes.ReparsePoint)!=0)Reject("SUPERVISION.DISK_REPARSE");var category=Enumerable.Range(0,roots.Length).Where(i=>Inside(f,roots[i])).OrderByDescending(i=>roots[i].Length).First();sizes[category]=checked(sizes[category]+new FileInfo(f).Length);count++;}foreach(var child in Directory.EnumerateDirectories(dir))directories.Push((child,depth+1));}break;}
   catch(IOException e)when(e is FileNotFoundException or DirectoryNotFoundException){if(attempt>=3||watch.Elapsed>duration)Reject("SUPERVISION.DISK_SNAPSHOT_UNSTABLE");}
  }
  var total=sizes.Aggregate(0L,(a,b)=>checked(a+b));var free=new DriveInfo(Path.GetPathRoot(roots[0])!).AvailableFreeSpace;
  if(memory>owner.Profile.ProcessMemoryBytes)Reject("SUPERVISION.PROCESS_MEMORY");
  if(total>owner.Profile.DiskBytes||Enumerable.Range(0,scopes.Count).Where(i=>scopes[i].Kind==ResourceDiskKind.Originals).Sum(i=>sizes[i])>owner.Profile.OriginalRetentionBytes||Enumerable.Range(0,scopes.Count).Where(i=>scopes[i].Kind is ResourceDiskKind.Temporary or ResourceDiskKind.Scratch).Sum(i=>sizes[i])>owner.Profile.TemporaryBytes||remainingMandatoryOriginalBytes<0||free-owner.Profile.FreeSpaceReserveBytes<remainingMandatoryOriginalBytes)Reject("SUPERVISION.DISK_EXHAUSTED");
  if(watch.Elapsed>duration)Reject("SUPERVISION.DISK_SCAN_BOUND");return new(DateTimeOffset.UtcNow,memory,total,Enumerable.Range(0,scopes.Count).Where(i=>scopes[i].Kind==ResourceDiskKind.Originals).Sum(i=>sizes[i]),Enumerable.Range(0,scopes.Count).Where(i=>scopes[i].Kind is ResourceDiskKind.Temporary or ResourceDiskKind.Scratch).Sum(i=>sizes[i]),free,cpu,count,attempt,watch.Elapsed);
 }
 static bool Inside(string a,string b)=>a.Equals(b,StringComparison.OrdinalIgnoreCase)||a.StartsWith(Path.TrimEndingDirectorySeparator(b)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
 void Reject(string code){owner.FailResource(code);throw new SupervisionException(code);}
}
