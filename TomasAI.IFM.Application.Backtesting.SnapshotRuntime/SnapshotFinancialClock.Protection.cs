namespace TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
public sealed partial class SnapshotFinancialClock
{
 bool effectsJoined;long joinedAtNs,protectionRevision;
 void MarkOwnedEffectsJoined(){lock(gate){joinedAtNs=clock.ScenarioNs;effectsJoined=true;}}
 public ProtectionLease AcquireProtectionLease(Guid runId,Guid generation)
 {
  lock(gate){RequireProtection(runId,generation,null,null,null);return new(this,runId,generation,ReplayFrameId!.Value,clock.ScenarioNs,protectionRevision);}
 }
 void RequireProtection(Guid runId,Guid generation,Guid? expectedFrame,long? expectedNs,long? expectedRevision)
 {
  ObjectDisposedException.ThrowIf(disposed||lifetime.IsCancellationRequested,this);
  if(runId!=RunId||generation!=Generation||ReplayFrameId is not{} current||expectedFrame is{} frameId&&frameId!=current||expectedNs is{} at&&at!=clock.ScenarioNs||expectedRevision is{} revision&&revision!=protectionRevision||failure is not null||advancing||!effectsJoined||joinedAtNs!=clock.ScenarioNs||timers.Count==0)
   throw new InvalidOperationException("SNAPSHOT.FINANCIAL_CLOCK.PROTECTION_OWNER_NOT_CURRENT_OR_JOINED");
 }
 public sealed class ProtectionLease(SnapshotFinancialClock owner,Guid run,Guid generation,Guid frame,long at,long revision):IDisposable
 {
  bool disposed;public TimeProvider Clock=>owner;public string ClockDomain=>owner.ClockDomainId;
  public int MaximumRegistrations=>owner.limits.MaximumRegistrations;public int MaximumCallbacksPerAdvance=>owner.limits.MaximumCallbacksPerAdvance;
  public void RequireCurrent(){lock(owner.gate){ObjectDisposedException.ThrowIf(disposed,this);owner.RequireProtection(run,generation,frame,at,revision);}}
  public void Dispose(){lock(owner.gate)disposed=true;}
 }
}
