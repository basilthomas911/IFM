using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Application.Backtesting.Resident.Runner;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;

namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

/// <summary>Owns one fresh financial Run until actual normal flat/reconciliation/retirement and source/audit joins.
/// Control retains this exact object after any failure. Strategy Run can execute once; recovery never repeats it.</summary>
public sealed class BacktestingResidentFinancialScope : IBacktestingResidentFinancialScope, IBacktestingResidentFinancialReplay,IBacktestingResidentAuditOwner
{
    readonly BacktestingResidentRunContext run;
    readonly BacktestingTypedPreparedWorkflowRunner runner;
    readonly EsDailyTypedNormalFinancialComposition financial;
    readonly EsDailyTypedFinancialAdapter adapter;
    readonly IBacktestingResidentFinancialSourceOwner source;
    readonly IAsyncDisposable graph;
    readonly IReadOnlyList<EsDailySnapshotAuxiliaryPublication> runtimeConfigurations;
    readonly SemaphoreSlim completionGate = new(1, 1);
    int ran, disposed;
    bool joined;
    string? retention;
    Task? auditCompletion;
    string? auditFailure;
    public Task AuditCompletion=>Volatile.Read(ref auditCompletion)??Task.CompletedTask;
    public BacktestingResidentAuditStatus AuditStatus
    {
        get{var s=financial.AuditStatus;var failed=auditFailure is not null||s.Dropped!=0||s.AppendUnconfirmed!=0||s.DeliveryUnconfirmed!=0||s.UnjoinedAppends!=0;
        var phase=failed?"Failed":auditCompletion?.IsCompletedSuccessfully==true?"Complete":"Pending";
        return new(RunId,SourceEpoch,phase,s.RetainedItems,s.Committed,s.Finalized,s.Dropped,s.AppendUnconfirmed+s.DeliveryUnconfirmed,auditFailure){AuditEncodingVersion=s.AuditEncodingVersion,CommittedBatches=s.CommittedBatches,EncodedBytes=s.EncodedBytes,EncodeMilliseconds=s.EncodeMilliseconds,DatabaseMilliseconds=s.DatabaseMilliseconds,ActiveWriteMilliseconds=s.ActiveWriteMilliseconds};}
    }

    public BacktestingResidentFinancialScope(BacktestingResidentRunContext run, BacktestingTypedPreparedWorkflowRunner runner,
        EsDailyTypedNormalFinancialComposition financial, IBacktestingResidentFinancialSourceOwner source,
        IAsyncDisposable graph, EsDailyCanonicalLimits limits)
    {
        ArgumentNullException.ThrowIfNull(run); ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(financial); ArgumentNullException.ThrowIfNull(source); ArgumentNullException.ThrowIfNull(graph);
        if (run.RunId == Guid.Empty || run.SourceEpoch == Guid.Empty || run.RunId != source.RunId || run.SourceEpoch != source.SourceEpoch ||
            source.EvaluationScope != run.RunId.ToString("D")) throw new InvalidDataException("BACKTEST.FINANCIAL.FRESH_SCOPE_IDENTITY_REQUIRED");
        this.run = run; this.runner = runner; this.financial = financial; this.source = source; this.graph = graph;
        runtimeConfigurations = EsDailyTypedRunSelection.Apply(financial.RuntimeConfigurations,
            run.Strategies.Select(Enum.Parse<EsDailyStrategyCode>));
        adapter = new(runner.CreateFinancialSession(source.PhysicalNowNs, source.PhysicalClockDomain,
            source.SnapshotNamespace, source.EvaluationScope, runtimeConfigurations), limits, financial.Binding);
    }

    public Guid RunId => run.RunId;
    public Guid SourceEpoch => run.SourceEpoch;
    public EsDailyRamSourceKind? SourceKind => source.RamSource?.Identity.Kind;
    public string SnapshotNamespace => source.SnapshotNamespace;
    public string EvaluationScope => source.EvaluationScope;
    public long KnowledgeCutNs => source.KnowledgeCutNs;
    public CancellationToken MaterialLifetime => source.MaterialLifetime;
    public bool RequiresSourceContinuation => source.RequiresSourceContinuation;
    public BacktestingResidentFinancialView? FinancialView => (graph as IBacktestingResidentFinancialScope)?.FinancialView;
    public EsDailyTypedOriginCapture BindOrigin(EsDailySnapshotCaptureTrigger trigger, EsDailyTypedPreparedSourceCoordinate preparedSource)
        => source.RamSource is not null
            ? EsDailyTypedNativeOriginBinding.BindPreparedRam(run.RunId, trigger, preparedSource, source.CurrentRamOrigin)
            : EsDailyTypedNativeOriginBinding.Bind(run.RunId, trigger, preparedSource, source.CurrentOrigin, source.CurrentNativePublication);
    public BacktestingResidentFinancialStatus FinancialStatus
    {
        get
        {
            var audit = financial.AuditStatus;
            var drained = source.ObservedDrained && (financial.IndependentAuditPersistence || audit.RetainedItems == 0 && audit.ActiveAppends == 0 && audit.UnjoinedAppends == 0 &&
                (financial.Binding.UsesDurableProposalEvidence || audit.Dropped == 0 && audit.AppendUnconfirmed == 0 && audit.DeliveryUnconfirmed == 0));
            return new(RunId, SourceEpoch, retention is not null ? "Retained" : joined ? "Joined" : "Owned",
                true, financial.ObservedFinancialClosure, drained, joined, retention, source.EvidencePath);
        }
    }

    public async Task<BacktestingResidentRunResult> RunAsync(CancellationToken admissionToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        if (Interlocked.CompareExchange(ref ran, 1, 0) != 0) throw new InvalidOperationException("BACKTEST.FINANCIAL.STRATEGY_REPLAY_FORBIDDEN");
        using var context=(graph as IBacktestingResidentOwnedRunContext)?.EnterRunContext();
        return await runner.RunFinancialAsync(run, this, admissionToken).ConfigureAwait(false);
    }

    public async Task CompleteAsync(CancellationToken materialToken)
    {
        using var context=(graph as IBacktestingResidentOwnedRunContext)?.EnterRunContext();
        await completionGate.WaitAsync(materialToken).ConfigureAwait(false);
        try
        {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        try
        {
            // No UI cancellation is linked into the owner. Source completion drains actual work; it does not invent a quote.
            await source.PrepareCompletionAsync(source.MaterialLifetime).ConfigureAwait(false);
            using (source.EnterCurrentFrame())
                if(financial.IndependentAuditPersistence)await adapter.CompleteFinancialAsync(source.MaterialLifetime).ConfigureAwait(false);
                else await adapter.CompleteAsync(source.MaterialLifetime).ConfigureAwait(false);
            await source.JoinAsync(source.MaterialLifetime).ConfigureAwait(false);
            if (!financial.ObservedFinancialClosure || !source.ObservedDrained)
                throw new InvalidOperationException("BACKTEST.FINANCIAL.ACTUAL_OWNER_JOIN_UNCONFIRMED");
            joined = true; retention = null;
            if (!FinancialStatus.ReleaseQualified) throw new InvalidOperationException("BACKTEST.FINANCIAL.ACTUAL_RELEASE_NOT_QUALIFIED");
        }
        catch (Exception error) { retention = "BACKTEST.FINANCIAL.JOIN_FAILED:" + error.GetType().Name; throw; }
        }
        finally { completionGate.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        await completionGate.WaitAsync().ConfigureAwait(false);
        try
        {
        if (Volatile.Read(ref disposed) != 0) return;
        if (!FinancialStatus.ReleaseQualified) throw new InvalidOperationException("BACKTEST.FINANCIAL.UNJOINED_SCOPE_RETAINED");
        try {
            if(financial.IndependentAuditPersistence){
                // Owners are financially flat/retired; the remaining storage resources belong to audit cleanup.
                // No source frame or UI cancellation flows into that lifetime.
                if(ExecutionContext.IsFlowSuppressed())auditCompletion=Task.Run(FinishAuditAsync);
                else {using var suppressed=ExecutionContext.SuppressFlow();auditCompletion=Task.Run(FinishAuditAsync);}
                Volatile.Write(ref disposed,1);
            }else {await graph.DisposeAsync().ConfigureAwait(false);Volatile.Write(ref disposed,1);}
        }
        catch (Exception error) { retention = "BACKTEST.FINANCIAL.DISPOSAL_FAILED:" + error.GetType().Name; throw; }
        }
        finally { completionGate.Release(); }
    }

    async Task FinishAuditAsync()
    {
        try{using var context=(graph as IBacktestingResidentOwnedRunContext)?.EnterRunContext();
            await financial.CompleteAuditAsync(CancellationToken.None).ConfigureAwait(false);}
        catch(Exception error){auditFailure="BACKTEST.AUDIT.JOIN_FAILED:"+error.GetType().Name;throw;}
        try{await graph.DisposeAsync().ConfigureAwait(false);}
        catch(Exception error){auditFailure="BACKTEST.AUDIT.CLEANUP_FAILED:"+error.GetType().Name;throw;}
    }

    public ValueTask BeforeSourceAsync(BacktestingPreparedReplayRecord row, CancellationToken token) => source.BeforeSourceAsync(row, token);
    public ValueTask CommitSourceAsync(HistoricalNativeSourceUpdate update, CancellationToken token) => source.CommitSourceAsync(update, token);
    public ValueTask AfterSourceAsync(BacktestingPreparedReplayRecord row, CancellationToken token) => source.AfterSourceAsync(row, token);
    public void SetSubmissionProgressObserver(Action<EsDailyRuntimeGroupResult>? observer)=>adapter.SubmissionProgress=observer;

    public async ValueTask<EsDailyTypedApplicationResult> EvaluateAsync(EsDailySnapshotCaptureTrigger trigger, EsDailyTypedSnapshotInputs inputs,
        CancellationToken token, IEsDailyRuntimeSourceAudit? sourceAudit)
    {
        using var frame = source.EnterCurrentFrame();
        if (runtimeConfigurations.Count != 0)
            inputs = inputs with { Publications = inputs.Publications.Concat(runtimeConfigurations).ToArray() };
        return await adapter.EvaluateAsync(trigger, inputs, token, sourceAudit).ConfigureAwait(false);
    }
}
