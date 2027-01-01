using System.Collections.Concurrent;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Backtesting implements this boundary. Core never selects the latest active Run.</summary>
public interface IEsDailyPaperRunContextAccessor
{
    EsDailyPaperOwner.RunContext RequireCurrent();
    IEsDailyPaperRunContextLease CaptureCurrent();
}

/// <summary>A financial callback keeps and explicitly enters its original Run.</summary>
public interface IEsDailyPaperRunContextLease : IDisposable
{
    EsDailyPaperOwner.RunContext Context { get; }
    IDisposable Enter();
}

public sealed partial class EsDailyPaperOwner
{
    /// <summary>Run-owned data and service ports. Creating it starts no actor, service or financial operation.</summary>
    public sealed class RunContext
    {
        public RunContext(IServiceProvider services, ITradeBroker broker,
            IntrinsicTimeStrategyWorkflowOptions workflow, EsDailyReplayExecutionBinding replay)
        {
            ArgumentNullException.ThrowIfNull(services); ArgumentNullException.ThrowIfNull(broker);
            ArgumentNullException.ThrowIfNull(workflow); ArgumentNullException.ThrowIfNull(replay);
            if (!ReferenceEquals(replay.Clock, replay.Scheduler.BusinessClock) || replay.RunId == Guid.Empty)
                throw new InvalidOperationException("ES_DAILY.PAPER.EXACT_RUN_CLOCK_REQUIRED");
            Services = services; Broker = broker; Workflow = workflow; Replay = replay;
        }
        public IServiceProvider Services { get; }
        public ITradeBroker Broker { get; }
        public IntrinsicTimeStrategyWorkflowOptions Workflow { get; }
        public EsDailyReplayExecutionBinding Replay { get; }
        public IEsDailyResidentExecutionHost? ExecutionHost { get; init; }
        public TimeProvider Clock => Replay.Clock;
        internal MutableRunState State { get; } = new();
    }

    // These fields used to belong to the singleton owner. Actor/service lifetime is
    // now independent of account, position, timer, protection and cache lifetime.
    internal sealed class MutableRunState
    {
        internal readonly SemaphoreSlim Gate = new(1, 1);
        internal Active? Running;
        internal EsDailyExecutionSession? FailedSnapshotStartupSession;
        internal string? Failure;
        internal readonly EsDailyAccountingCheckpoint AccountingCheckpoint = new();
        internal readonly HashSet<Guid> RecoveredCancellations = [];
        internal readonly ConcurrentDictionary<Guid, EsDailyExecutionProposal> OpeningProposals = [];
        internal readonly ConcurrentDictionary<Guid, Task> PendingSnapshotSubmissionResponses = [];
        internal readonly Dictionary<Guid, EsDailyFrozenFillExitFacts> SnapshotFillExitFacts = [];
        internal readonly Dictionary<Guid, EsDailyFrozenEntryThresholdExitFacts> SnapshotEntryThresholdExitFacts = [];
        internal EsDailySingleActorEvidence? ReplayEvidence;
        internal string? ReplayExitReason;
        internal bool SelectedProtectionFailure;
        internal EsDailyExitFrameCursor? ExitFrameCursor;
        internal EsDailyBoundedExitFrameCursor? SnapshotExitFrameCursor;
        internal long ObservedSnapshotMonitorInvocations, ObservedSnapshotMonitorCompleted;
        internal readonly object RamMonitorGate = new();
        internal int RamFinancialDirty;
        internal readonly SemaphoreSlim RamReconciliation = new(1, 1);
        internal RamPosition? RamPosition;
        internal EsDailyPositionMonitoring? LastRamProtection;
        internal Action? RamFinancialStateChanged;
        internal IEsDailyPaperRunContextLease? PreparedOpeningCallbackLease;
        internal readonly EsDailyWavePositionOwner WavePosition = new();
        internal EsDailyReconciledBrokerCash? ReconciledBrokerCash;
        internal int SnapshotMonitorInstalled;
    }

    readonly MutableRunState defaultState = new();
    MutableRunState CurrentState => runContexts is null ? defaultState : runContexts.RequireCurrent().State;
    IServiceProvider services => runContexts is null ? defaultServices : runContexts.RequireCurrent().Services;
    ITradeBroker broker => runContexts is null ? defaultBroker : runContexts.RequireCurrent().Broker;
    IntrinsicTimeStrategyWorkflowOptions workflow => runContexts is null ? defaultWorkflow : runContexts.RequireCurrent().Workflow;
    TimeProvider clock => runContexts is null ? defaultClock : runContexts.RequireCurrent().Clock;
    EsDailyReplayExecutionBinding? replay => runContexts is null ? defaultReplay : runContexts.RequireCurrent().Replay;

    SemaphoreSlim gate => CurrentState.Gate;
    Active? running { get => Volatile.Read(ref CurrentState.Running); set => Volatile.Write(ref CurrentState.Running, value); }
    ref EsDailyExecutionSession? failedSnapshotStartupSession => ref CurrentState.FailedSnapshotStartupSession;
    public string? Failure { get => CurrentState.Failure; private set => CurrentState.Failure = value; }
    EsDailyAccountingCheckpoint accountingCheckpoint => CurrentState.AccountingCheckpoint;
    HashSet<Guid> recoveredCancellations => CurrentState.RecoveredCancellations;
    ConcurrentDictionary<Guid, EsDailyExecutionProposal> openingProposals => CurrentState.OpeningProposals;
    Dictionary<Guid, EsDailyFrozenFillExitFacts> snapshotFillExitFacts => CurrentState.SnapshotFillExitFacts;
    Dictionary<Guid, EsDailyFrozenEntryThresholdExitFacts> snapshotEntryThresholdExitFacts => CurrentState.SnapshotEntryThresholdExitFacts;
    ref EsDailySingleActorEvidence? replayEvidence => ref CurrentState.ReplayEvidence;
    ref string? replayExitReason => ref CurrentState.ReplayExitReason;
    ref bool selectedProtectionFailure => ref CurrentState.SelectedProtectionFailure;
    ref EsDailyExitFrameCursor? exitFrameCursor => ref CurrentState.ExitFrameCursor;
    ref EsDailyBoundedExitFrameCursor? snapshotExitFrameCursor => ref CurrentState.SnapshotExitFrameCursor;
    ref long observedSnapshotMonitorInvocations => ref CurrentState.ObservedSnapshotMonitorInvocations;
    ref long observedSnapshotMonitorCompleted => ref CurrentState.ObservedSnapshotMonitorCompleted;
    object ramMonitorGate => CurrentState.RamMonitorGate;
    ref int ramFinancialDirty => ref CurrentState.RamFinancialDirty;
    SemaphoreSlim ramReconciliation => CurrentState.RamReconciliation;
    ref RamPosition? ramPosition => ref CurrentState.RamPosition;
    ref EsDailyPositionMonitoring? lastRamProtection => ref CurrentState.LastRamProtection;
    EsDailyWavePositionOwner wavePosition => CurrentState.WavePosition;
    ref EsDailyReconciledBrokerCash? reconciledBrokerCash => ref CurrentState.ReconciledBrokerCash;
    ref int snapshotMonitorInstalled => ref CurrentState.SnapshotMonitorInstalled;

    /// <summary>Subscriptions belong to the exact scoped Run, not whichever Run is displayed later.</summary>
    public event Action? RamFinancialStateChanged
    {
        add => ChangeRamFinancialSubscriber(value, true);
        remove => ChangeRamFinancialSubscriber(value, false);
    }
    void ChangeRamFinancialSubscriber(Action? value, bool add)
    {
        var state = CurrentState;
        Action? prior, next;
        do
        {
            prior = Volatile.Read(ref state.RamFinancialStateChanged);
            next = (Action?)(add ? Delegate.Combine(prior, value) : Delegate.Remove(prior, value));
        } while (!ReferenceEquals(Interlocked.CompareExchange(ref state.RamFinancialStateChanged, next, prior), prior));
    }
    void PublishRamFinancialStateChanged() => Volatile.Read(ref CurrentState.RamFinancialStateChanged)?.Invoke();

    IEsDailyPaperRunContextLease? PreparedOpeningCallback()
    {
        var state = CurrentState;
        if (runContexts is null) return null;
        if (Volatile.Read(ref state.PreparedOpeningCallbackLease) is { } prior) return prior;
        var captured = runContexts.CaptureCurrent();
        prior = Interlocked.CompareExchange(ref state.PreparedOpeningCallbackLease, captured, null);
        if (prior is not null) captured.Dispose();
        return prior ?? captured;
    }

    void ReleasePreparedOpeningCallback()
        => Interlocked.Exchange(ref CurrentState.PreparedOpeningCallbackLease, null)?.Dispose();

    Task RunOwnedFinancialCallback(Func<Task> operation)
    {
        var captured = runContexts?.CaptureCurrent();
        try
        {
            return Task.Run(async () =>
            {
                using (captured)
                using (captured?.Enter()) await operation().ConfigureAwait(false);
            }, CancellationToken.None);
        }
        catch { captured?.Dispose(); throw; }
    }

    /// <summary>Install only the Run's logical monitor. The resident BackgroundService and actors are already running.</summary>
    public IDisposable InstallResidentRunMonitor()
    {
        if (runContexts is null) throw new InvalidOperationException("ES_DAILY.PAPER.RESIDENT_CONTEXT_REQUIRED");
        var context = runContexts.RequireCurrent();
        if (Interlocked.CompareExchange(ref context.State.SnapshotMonitorInstalled, 1, 0) != 0)
            throw new InvalidOperationException("ES_DAILY.PAPER.RUN_MONITOR_ALREADY_INSTALLED");
        IEsDailyPaperRunContextLease? captured = null;
        try
        {
            captured = runContexts.CaptureCurrent();
            var scheduled = context.Replay.Scheduler.Schedule("EsDailyExecution.Monitor", TimeSpan.Zero,
                TimeSpan.FromMilliseconds(250), async token =>
                {
                    using var scope = captured.Enter();
                    await RunObservedSnapshotMonitorOnceAsync(token).ConfigureAwait(false);
                });
            return new ResidentMonitorLease(context, captured, scheduled);
        }
        catch { captured?.Dispose(); Volatile.Write(ref context.State.SnapshotMonitorInstalled, 0); throw; }
    }

    sealed class ResidentMonitorLease(RunContext context, IEsDailyPaperRunContextLease captured, IDisposable scheduled) : IDisposable
    {
        int disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            try { scheduled.Dispose(); Volatile.Write(ref context.State.SnapshotMonitorInstalled, 0); }
            finally { captured.Dispose(); }
        }
    }
}
