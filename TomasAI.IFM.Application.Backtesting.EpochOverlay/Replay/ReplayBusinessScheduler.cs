using TomasAI.IFM.Application.Backtesting.CaseScheduling;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Replay;

/// <summary>Run-owned async business timers. Clock callbacks only enqueue due
/// work; the native frame dispatcher awaits it inside the actual timer frame.
/// No Task.Run or registration-frame ExecutionContext is retained.</summary>
public sealed class ReplayBusinessScheduler : IReplayBusinessScheduler, IDisposable
{
    readonly object sync = new();
    readonly ReplayTimeProvider clock;
    readonly ReplayCausalBarrier barrier;
    readonly ReplayStageTimings? stageTimings;
    readonly Dictionary<string, Registration> registrations = new(StringComparer.Ordinal);
    readonly Queue<Registration> due = new();
    bool retired, dispatching;
    readonly Dictionary<string,(long Ordinal,DateTimeOffset Due)> generated=new(StringComparer.Ordinal);
    readonly Dictionary<string,long> emitted=new(StringComparer.Ordinal);readonly HashSet<(string,Guid)> generatedOperations=[];
    public TimeProvider BusinessClock => clock;
    public event Action<string>? CallbackCompleted;
    public IReadOnlyList<string> RegisteredOwners
    { get { lock (sync) return registrations.Keys.Order(StringComparer.Ordinal).ToArray(); } }

    /// <summary>BackgroundService.StartAsync does not wait for ExecuteAsync in
    /// .NET 10. Qualify actual schedule registration before admitting the first
    /// source frame; do not infer it from service construction.</summary>
    public async Task WaitForOwnersAsync(IReadOnlyCollection<string> owners, TimeSpan physicalBudget, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(owners);
        if (owners.Count is < 1 or > 128 || owners.Any(string.IsNullOrWhiteSpace)
            || owners.Distinct(StringComparer.Ordinal).Count() != owners.Count || physicalBudget <= TimeSpan.Zero)
            throw new ArgumentException("Bounded distinct business owners and a physical deadline are required.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token); deadline.CancelAfter(physicalBudget);
        string[] missing = [];
        try
        {
            while (true)
            {
                lock (sync)
                {
                    ObjectDisposedException.ThrowIf(retired, this);
                    missing = owners.Where(owner => !registrations.ContainsKey(owner)).ToArray();
                }
                if (missing.Length == 0) return;
                await Task.Delay(TimeSpan.FromMilliseconds(20), TimeProvider.System, deadline.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException error) when (!token.IsCancellationRequested && deadline.IsCancellationRequested)
        { throw new TimeoutException("REPLAY.BUSINESS_TIMER_OWNERS_NOT_READY:" + string.Join(',', missing), error); }
    }

    public ReplayBusinessScheduler(ReplayTimeProvider clock, ReplayCausalBarrier barrier, ReplayCausalWorkRegistry registry, ReplayStageTimings? stageTimings = null)
    {
        this.stageTimings = stageTimings;
        this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
        this.barrier = barrier ?? throw new ArgumentNullException(nameof(barrier));
        clock.Ordering?.AttachScheduler(this);
        ArgumentNullException.ThrowIfNull(registry); registry.RequireBinding(clock, barrier);
    }
    public IDisposable Schedule(string owner, TimeSpan dueTime, TimeSpan period, Func<CancellationToken, ValueTask> execute)
    {
        ArgumentNullException.ThrowIfNull(execute);
        if (string.IsNullOrWhiteSpace(owner) || owner.Length > 128 || dueTime < TimeSpan.Zero
            || period != Timeout.InfiniteTimeSpan && period <= TimeSpan.Zero)
            throw new ArgumentException("An identified logical schedule and nonnegative due time are required.");
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(retired, this);
            clock.Ordering?.Ledger.RequireHealthy();
            if (registrations.Count >= 128 || registrations.ContainsKey(owner))
                throw new InvalidOperationException("REPLAY.BUSINESS_TIMER_OWNER_OR_CAPACITY_CONFLICT");
            var registration = new Registration(this, owner, execute, stageTimings?.RegisterOwner(owner)){NextDueUtc=clock.GetUtcNow()+dueTime,Period=period,RegisteredFrame=clock.ReplayFrameId,RegisteredAt=clock.GetUtcNow(),Contract=clock.Ordering?.TimerContract(owner)};
            registrations.Add(owner, registration);
            try { using var declaration=clock.Ordering?.CreatingTimer(owner);registration.Timer = clock.CreateTimer(_ => Enqueue(registration), null, dueTime, period); }
            catch { registrations.Remove(owner); throw; }
            return registration;
        }
    }
    public IDisposable ScheduleGenerated(string owner,Guid operationId,DateTime dueAtUtc,Action execute)
    {
        ArgumentNullException.ThrowIfNull(execute);var ordering=clock.Ordering??throw new InvalidOperationException("ORDER.BINDING_REQUIRED");ordering.Ledger.RequireHealthy();
        if(operationId==Guid.Empty||clock.ReplayFrameId is not{} parent||parent!=ordering.CurrentFrame||ordering.Ledger.CurrentRoot is null||dueAtUtc.Kind!=DateTimeKind.Utc||dueAtUtc<clock.GetUtcNow())throw new InvalidOperationException("ORDER.GENERATED_TIMER_HAS_NO_CAUSAL_FRAME");
        var contract=ordering.TimerContract(owner);if(owner=="BacktestingEmulatorClock.BrokerResponse"&&contract.PhaseOrdinal!=ReplayRootPhase.BrokerResponse||owner=="BacktestingEmulatorClock.OrderExpiry"&&contract.PhaseOrdinal!=ReplayRootPhase.ScheduledWork||owner is not("BacktestingEmulatorClock.BrokerResponse" or "BacktestingEmulatorClock.OrderExpiry"))throw new InvalidDataException("ORDER.GENERATED_PHASE_CONTRACT");if(contract.SequenceContract!="CausalRegistrationOrdinal.v1")throw new InvalidOperationException("ORDER.GENERATED_SEQUENCE_CONTRACT_REQUIRED");
        lock(sync)
        {
            ObjectDisposedException.ThrowIf(retired,this);if(registrations.Count>=128)throw new InvalidOperationException("REPLAY.BUSINESS_TIMER_OWNER_OR_CAPACITY_CONFLICT");
            var previous=generated.GetValueOrDefault(owner);if(previous.Ordinal>0&&dueAtUtc<previous.Due)throw new InvalidDataException("ORDER.GENERATED_SOURCE_DUE_ORDER_CONTRADICTION");
            var ordinal=checked(previous.Ordinal+1);var name=owner+"/"+operationId.ToString("N");if(generatedOperations.Contains((owner,operationId)))throw new InvalidOperationException("ORDER.GENERATED_OPERATION_DUPLICATE");if(generatedOperations.Count>=100000)throw new InvalidOperationException("ORDER.GENERATED_OPERATION_CAPACITY");
            var registration=new Registration(this,name,_=>{execute();return ValueTask.CompletedTask;},stageTimings?.RegisterOwner(owner)){NextDueUtc=dueAtUtc,Period=Timeout.InfiniteTimeSpan,RegisteredFrame=parent,RegisteredAt=clock.GetUtcNow(),Contract=contract,GeneratedOrdinal=ordinal};
            using var declaration=ordering.CreatingTimer(owner);registration.Timer=clock.CreateTimer(_=>Enqueue(registration),null,dueAtUtc-clock.GetUtcNow(),Timeout.InfiniteTimeSpan);registrations.Add(name,registration);generatedOperations.Add((owner,operationId));generated[owner]=(ordinal,dueAtUtc);
            ordering.Ledger.Causal("GeneratedTimerRegistered",name,ordering.Ledger.CurrentRoot.RootId,registration.Key);return registration;
        }
    }
    public ReplayPendingScheduledRoot[] PendingQualifiedTimers {get{lock(sync)return clock.Ordering is null?[]:registrations.Values.Where(r=>!r.Retired&&r.NextDueUtc is not null).Select(r=>new ReplayPendingScheduledRoot(r.Key,r.Contract!.Financial||r.Contract.PhaseOrdinal==ReplayRootPhase.BrokerResponse)).OrderBy(r=>r.Key).ToArray();}}
    public ReplayRootKey? NextQualifiedTimerKey
    {
        get{lock(sync){if(clock.Ordering is not{} ordering)return null;var key=registrations.Values.Where(r=>!r.Retired&&r.NextDueUtc is not null&&!r.IsCausal(ordering)).Select(r=>r.Key).Order().FirstOrDefault();if(clock.NextTimerUtc is{} raw&&(key is null||raw<key.LogicalClockUtc))throw new InvalidOperationException("ORDER.UNDECLARED_CLOCK_TIMER");return key;}}
    }
    void Enqueue(Registration registration)
    {
        lock (sync)
        {
            if (retired || registration.Retired) return;
            if (clock.ReplayFrameId is null || registration.Pending)
                throw new InvalidOperationException("REPLAY.BUSINESS_TIMER_DISPATCH_NOT_ADMITTED");
            registration.Pending = true; due.Enqueue(registration);
        }
    }
    public async ValueTask DispatchDueAsync(ReplayCausalBarrier.Work frame, CancellationToken physicalCancellation)
    {
        frame.RequireOwner(barrier);
        if (clock.ReplayFrameId != frame.FrameId) throw new InvalidOperationException("REPLAY.BUSINESS_TIMER_FRAME_FENCED");
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(retired, this);
            if (dispatching) throw new InvalidOperationException("REPLAY.BUSINESS_TIMER_CONCURRENT_DISPATCH");
            dispatching = true;
        }
        try
        {
            var executions=0;
            while (true)
            {
                physicalCancellation.ThrowIfCancellationRequested();
                if(++executions>100000)throw new InvalidOperationException("REPLAY.BUSINESS_TIMER_CALLBACK_LIMIT_EXCEEDED");
                // Awaited owners may replace a session and register due-now work. Join it in this same frame.
                clock.DispatchDueTimers();
                Registration registration;
                lock (sync)
                {
                    if(clock.Ordering is{} ordering)
                    {registration=due.Where(r=>!r.Retired&&(ordering.DispatchingCausalTimers?r.IsCausal(ordering):ordering.SelectedTimer is{} selected?r.Key==selected:ordering.Ledger.CurrentRoot is null)).OrderBy(r=>r.Key).FirstOrDefault()!;if(registration is null)return;var retained=due.Where(r=>!ReferenceEquals(r,registration)).ToArray();due.Clear();foreach(var r in retained)due.Enqueue(r);}
                    else if (!due.TryDequeue(out registration!)) return;
                    registration.Pending = false;
                    if (registration.Retired) continue;
                }
                frame.RequireOwner(barrier);
                using var timing = registration.TimingOwner is { } owner ? stageTimings?.BeginOwner(owner) ?? default : default;
                var executedKey=clock.Ordering is null?null:registration.Key;
                if(clock.Ordering is{} active&&active.Ledger.CurrentRoot is{} parent&&active.DispatchingCausalTimers)active.Ledger.Causal("CausalTimerStarted",registration.Name+"#"+executedKey!.RecordOrdinal,parent.RootId,executedKey);
                if(registration.GeneratedOrdinal is null&&clock.Ordering is not null){lock(sync)emitted[registration.Name]=executedKey!.SourceSequence;}
                await registration.Execute(physicalCancellation).ConfigureAwait(false);
                lock(sync){if(clock.Ordering is{} completed&&completed.Ledger.CurrentRoot is{} causalParent&&completed.DispatchingCausalTimers)completed.Ledger.Causal("CausalTimerCompleted",registration.Name+"#"+executedKey!.RecordOrdinal,causalParent.RootId,executedKey);registration.Fired++;registration.NextDueUtc=registration.Period==Timeout.InfiniteTimeSpan?null:registration.NextDueUtc+registration.Period;
                if(registration.GeneratedOrdinal is not null)registration.Dispose();}
                timing.Succeed();
                CallbackCompleted?.Invoke(registration.Name);
            }
        }
        finally { lock (sync) dispatching = false; }
    }
    sealed class Registration(ReplayBusinessScheduler owner, string name, Func<CancellationToken, ValueTask> execute, ReplayStageTimings.OwnerHandle? timingOwner) : IDisposable
    {
        internal string Name => name;
        internal long? GeneratedOrdinal;
        internal DateTimeOffset? NextDueUtc;internal DateTimeOffset RegisteredAt;internal TimeSpan Period;internal Guid? RegisteredFrame;internal long Fired;internal ReplayTimerOrdering? Contract;
        internal ReplayRootKey Key=>new(checked((NextDueUtc!.Value.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100),Contract!.PhaseOrdinal,Contract.DeclaredSourcePriority,GeneratedOrdinal??owner.emitted.GetValueOrDefault(name)+1,Contract.SourceId,GeneratedOrdinal??owner.emitted.GetValueOrDefault(name)+1);
        internal bool IsCausal(ReplayOrderingRuntime binding)=>binding.Ledger.CurrentRoot is not null&&RegisteredFrame==binding.CurrentFrame&&NextDueUtc==RegisteredAt;
        internal ReplayStageTimings.OwnerHandle? TimingOwner => timingOwner;
        internal ITimer? Timer;
        internal bool Retired, Pending;
        internal Func<CancellationToken, ValueTask> Execute => execute;
        public void Dispose()
        {
            lock (owner.sync)
            {
                if (Retired) return;
                Retired = true; Timer?.Dispose(); owner.registrations.Remove(name);
            }
        }
    }
    public void Dispose()
    {
        lock (sync)
        {
            if (retired) return;
            retired = true;
            foreach (var registration in registrations.Values.ToArray()) registration.Dispose();
            due.Clear();
        }
    }
}
