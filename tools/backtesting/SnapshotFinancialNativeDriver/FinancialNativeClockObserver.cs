using Ifm.SnapshotFinancialComposition;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
namespace Ifm.SnapshotFinancialNativeDriver;

/// <summary>The owning adapter must reserve original established-source physical work before starting
/// its callback. This is an infrastructure port, not an entry/readiness/financial permission.</summary>
public interface IFinancialNativePhysicalEffects
{
 ValueTask<T> RunNativeRpcAsync<T>(Func<CancellationToken,Task<T>> actualOperation,CancellationToken cancellation);
}
/// <summary>Confirms genuine native CLOCK before managed financial timers. Never acknowledges INPUT.</summary>
public sealed class FinancialNativeClockObserver:ISnapshotFinancialNativeClockObserver
{
 FinancialNativeSourceOwners? sources;readonly AttemptSupervisor? earlyOwner;readonly IReplayMarketEpoch actual;readonly IFinancialNativePhysicalEffects effects;
 long? confirmedNs;
 public SnapshotFinancialClock OriginalClock{get;}
 public Guid RunId=>OriginalClock.RunId!.Value;
 public Guid WorkerGeneration=>OriginalClock.Generation!.Value;
 public long? LastConfirmedOriginalNs=>confirmedNs;
 public FinancialNativeClockObserver(SnapshotFinancialClock clock,FinancialNativeSourceOwners sources,IReplayMarketEpoch actual,IFinancialNativePhysicalEffects effects)
 {
  ArgumentNullException.ThrowIfNull(effects);sources.RequireActualClock(clock);sources.RequireActualNativeOwner(actual);
  if(actual.Generation!=clock.Generation)throw new InvalidDataException("FINANCIAL.NATIVE.CLOCK_GENERATION");
  OriginalClock=clock;this.sources=sources;this.actual=actual;this.effects=effects;
 }
 public FinancialNativeClockObserver(SnapshotFinancialClock clock,IReplayMarketEpoch actual,AttemptSupervisor originalOwner,IFinancialNativePhysicalEffects effects)
 {
  ArgumentNullException.ThrowIfNull(clock);ArgumentNullException.ThrowIfNull(actual);ArgumentNullException.ThrowIfNull(effects);
  originalOwner.RequireAdmission();
  if(clock.RunId!=originalOwner.Identity.RunId||clock.Generation is null||actual.Generation!=clock.Generation)throw new InvalidDataException("FINANCIAL.NATIVE.EARLY_CLOCK_ORIGINAL_OWNER_REQUIRED");
  OriginalClock=clock;this.actual=actual;this.effects=effects;earlyOwner=originalOwner;
 }
 public void RequireLaterSourceBinding(FinancialNativeSourceOwners actualSources,IReplayMarketEpoch actualNative,AttemptSupervisor originalOwner,IFinancialNativePhysicalEffects? expectedEffects=null)
 {
  if(expectedEffects is not null&&!ReferenceEquals(effects,expectedEffects))throw new InvalidDataException("FINANCIAL.NATIVE.EARLY_OBSERVER_PHYSICAL_OWNER_REPLACED");
  if(!ReferenceEquals(actual,actualNative)||earlyOwner is not null&&!ReferenceEquals(earlyOwner,originalOwner)||sources is not null&&!ReferenceEquals(sources,actualSources))throw new InvalidDataException("FINANCIAL.NATIVE.EARLY_OBSERVER_OWNER_REPLACED");
  actualSources.RequireActualClock(OriginalClock);actualSources.RequireActualNativeOwner(actualNative);
  if(actualSources.ObservedEpoch.HasUnconfirmedFrame||originalOwner.Identity.RunId!=RunId)throw new InvalidDataException("FINANCIAL.NATIVE.EARLY_OBSERVER_PENDING_OR_FOREIGN");
  OriginalClock.RequireOriginalNativeClockObserver(this);sources=actualSources;
 }
 public async ValueTask SynchronizeClockBeforeInstantAsync(long originalNanoseconds,CancellationToken cancellation)
 {
  cancellation.ThrowIfCancellationRequested();var sources=this.sources??throw new InvalidOperationException("FINANCIAL.NATIVE.ACTUAL_SOURCE_BINDING_REQUIRED_BEFORE_CLOCK");sources.RequireActualClock(OriginalClock);sources.RequireActualNativeOwner(actual);
  if(sources.ObservedEpoch.HasUnconfirmedFrame||originalNanoseconds<OriginalClock.GetTimestamp()||confirmedNs is {} prior&&originalNanoseconds<prior)
   throw new InvalidOperationException("FINANCIAL.NATIVE.CLOCK_PENDING_INPUT_OR_REGRESSION");
  await effects.RunNativeRpcAsync(ct=>Task.Run(()=>{ct.ThrowIfCancellationRequested();sources.NativeEpoch.AdvanceClock(ReplayInputMerge.ClockInstant(originalNanoseconds));ct.ThrowIfCancellationRequested();return true;},ct),cancellation).ConfigureAwait(false);
  cancellation.ThrowIfCancellationRequested();confirmedNs=originalNanoseconds;
 }
}
