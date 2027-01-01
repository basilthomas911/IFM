namespace TomasAI.IFM.Application.Backtesting.CaseSupervision;
public sealed record AttemptBudgetIdentity(Guid StartOperationId,string SubmittedRequestSha256,DateTimeOffset ValidationEnteredAtUtc,DateTimeOffset HardDeadlineUtc,string ProfileSha256,Guid? RunId=null,long? Generation=null,long? MonotonicOrigin=null,long? MonotonicFrequency=null)
{
 public static AttemptBudgetIdentity Create(Guid startOperationId,string submittedSha256,DateTimeOffset validationEntry,SupervisionProfile profile)=>Create(startOperationId,submittedSha256,validationEntry,profile,TimeProvider.System);
 public static AttemptBudgetIdentity Create(Guid startOperationId,string submittedSha256,DateTimeOffset validationEntry,SupervisionProfile profile,TimeProvider physicalTime)
 {profile.Validate();if(startOperationId==Guid.Empty||submittedSha256.Length!=64||!submittedSha256.All(char.IsAsciiHexDigitLower))throw new SupervisionException("SUPERVISION.VALIDATION_IDENTITY");var late=physicalTime.GetUtcNow()-validationEntry;if(late<TimeSpan.Zero)throw new SupervisionException("SUPERVISION.VALIDATION_IN_FUTURE");var origin=checked(physicalTime.GetTimestamp()-(long)(late.TotalSeconds*physicalTime.TimestampFrequency));return new(startOperationId,submittedSha256,validationEntry,validationEntry.AddSeconds(profile.TotalSeconds),profile.Sha256,MonotonicOrigin:origin,MonotonicFrequency:physicalTime.TimestampFrequency);}
 public AttemptBudgetIdentity BindRun(Guid run,long generation){if(run==Guid.Empty||generation<=0||RunId is{} previous&&previous!=run||Generation is{} prior&&prior!=generation)throw new SupervisionException("SUPERVISION.RUN_BINDING");return this with{RunId=run,Generation=generation};}
}
public sealed record SupervisionFailure(string Code,string Phase,DateTimeOffset ObservedAtUtc,TimeSpan Elapsed,long ProgressRevision);
public sealed record SupervisionSnapshot(AttemptBudgetIdentity Identity,string Phase,TimeSpan Elapsed,SupervisionFailure? Failure,int UnjoinedEffects,long ProgressRevision,long CompletedFaultedEffects=0,bool UntrackedPhysicalEffects=false,bool AdmissionClosed=false,int OwnedExpectedWaits=0,long? CurrentProcessPrivateBytes=null){public PhysicalTaskFault? FirstPhysicalTaskFault{get;init;}}
/// <summary>Physical watchdog only. Closing admission never advances a business clock or completes a financial obligation.</summary>
public sealed class AttemptSupervisor:IDisposable
{
 public const string FixturePreparationPhase="FixturePreparation";
 readonly object gate=new();readonly TimeProvider time;readonly long activated;readonly TimeSpan previousElapsed;readonly Action<SupervisionFailure> close;readonly ITimer timer;
 readonly CancellationTokenSource admission=new(),cleanup=new();readonly SemaphoreSlim ioSlots;readonly Dictionary<string,TimeSpan> phases=new(StringComparer.Ordinal);readonly Dictionary<string,long> witnesses=new(StringComparer.Ordinal);readonly HashSet<Task> effects=[];readonly HashSet<Task> expectedWaits=[];
 TimeSpan? memorySampledAt;long? processMemory;TimeSpan? cleanupStarted;long completedFaults;bool untracked;bool notificationSent;bool hardExpired;bool sealedAdmission;string sealCode="SUPERVISION.ADMISSION_CLOSED";string phase="Validation";TimeSpan lastProgress;long progress;SupervisionFailure? failure;PhysicalTaskFault? firstPhysicalTaskFault;bool disposed;
 public SupervisionMetrics Metrics{get;}
 public SupervisionProfile Profile{get;}public AttemptBudgetIdentity Identity{get;private set;}
 public CancellationToken AdmissionToken=>admission.Token;public CancellationToken CleanupToken=>cleanup.Token;
 public AttemptSupervisor(SupervisionProfile profile,AttemptBudgetIdentity identity,Action<SupervisionFailure> closeAdmission,TimeProvider? physicalTime=null)
 {
  profile.Validate();ioSlots=new(profile.InFlight,profile.InFlight);Profile=profile;Identity=identity;close=closeAdmission??throw new ArgumentNullException(nameof(closeAdmission));time=physicalTime??TimeProvider.System;
  if(identity.MonotonicOrigin is null||identity.MonotonicFrequency!=time.TimestampFrequency||identity.MonotonicOrigin>time.GetTimestamp()||identity.StartOperationId==Guid.Empty||identity.SubmittedRequestSha256.Length!=64||!identity.SubmittedRequestSha256.All(char.IsAsciiHexDigitLower)||identity.RunId.HasValue!=identity.Generation.HasValue||identity.RunId==Guid.Empty||identity.Generation is <=0||identity.ProfileSha256!=profile.Sha256||identity.HardDeadlineUtc!=identity.ValidationEnteredAtUtc.AddSeconds(profile.TotalSeconds)||identity.ValidationEnteredAtUtc>time.GetUtcNow())throw new SupervisionException("SUPERVISION.ORIGINAL_DEADLINE_REQUIRED");
  Metrics=new(time);previousElapsed=Max(time.GetUtcNow()-identity.ValidationEnteredAtUtc,time.GetElapsedTime(identity.MonotonicOrigin!.Value,time.GetTimestamp()));activated=time.GetTimestamp();lastProgress=previousElapsed;phases.Add(phase,TimeSpan.Zero);
  timer=time.CreateTimer(_=>Check(),null,TimeSpan.Zero,TimeSpan.FromMilliseconds(100));Check();
 }
 TimeSpan ElapsedCore()=>Max(previousElapsed+time.GetElapsedTime(activated),time.GetUtcNow()-Identity.ValidationEnteredAtUtc);
 static TimeSpan Max(TimeSpan a,TimeSpan b)=>a>b?a:b;
 public void BindRun(Guid run,long generation){lock(gate)Identity=Identity.BindRun(run,generation);}
 public TimeProvider PhysicalTime=>time;
 public void Check()
 {
  try{lock(gate){if(disposed)return;var elapsed=ElapsedCore();
   if(elapsed>=TimeSpan.FromSeconds(Profile.TotalSeconds)){hardExpired=true;Fail("SUPERVISION.OVERALL_TIMEOUT",elapsed);return;}
   if(memorySampledAt is null||elapsed-memorySampledAt.Value>=TimeSpan.FromSeconds(1)){try{processMemory=Metrics.CurrentPrivateMemoryBytes;memorySampledAt=elapsed;if(processMemory>Profile.ProcessMemoryBytes)Fail("SUPERVISION.PROCESS_MEMORY",elapsed);}catch(Exception e){Fail("SUPERVISION.PROCESS_MEMORY_OBSERVATION_FAILED:"+e.GetType().Name,elapsed);}}
   if(cleanupStarted is{} cleanupStart){if(elapsed-cleanupStart>=TimeSpan.FromSeconds(Profile.CleanupSeconds))Fail("SUPERVISION.CLEANUP_TIMEOUT",elapsed);return;}
   if(failure is not null||sealedAdmission)return;
   if(elapsed>=TimeSpan.FromSeconds(Profile.TotalSeconds-Profile.CleanupReserveSeconds)){Fail("SUPERVISION.OVERALL_TIMEOUT_CLEANUP_RESERVED",elapsed);return;}
   if(elapsed-phases[phase]>=TimeSpan.FromSeconds(phase==FixturePreparationPhase?Profile.FixturePreparationSeconds:Profile.PhaseSeconds)){Fail("SUPERVISION.PHASE_TIMEOUT",elapsed);return;}
   if(elapsed-lastProgress>=TimeSpan.FromSeconds(Profile.NoProgressSeconds))Fail("SUPERVISION.NO_PROGRESS_TIMEOUT",elapsed);
  }}finally{NotifyFailure();}
 }
 void Fail(string code,TimeSpan elapsed)
 {if(failure is null){failure=new(code,phase,time.GetUtcNow(),elapsed,progress);sealedAdmission=true;}}
 void NotifyFailure()
 {
  SupervisionFailure? notify=null;bool expire;lock(gate){expire=hardExpired;if(failure is not null&&!notificationSent){notificationSent=true;notify=failure;}}
  if(expire&&!disposed)CancelSafely(cleanup);if(notify is null)return;if(!disposed)CancelSafely(admission);
  try{close(notify);}catch(Exception e){lock(gate)failure=failure! with{Code=failure.Code+";ADMISSION_CLOSE_CALLBACK_FAILED:"+e.GetType().Name};}
 }
 static void CancelSafely(CancellationTokenSource source){try{source.Cancel();}catch(AggregateException){}}
 public void SealAdmission(string code="SUPERVISION.STOPPED"){lock(gate){sealedAdmission=true;sealCode=code;}CancelSafely(admission);}
 public void FailResource(string code){lock(gate)Fail(code,ElapsedCore());NotifyFailure();}
 public void RequireAdmission(){Check();lock(gate){if(disposed)throw new ObjectDisposedException(nameof(AttemptSupervisor));if(failure is not null)throw new SupervisionException(failure.Code);if(sealedAdmission)throw new SupervisionException(sealCode);}}
 public void EnterPhase(string name)
 {if(name==FixturePreparationPhase)throw new SupervisionException("SUPERVISION.FIXTURE_PHASE_EXPLICIT_API_REQUIRED");EnterPhaseCore(name);}
 /// <summary>Uses the original pinned preparation allowance, without resetting its first entry or total deadline.</summary>
 public void EnterFixturePreparationPhase()=>EnterPhaseCore(FixturePreparationPhase);
 void EnterPhaseCore(string name)
 {
  RequireAdmission();if(name.Length is <1 or >128||name.Any(char.IsControl))throw new SupervisionException("SUPERVISION.PHASE_NAME");
  try{lock(gate){if(phases.Count>=32&&!phases.ContainsKey(name)){Fail("SUPERVISION.PHASE_BOUND",ElapsedCore());throw new SupervisionException(failure!.Code);}phase=name;phases.TryAdd(name,ElapsedCore());}}finally{NotifyFailure();}Metrics.EnterPhase(name);Check();
 }
 public bool ObserveProgress(string witness,long revision)
 {
  RequireAdmission();if(witness.Length is <1 or >128||revision<0)throw new SupervisionException("SUPERVISION.PROGRESS_IDENTITY");
  try{lock(gate){if(witnesses.TryGetValue(witness,out var old)&&revision<=old)return false;if(witnesses.Count>=256&&!witnesses.ContainsKey(witness)){Fail("SUPERVISION.PROGRESS_BOUND",ElapsedCore());throw new SupervisionException(failure!.Code);}witnesses[witness]=revision;progress++;lastProgress=ElapsedCore();return true;}}finally{NotifyFailure();}
 }
 public void TrackEstablishedEffect(Task physicalEffect)
 {ArgumentNullException.ThrowIfNull(physicalEffect);try{lock(gate){if(disposed)throw new ObjectDisposedException(nameof(AttemptSupervisor));if(effects.Contains(physicalEffect))return;if(effects.Count>=Profile.InFlight){untracked=true;Fail("SUPERVISION.INFLIGHT_BOUND",ElapsedCore());throw new SupervisionException("SUPERVISION.INFLIGHT_BOUND");}effects.Add(physicalEffect);}}finally{NotifyFailure();}
  _=physicalEffect.ContinueWith(t=>{lock(gate){effects.Remove(t);if(t.IsFaulted){_=t.Exception;firstPhysicalTaskFault??=PhysicalTaskFaultMetadata.Capture(t,"Established");completedFaults++;Fail("SUPERVISION.PHYSICAL_EFFECT_FAILED",ElapsedCore());}}NotifyFailure();},CancellationToken.None,TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
 }
 public void TrackExpectedWait(Task physicalWait)
 {ArgumentNullException.ThrowIfNull(physicalWait);try{lock(gate){if(disposed)throw new ObjectDisposedException(nameof(AttemptSupervisor));if(expectedWaits.Contains(physicalWait))return;if(expectedWaits.Count>=Profile.QueueItems){untracked=true;Fail("SUPERVISION.EXPECTED_WAIT_BOUND",ElapsedCore());throw new SupervisionException("SUPERVISION.EXPECTED_WAIT_BOUND");}expectedWaits.Add(physicalWait);}}finally{NotifyFailure();}
  _=physicalWait.ContinueWith(t=>{lock(gate){expectedWaits.Remove(t);if(t.IsFaulted){_=t.Exception;firstPhysicalTaskFault??=PhysicalTaskFaultMetadata.Capture(t,"ExpectedWait");completedFaults++;Fail("SUPERVISION.EXPECTED_WAIT_FAILED",ElapsedCore());}}NotifyFailure();},CancellationToken.None,TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
 }
 public async Task<T> RunIoAsync<T>(Func<CancellationToken,Task<T>> operation,CancellationToken caller=default)
 {
  RequireAdmission();using var linked=CancellationTokenSource.CreateLinkedTokenSource(caller,AdmissionToken);await ioSlots.WaitAsync(linked.Token).ConfigureAwait(false);
  Task<T> effect;try{RequireAdmission();effect=operation(linked.Token);}catch{ioSlots.Release();throw;}
  _=effect.ContinueWith(_=>ioSlots.Release(),CancellationToken.None,TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);TrackEstablishedEffect(effect);
  try{return await effect.WaitAsync(TimeSpan.FromSeconds(Profile.IoSeconds),time,linked.Token).ConfigureAwait(false);}
  catch(TimeoutException){CancelSafely(linked);FailResource("SUPERVISION.IO_TIMEOUT");throw new SupervisionException("SUPERVISION.IO_TIMEOUT");}
 }
 public void BeginCleanup()
 {bool entered=false;lock(gate){if(cleanupStarted is null){cleanupStarted=ElapsedCore();phase="Cleanup";entered=true;}}if(entered)Metrics.EnterPhase("Cleanup");Check();}
 public async Task<T> RunCleanupAsync<T>(Func<CancellationToken,Task<T>> action,CancellationToken token=default)
 {
  BeginCleanup();TimeSpan remaining;lock(gate)remaining=TimeSpan.FromSeconds(Profile.CleanupSeconds)-(ElapsedCore()-cleanupStarted!.Value);if(remaining<=TimeSpan.Zero){FailResource("SUPERVISION.CLEANUP_TIMEOUT");throw new SupervisionException("SUPERVISION.CLEANUP_TIMEOUT");}
  using var linked=CancellationTokenSource.CreateLinkedTokenSource(token,CleanupToken);var physical=action(linked.Token);TrackEstablishedEffect(physical);
  try{return await physical.WaitAsync(remaining,time,linked.Token).ConfigureAwait(false);}
  catch(TimeoutException){CancelSafely(linked);FailResource("SUPERVISION.CLEANUP_TIMEOUT");throw new SupervisionException("SUPERVISION.CLEANUP_TIMEOUT");}
 }
 public async Task<bool> JoinAsync(CancellationToken token=default)
 {
  using var linked=CancellationTokenSource.CreateLinkedTokenSource(token,CleanupToken);Task[] pending;lock(gate)pending=effects.Concat(expectedWaits).ToArray();
  try{await Task.WhenAll(pending).WaitAsync(TimeSpan.FromSeconds(Profile.JoinSeconds),time,linked.Token).ConfigureAwait(false);return pending.All(t=>t.IsCompleted)&&!untracked;}
  catch(TimeoutException){FailResource("SUPERVISION.JOIN_TIMEOUT");return false;}
  catch(OperationCanceledException){return false;}
  catch{ return pending.All(t=>t.IsCompleted)&&!untracked; } // Joined faulted tasks remain faults; joining never changes the attempt outcome.
 }
 public SupervisionSnapshot Snapshot(){lock(gate)return new(Identity,phase,ElapsedCore(),failure,effects.Count(t=>!t.IsCompleted),progress,completedFaults,untracked,sealedAdmission,expectedWaits.Count(t=>!t.IsCompleted),processMemory){FirstPhysicalTaskFault=firstPhysicalTaskFault};}
 public void Dispose(){lock(gate){if(disposed)return;disposed=true;timer.Dispose();}CancelSafely(admission);CancelSafely(cleanup);admission.Dispose();cleanup.Dispose();Metrics.Dispose();}
}
