using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using System.Security.Cryptography;
using TomasAI.IFM.Application.Backtesting.CaseScheduling;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace TomasAI.IFM.Application.Backtesting.Replay;
public interface IReplayDeferredDependencyWork
{
 void YieldUntil(ReplayDeferredRequirement requirement);
 void ResumeWith(ReplayDependencyReceipt receipt,ReplayCausalBarrier.Work currentRoot);
}
public sealed record ReplayNormalCausalTrace(long Ordinal,string Stage,Guid CurrentFrameId,string? CurrentRoot,MessageOrigin Origin,string DestinationOrEffect,string WireSha256);
public sealed record ReplayVerifiedSourceCoverage(string SourceId,long FromUtcNs,long ExclusiveEndUtcNs,string ArchiveSha256);
public sealed record ReplayPendingScheduledRoot(ReplayRootKey Key,bool Financial);
public sealed record ReplayOrderingBoundaryReceipt(ReplayOrderCut Cut,ReplayPendingWorkSnapshot NormalPending,ReplayPendingScheduledRoot[] Scheduled,bool FinancialReconciliationComplete);
public sealed record ReplayNativeClockReceipt(ReplayRunClockIdentity Identity,DateTimeOffset DotNetUtc,Guid NativeEpochGeneration,string NativeOwnerType,string NativeOwnerAssemblySha256,int? NativeProcessId,string Observation,long ReceiptOrdinal);
public sealed class ReplayOrderingClockProof
{internal ReplayOrderingClockProof(ReplayRunClockIdentity identity,string[] owners,ReplayNativeClockReceipt[] receipts)=>(Identity,ObservedClockOwners,NativeReceipts)=(identity,Array.AsReadOnly(owners.ToArray()),Array.AsReadOnly(receipts.ToArray()));public ReplayRunClockIdentity Identity{get;}public IReadOnlyList<string> ObservedClockOwners{get;}public IReadOnlyList<ReplayNativeClockReceipt> NativeReceipts{get;}public string Scope=>"ObservedRunClockBindingsAndNativeAdvanceAcknowledgements";public bool NormalStartupProven=>false;}
/// <summary>Run-local, explicitly pinned owner/sequence policy. It never changes the global business clock.</summary>
public sealed class ReplayOrderingRuntime
{
 readonly ReplayTimeProvider clock;readonly ReplayCausalBarrier barrier;readonly ReplayCausalWorkRegistry registry;
 readonly Dictionary<string,ReplaySourceOrdering> sources;readonly Dictionary<string,ReplayTimerOrdering> timers;
 readonly System.Runtime.CompilerServices.ConditionalWeakTable<ReplayRootKey,object> boundKeys=new();
 readonly Dictionary<string,ReplayRunClockIdentity> observedServiceClocks=new(StringComparer.Ordinal);
 readonly List<ReplayNormalCausalTrace> normalTrace=[];
 readonly Dictionary<Type,string> nativeOwnerPins=[];
 readonly List<ReplayVerifiedSourceCoverage> coverage=[];
 public ReplayOrderingBoundaryReceipt? FinalBoundary {get;private set;}
 readonly AsyncLocal<string?> creatingTimer=new();readonly List<ReplayNativeClockReceipt> receipts=[];
 readonly ReplayOrderingProfile profile;
 public ReplayOrderingProfile Profile=>profile with{Sources=profile.Sources.ToArray(),Timers=profile.Timers.ToArray()};
 public string? ProfileAuthoritySha256{get;private init;}
 public ReplaySchedulingLedger Ledger{get;}
 public TomasAI.IFM.Application.Backtesting.CaseSupervision.QueueSnapshot? PendingCausalQueue()=>registry.CapturePendingQueueUsage();
 public string PendingCausalQueueByteContract=>ReplayCausalWorkRegistry.PendingQueueByteContract;
 public ReplayBusinessScheduler? Scheduler{get;private set;}
 public bool DispatchingCausalTimers{get;internal set;}
 public ReplayRootKey? SelectedTimer{get;internal set;}
 public Guid CurrentFrame{get;internal set;}
 public ReplayOrderingRuntime(ReplayOrderingProfile profile,ReplayTimeProvider clock,ReplayCausalBarrier barrier,ReplayCausalWorkRegistry registry)
 {
  profile.Validate();registry.RequireBinding(clock,barrier);if(clock.NextTimerUtc is not null||barrier.OutstandingCount!=0)throw new InvalidOperationException("ORDER.BINDING_MUST_PRECEDE_TIMERS_AND_FRAMES");if(clock.Identity!=barrier.Identity)throw new InvalidOperationException("ORDER.CLOCK_BARRIER_IDENTITY");
  this.profile=profile with{Sources=profile.Sources.ToArray(),Timers=profile.Timers.ToArray()};this.clock=clock;this.barrier=barrier;this.registry=registry;
  Ledger=new(new(clock.Identity.RunId,clock.Identity.Generation,clock.WorkerGenerationId,clock.ClockDomainId));
  sources=profile.Sources.ToDictionary(p=>p.SourceId,StringComparer.Ordinal);timers=profile.Timers.ToDictionary(p=>p.Owner,StringComparer.Ordinal);
  if(clock.Ordering is not null||registry.Ordering is not null)throw new InvalidOperationException("ORDER.RUN_ALREADY_BOUND");clock.Ordering=this;registry.Ordering=this;
 }
 public static ReplayOrderingRuntime FromPinnedProfile(byte[] bytes,string trustedSha256,string sourcesSha256,string timerProfileSha256,ReplayTimeProvider clock,ReplayCausalBarrier barrier,ReplayCausalWorkRegistry registry)
 {if(!ReplayOrderingProfile.IsHash(trustedSha256)||Convert.ToHexStringLower(SHA256.HashData(bytes))!=trustedSha256)throw new InvalidDataException("ORDER.UNTRUSTED_PROFILE");return new(ReplayOrderingProfile.Read(bytes,sourcesSha256,timerProfileSha256),clock,barrier,registry){ProfileAuthoritySha256=trustedSha256};}
 internal void AuditNormal(string stage,MessageOrigin origin,string owner,string hash){lock(normalTrace){if(normalTrace.Count>=100000)throw new InvalidOperationException("ORDER.NORMAL_TRACE_CAPACITY");normalTrace.Add(new(normalTrace.Count+1,stage,CurrentFrame!=Guid.Empty?CurrentFrame:origin.ReplayFrameId??Guid.Empty,Ledger.CurrentRoot?.RootId,origin,owner,hash));}}
 public ReplayNormalCausalTrace[] NormalCausalTrace(){lock(normalTrace)return normalTrace.ToArray();}
 public void RequireClockOwner(string owner,TimeProvider actual){if(string.IsNullOrWhiteSpace(owner)||owner.Length>256||!ReferenceEquals(actual,clock))throw new InvalidOperationException("ORDER.FOREIGN_SERVICE_CLOCK:"+owner);lock(observedServiceClocks)observedServiceClocks[owner]=Ledger.Identity;}
 internal void AttachScheduler(ReplayBusinessScheduler value){if(Scheduler is not null&&!ReferenceEquals(Scheduler,value))throw new InvalidOperationException("ORDER.MULTIPLE_BUSINESS_SCHEDULERS");Scheduler=value;}
 public ReplayRootKey BindMarketInput(string sourceId,long availabilityNs,long recordedSequence,long ordinal)
 {if(!sources.TryGetValue(sourceId,out var source)||source.PhaseOrdinal!=ReplayRootPhase.Market)throw new InvalidDataException("ORDER.MARKET_SCHEMA_PHASE_CONTRADICTION");return BindInput(sourceId,availabilityNs,recordedSequence,ordinal);}
 public ReplayRootKey BindInput(string sourceId,long availabilityNs,long? recordedSequence,long ordinal)
 {if(!sources.TryGetValue(sourceId,out var source))throw new InvalidDataException("ORDER.UNDECLARED_RUNTIME_SOURCE:"+sourceId);var key=source.Bind(availabilityNs,recordedSequence,ordinal);boundKeys.Add(key,new object());return key;}
 public void RequireInputKey(ReplayRootKey key,string sourceId,long availableNs,long ordinal)
 {key.Validate();if(!boundKeys.TryGetValue(key,out _)||key.SourceId!=sourceId||key.AvailableAtUtcNs!=availableNs||key.RecordOrdinal!=ordinal||!sources.TryGetValue(sourceId,out var source)||source.Stage!="ReplayRoot"||key.PhaseOrdinal!=source.PhaseOrdinal||key.DeclaredSourcePriority!=source.DeclaredSourcePriority||source.SequenceContract=="SchemaRecordOrdinalAsSequence.v1"&&key.SourceSequence!=ordinal)throw new InvalidOperationException("ORDER.INPUT_KEY_NOT_BOUND_TO_THIS_RUN");}
 public string[] ObservedServiceClockOwners(){lock(observedServiceClocks)return observedServiceClocks.Keys.Order(StringComparer.Ordinal).ToArray();}
 internal void ObserveVerifiedCoverage(string sourceId,long fromNs,long toNs,string archiveSha)
 {if(!sources.TryGetValue(sourceId,out var source)||source.Stage!="ReplayRoot"||fromNs>=toNs||!ReplayOrderingProfile.IsHash(archiveSha))throw new InvalidDataException("ORDER.INVALID_VERIFIED_SOURCE_COVERAGE");lock(coverage){if(coverage.Count>=1024)throw new InvalidOperationException("ORDER.COVERAGE_CAPACITY");coverage.Add(new(sourceId,fromNs,toNs,archiveSha));}}
 internal bool CoversQuietUntil(DateTimeOffset next)
 {long current=checked((clock.GetUtcNow().UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100),target=checked((next.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100);lock(coverage){foreach(var c in coverage.OrderBy(c=>c.FromUtcNs)){if(c.FromUtcNs>current)break;current=Math.Max(current,c.ExclusiveEndUtcNs);if(current>target)return true;}return false;}}
 public ReplayVerifiedSourceCoverage[] VerifiedCoverage(){lock(coverage)return coverage.ToArray();}
 internal void CaptureBoundary(string reason)
 {if(FinalBoundary is not null)return;var cut=Ledger.CaptureCut(reason,checked((clock.GetUtcNow().UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100));var normal=registry.CapturePendingWork();var scheduled=Scheduler?.PendingQualifiedTimers??[];FinalBoundary=new(cut,normal,scheduled,cut.Pending.All(p=>!p.Requirement.Financial)&&normal.OutstandingCausalWork==0&&!scheduled.Any(s=>s.Financial));}
 internal ReplayTimerOrdering TimerContract(string owner)=>timers.TryGetValue(owner,out var t)?t:throw new InvalidDataException("ORDER.UNDECLARED_TIMER_OWNER:"+owner);
 internal IDisposable CreatingTimer(string owner){_=TimerContract(owner);var prior=creatingTimer.Value;creatingTimer.Value=owner;return new Scope(()=>creatingTimer.Value=prior);}
 internal void RequireTimerCreation(){if(creatingTimer.Value is null)throw new InvalidOperationException("ORDER.CLOCK_TIMER_OWNER_HAS_NO_EXISTING_SEAM");}
 internal void ObserveNativeAdvance(IReplayMarketEpoch native,DateTimeOffset at)
 {if(native.Generation!=clock.WorkerGenerationId||at!=clock.GetUtcNow())throw new InvalidOperationException("ORDER.NATIVE_CLOCK_GENERATION_OR_TIME");lock(receipts){var type=native.GetType();if(!nativeOwnerPins.TryGetValue(type,out var sha)){sha=Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(type.Assembly.Location)));nativeOwnerPins.Add(type,sha);}int? pid=native is IReplayNativeProcessIdentity process?process.IsProcessRunning?process.ProcessId:throw new InvalidOperationException("ORDER.NATIVE_PROCESS_NOT_ALIVE"):null;receipts.Add(new(Ledger.Identity,at,native.Generation,type.FullName!,sha,pid,"ActualManagedNativeAdvanceRequestAccepted_NoInternalRustClockReadback",receipts.Count+1));}}
 public ReplayNativeClockReceipt[] ClockReceipts(){lock(receipts)return receipts.ToArray();}
 public ReplayOrderingClockProof RequireObservedClockProof(IReadOnlyCollection<string> requiredClockOwners)
 {if(requiredClockOwners.Count is <1 or >128||requiredClockOwners.Distinct(StringComparer.Ordinal).Count()!=requiredClockOwners.Count)throw new InvalidDataException("ORDER.CLOCK_OWNER_ROSTER_REQUIRED");lock(observedServiceClocks){var missing=requiredClockOwners.Where(o=>!observedServiceClocks.ContainsKey(o)).ToArray();if(missing.Length>0)throw new InvalidOperationException("ORDER.CLOCK_OWNERS_NOT_OBSERVED:"+string.Join(',',missing));}var actual=ClockReceipts();if(actual.Length==0)throw new InvalidOperationException("ORDER.NATIVE_CLOCK_ACKNOWLEDGEMENT_MISSING");return new(Ledger.Identity,requiredClockOwners.ToArray(),actual);}
 internal void Begin(ReplayRootKey key,ReplayCausalBarrier.Work root){CurrentFrame=root.FrameId;Ledger.Begin(key,root.FrameId,checked((clock.GetUtcNow().UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100));}
 internal async Task DrainDueChildrenAsync(ReplayCausalBarrier.Work root,CancellationToken token)
 {
  using var rootScope=registry.EnterRoot(root);
  await barrier.WaitForChildrenAsync(root,token);
  if(Scheduler is{} scheduler){DispatchingCausalTimers=true;try{await scheduler.DispatchDueAsync(root,token);}finally{DispatchingCausalTimers=false;}}
  await barrier.WaitForChildrenAsync(root,token);Ledger.InputApplied();
  registry.ResumeEligibleDependencies(root,checked((clock.GetUtcNow().UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100));
  await barrier.WaitForChildrenAsync(root,token);
 }
 sealed class Scope(Action close):IDisposable{int closed;public void Dispose(){if(Interlocked.Exchange(ref closed,1)==0)close();}}
}
