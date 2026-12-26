using System.Diagnostics;
using System.Runtime.InteropServices;
namespace TomasAI.IFM.Application.Backtesting.CaseSupervision;
public sealed record PhaseMetrics(string Phase,TimeSpan Wall,TimeSpan ProcessCpu,long ProcessAllocatedBytes,long ReadBytes,long WrittenBytes,long? ProcessReadBytes=null,long? ProcessWrittenBytes=null);
public sealed record CacheMetrics(long Hits,long Misses,long HistoricalCalculations,long VerifiedBytes);
/// <summary>Process totals are labelled as such; concurrent effects are not misattributed as thread-local measures.</summary>
public sealed class SupervisionMetrics:IDisposable
{
 readonly object gate=new();readonly TimeProvider time;readonly Dictionary<string,PhaseMetrics> completed=new(StringComparer.Ordinal);readonly Process process=Process.GetCurrentProcess();
 long? processReadStart,processWriteStart;PhaseMetrics[]? stopped;string phase="Validation";long start,allocation,reads,writes,readStart,writeStart;TimeSpan cpu;long hits,misses,calculations,verified;
 public SupervisionMetrics(TimeProvider? clock=null){time=clock??TimeProvider.System;Capture();}
 void Capture(){start=time.GetTimestamp();allocation=GC.GetTotalAllocatedBytes(false);cpu=process.TotalProcessorTime;readStart=reads;writeStart=writes;(processReadStart,processWriteStart)=ReadProcessIo();}
 PhaseMetrics Current(){var io=ReadProcessIo();return new(phase,time.GetElapsedTime(start),process.TotalProcessorTime-cpu,Math.Max(0,GC.GetTotalAllocatedBytes(false)-allocation),reads-readStart,writes-writeStart,io.Read-processReadStart,io.Write-processWriteStart);}
 (long? Read,long? Write) ReadProcessIo(){if(!OperatingSystem.IsWindows()||!GetProcessIoCounters(process.Handle,out var io))return(null,null);return(checked((long)io.ReadTransferCount),checked((long)io.WriteTransferCount));}
 [StructLayout(LayoutKind.Sequential)]struct IoCounters{public ulong ReadOperationCount,WriteOperationCount,OtherOperationCount,ReadTransferCount,WriteTransferCount,OtherTransferCount;}
 [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]static extern bool GetProcessIoCounters(IntPtr process,out IoCounters counters);
 public void EnterPhase(string name)
 {lock(gate){if(name.Length is <1 or >128||completed.Count>=32&&!completed.ContainsKey(name))throw new SupervisionException("SUPERVISION.METRICS_PHASE_BOUND");var current=Current();if(completed.TryGetValue(phase,out var prior))current=current with{Wall=current.Wall+prior.Wall,ProcessCpu=current.ProcessCpu+prior.ProcessCpu,ProcessAllocatedBytes=checked(current.ProcessAllocatedBytes+prior.ProcessAllocatedBytes),ReadBytes=checked(current.ReadBytes+prior.ReadBytes),WrittenBytes=checked(current.WrittenBytes+prior.WrittenBytes),ProcessReadBytes=current.ProcessReadBytes+prior.ProcessReadBytes,ProcessWrittenBytes=current.ProcessWrittenBytes+prior.ProcessWrittenBytes};completed[phase]=current;phase=name;Capture();}}
 public long CurrentPrivateMemoryBytes{get{lock(gate){process.Refresh();return process.PrivateMemorySize64;}}}
 public void RecordIo(long readBytes,long writtenBytes){if(readBytes<0||writtenBytes<0)throw new SupervisionException("SUPERVISION.METRICS_IO");lock(gate){reads=checked(reads+readBytes);writes=checked(writes+writtenBytes);}}
 public void RecordCache(bool hit,long historicalCalculations,long verifiedBytes){if(historicalCalculations<0||verifiedBytes<0)throw new SupervisionException("SUPERVISION.METRICS_CACHE");lock(gate){if(hit)hits++;else misses++;calculations=checked(calculations+historicalCalculations);verified=checked(verified+verifiedBytes);}}
 public PhaseMetrics[] Phases(){lock(gate)return stopped??completed.Values.Append(Current()).ToArray();}public CacheMetrics Cache(){lock(gate)return new(hits,misses,calculations,verified);}
 public void Dispose(){lock(gate){if(stopped is not null)return;stopped=completed.Values.Append(Current()).ToArray();process.Dispose();}}
}
/// <summary>Normal console display retention only. Source, financial and diagnostic originals belong in immutable evidence.</summary>
public sealed class BoundedConsoleRetention
{
 readonly Queue<string> lines=[];readonly int max;readonly long byteLimit;long bytes;public long EvictedDisplayLines{get;private set;}
 public BoundedConsoleRetention(SupervisionProfile profile){max=profile.ConsoleLines;byteLimit=profile.ResponseBytes;}
 public void Append(string line){var n=System.Text.Encoding.UTF8.GetByteCount(line);if(n>byteLimit)throw new SupervisionException("SUPERVISION.CONSOLE_LINE_BYTES");lock(lines){while(lines.Count>=max||bytes>byteLimit-n){bytes-=System.Text.Encoding.UTF8.GetByteCount(lines.Dequeue());EvictedDisplayLines++;}lines.Enqueue(line);bytes+=n;}}
 public string[] Snapshot(){lock(lines)return lines.ToArray();}
}
public sealed record FixturePreparationIdentity(Guid OperationId,string InputSha256,DateTimeOffset StartedAtUtc,int BudgetSeconds);
public sealed class FixturePreparationBudget
{
 readonly TimeProvider time;public FixturePreparationIdentity Identity{get;}public Task? PhysicalEffect{get;private set;}
 public FixturePreparationBudget(FixturePreparationIdentity identity,TimeProvider? physicalTime=null){if(identity.OperationId==Guid.Empty||identity.InputSha256.Length!=64||!identity.InputSha256.All(char.IsAsciiHexDigitLower)||identity.BudgetSeconds<=0)throw new SupervisionException("SUPERVISION.FIXTURE_IDENTITY");Identity=identity;time=physicalTime??TimeProvider.System;}
 public async Task<T> RunAsync<T>(Func<CancellationToken,Task<T>> preparation,CancellationToken token=default)
 {if(PhysicalEffect is not null)throw new SupervisionException("SUPERVISION.FIXTURE_ALREADY_STARTED");var remaining=Identity.StartedAtUtc.AddSeconds(Identity.BudgetSeconds)-time.GetUtcNow();if(remaining<=TimeSpan.Zero)throw new SupervisionException("SUPERVISION.FIXTURE_TIMEOUT");using var linked=CancellationTokenSource.CreateLinkedTokenSource(token);var actual=preparation(linked.Token);PhysicalEffect=actual;try{return await actual.WaitAsync(remaining,time,token).ConfigureAwait(false);}catch(TimeoutException){linked.Cancel();throw new SupervisionException("SUPERVISION.FIXTURE_TIMEOUT");}}
}
