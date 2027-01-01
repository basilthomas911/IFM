using System.Globalization;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

/// <summary>Fresh run-owned RAM source. One causal root spans material work: ordinary
/// observations do not create/hash frames or await a financial task that needs a later price.</summary>
public sealed partial class BacktestingPreparedRamFinancialSourceOwner : IBacktestingResidentFinancialSourceOwner
{
    readonly BacktestingResidentRunContext run;
    readonly BacktestingPreparedRamFinancialSourceResources resources;
    readonly BacktestingResidentFinancialSourceSettings settings;
    readonly TimeProvider physicalClock;
    readonly BacktestingPreparedRamExecutionTracker executions;
    readonly string quoteSource;
    static readonly IReadOnlySet<string> FiniteSchedulerOwners=new HashSet<string>(StringComparer.Ordinal)
        {"EsDailyExecution.Monitor","EsDailyExecution.Refill","EsDailyExecution.Exposure","EsDailySnapshot.FinancialCache"};
    ReplayCausalBarrier.Work? frame;
    BacktestingPreparedReplayRecord? current;
    long lastRow;
    int rows, timerCallbacks, operation;
    long idleCoalescedCallbacks;int idleCoalescingPasses;
    bool completing, drained;
    Exception? fault;string? evidence;
    Func<IDisposable?>? enterResidentRun;
    internal void BindResidentRunScope(Func<IDisposable?> enter)
    {
        ArgumentNullException.ThrowIfNull(enter);
        if(rows!=0||lastRow!=0||Interlocked.CompareExchange(ref enterResidentRun,enter,null) is not null)
            throw new InvalidOperationException("BACKTEST.RAM_SOURCE.RUN_SCOPE_ALREADY_BOUND");
    }
    Func<long,CancellationToken,ValueTask>? qualificationBoundary;
    internal void BindQualificationBoundary(Func<long,CancellationToken,ValueTask> boundary)
    {
        ArgumentNullException.ThrowIfNull(boundary);
        if(rows!=0||lastRow!=0||current is not null||Interlocked.CompareExchange(ref qualificationBoundary,boundary,null) is not null)
            throw new InvalidOperationException("BACKTEST.RAM_SOURCE.QUALIFICATION_BOUNDARY_MUST_PRECEDE_RUN");
    }

    public BacktestingPreparedRamFinancialSourceOwner(BacktestingResidentRunContext run,
        BacktestingPreparedRamFinancialSourceResources resources, BacktestingResidentFinancialSourceSettings settings,
        CancellationToken materialLifetime, TimeProvider? physicalClock = null)
    {
        ArgumentNullException.ThrowIfNull(run); ArgumentNullException.ThrowIfNull(resources); ArgumentNullException.ThrowIfNull(settings);
        var identity=resources.Source.Identity; identity.Validate();
        if(identity.Kind!=EsDailyRamSourceKind.PreparedHistorical || identity.RunId!=run.RunId || identity.SourceEpoch!=run.SourceEpoch ||
            resources.Clock.Identity.RunId!=run.RunId || resources.Clock.Identity.Generation!=run.Generation ||
            resources.Barrier.Identity!=resources.Clock.Identity || resources.EmulatorClock.RunId!=run.RunId ||
            resources.EmulatorClock.RunGeneration!=run.Generation || identity.Session.Contract!=resources.Instrument.ContractId ||
            identity.Session.Date!=run.Input.StartDate || string.IsNullOrWhiteSpace(settings.SnapshotNamespace) ||
            !Path.IsPathFullyQualified(settings.EvidencePath) || settings.MaximumSourceFrames is <1 or >1000000 ||
            settings.MaximumTimerCallbacks is <1 or >BacktestingResidentFinancialSourceSettings.MaximumPreparedRamTimerCallbacks || settings.MaximumEvidenceBytes is <1024 or >33554432 ||
            resources.AwaitCurrentMaterialBoundaryAsync is null || !ReferenceEquals(resources.Scheduler.BusinessClock,resources.Clock) ||
            !ReferenceEquals(resources.ReplayBinding.Clock,resources.Clock) || !ReferenceEquals(resources.ReplayBinding.RamSource,resources.Source))
            throw new InvalidDataException("BACKTEST.RAM_SOURCE.EXACT_INITIALIZED_OWNERS_REQUIRED");
        this.run=run; this.resources=resources; this.settings=settings;
        this.physicalClock=physicalClock??TimeProvider.System;
        if(this.physicalClock is TomasAI.IFM.Shared.Time.IMessageClockIdentity)
            throw new InvalidDataException("BACKTEST.RAM_SOURCE.PHYSICAL_WATCHDOG_REQUIRED");
        MaterialLifetime=materialLifetime;
        quoteSource=$"{resources.EmulatorClock.IsolationScope}/Databento/GLBX.MDP3/{resources.Instrument.Publisher}/{resources.Instrument.Instrument}/PreparedHistorical";
        resources.Work.RequireBinding(resources.Clock,resources.Barrier);
        executions=new(resources.Source,resources.Clock,settings.MaximumSourceFrames,resources.MaterialChanged);
        resources.Observations.BindMaterialObserver(executions);
        frame=resources.Barrier.BeginFrame(resources.Clock.Identity,
            checked(resources.Barrier.QuiescentFrameSequence(resources.Clock.Identity)+1));
        resources.ReplayBinding.BindMaterialScope(EnterCurrentFrame);
    }
    public Guid RunId=>run.RunId;
    public Guid SourceEpoch=>run.SourceEpoch;
    public string SnapshotNamespace=>settings.SnapshotNamespace;
    public string EvaluationScope=>run.RunId.ToString("D");
    public long KnowledgeCutNs=>checked((resources.Clock.GetUtcNow().UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100);
    public EsDailyTypedNativeOrigin? CurrentOrigin=>null;
    public EsDailyFactOnlyNativePublication? CurrentNativePublication=>null;
    public EsDailyRamSource RamSource=>resources.Source;
    public EsDailyTypedRamOrigin? CurrentRamOrigin {get;private set;}
    public string PhysicalClockDomain=>"PhysicalUtc";
    public long PhysicalNowNs()=>checked((physicalClock.GetUtcNow().UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100);
    public CancellationToken MaterialLifetime {get;}
    public bool ObservedDrained=>drained;
    public string? EvidencePath=>evidence;
    public long IdleCoalescedPeriodicCallbacks=>Interlocked.Read(ref idleCoalescedCallbacks);
    public int IdleCoalescingPasses=>Volatile.Read(ref idleCoalescingPasses);
    public int DispatchedTimerInstants=>Volatile.Read(ref timerCallbacks);
    public bool RequiresSourceContinuation
    {
        get { using var run=enterResidentRun?.Invoke();return fault is not null || resources.Paper.ActiveGrant is not null ||
            resources.Work.CaptureUsage().PendingReceipts!=0; }
    }
    public IDisposable EnterCurrentFrame()
    {
        MaterialLifetime.ThrowIfCancellationRequested();
        if(drained || frame is null)throw new InvalidOperationException("BACKTEST.RAM_SOURCE.OWNED_ROOT_REQUIRED");
        var run=enterResidentRun?.Invoke();
        if(run is null)return resources.Work.EnterRoot(frame);
        try { return new ResidentSourceFrame(run,resources.Work.EnterRoot(frame)); }
        catch { run?.Dispose();throw; }
    }
    sealed class ResidentSourceFrame(IDisposable? run,IDisposable frame):IDisposable
    {
        int disposed;
        public void Dispose(){if(Interlocked.Exchange(ref disposed,1)!=0)return;try{frame.Dispose();}finally{run?.Dispose();}}
    }
    void Enter(CancellationToken token)
    {
        MaterialLifetime.ThrowIfCancellationRequested(); token.ThrowIfCancellationRequested();
        if(token!=MaterialLifetime)throw new InvalidOperationException("BACKTEST.RAM_SOURCE.MATERIAL_LIFETIME_REQUIRED");
        if(Interlocked.CompareExchange(ref operation,1,0)!=0)throw new InvalidOperationException("BACKTEST.RAM_SOURCE.CONCURRENT_OPERATION");
        try
        {
            if(!drained)frame??=resources.Barrier.BeginFrame(resources.Clock.Identity,
                checked(resources.Barrier.QuiescentFrameSequence(resources.Clock.Identity)+1));
        }
        catch {Volatile.Write(ref operation,0);throw;}
    }
    void Failed(Exception error)=>fault??=error;
    static decimal Price(EsDailyNumber value)=>decimal.Parse(value.ExactText??throw new InvalidDataException("Prepared exact decimal required."),NumberStyles.Number,CultureInfo.InvariantCulture);
}
