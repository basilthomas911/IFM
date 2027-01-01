using System.Collections.Immutable;
namespace TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
public sealed record SnapshotPhysicalPhase(string Name,long ElapsedNanoseconds,string Outcome);
/// <summary>Separate physical monotonic observations; UTC stamps never serve as duration measurements.</summary>
public sealed class SnapshotPhysicalObservations(TimeProvider physical,int maximumPhases)
{
 readonly object gate=new();readonly List<SnapshotPhysicalPhase> phases=[];
 public IDisposable Measure(string name)=>new Lease(this,name,physical.GetTimestamp());
 sealed class Lease(SnapshotPhysicalObservations owner,string name,long start):IDisposable
 {
  int disposed;public void Dispose(){if(Interlocked.Exchange(ref disposed,1)!=0)return;var elapsed=physical(owner).GetElapsedTime(start);owner.Add(new(name,checked(elapsed.Ticks*100),"ObservedEnd"));}
  static TimeProvider physical(SnapshotPhysicalObservations owner)=>owner.Clock;
 }
 TimeProvider Clock=>physical;
 void Add(SnapshotPhysicalPhase value){lock(gate){if(maximumPhases is <1 or >128||phases.Count>=maximumPhases)throw new InvalidOperationException("SNAPSHOT.PERFORMANCE.PHASE_BOUND");phases.Add(value);}}
 public ImmutableArray<SnapshotPhysicalPhase> Snapshot(){lock(gate)return phases.ToImmutableArray();}
}
