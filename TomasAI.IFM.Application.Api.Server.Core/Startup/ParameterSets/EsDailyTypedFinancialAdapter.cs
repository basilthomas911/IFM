using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Actual host-owned ports. Construction starts no effects. The material token and join outlive UI cancellation.
/// Join must prove actual owner closure/reconciliation, or throw and retain the financial scope. It never replays strategy.</summary>
public sealed class EsDailyTypedFinancialBinding
{
    public Func<EsDailySnapshotCaptureTrigger, CancellationToken, ValueTask<EsDailySnapshotAuxiliaryPublication>> ReadAuthorityAsync { get; }
    public IEsDailySnapshotDecisionSink Audit { get; }
    public Func<CancellationToken, Task<EsDailyAuditSinkStatus>> DrainAuditAsync { get; }
    public IEsDailySnapshotPostDecisionHandoff Handoff { get; }
    public Func<CancellationToken, ValueTask> JoinFinancialOwnerAsync { get; }
    public CancellationToken MaterialLifetime { get; }
    /// <summary>Only the versioned normal proposal route may opt in: full immutable evidence is durably carried by the financial proposal, not a global audit drain.</summary>
    public Func<EsDailyRuntimeGroupResult, bool>? ObserveRuntime { get; }
    public bool UsesDurableProposalEvidence => ObserveRuntime is not null;
    public EsDailyTypedAsyncHandoff? AsyncHandoff { get; }
    public Func<EsDailySnapshotCaptureTrigger, EsDailySnapshotAuxiliaryPublication>? ReadCachedAuthority { get; }
    public Func<EsDailySnapshotCaptureTrigger, EsDailyWaveFinancialInput>? ReadCachedPositionState { get; }
    public Func<EsDailySnapshotCaptureTrigger, EsDailyTypedFinancialCapture>? ReadCachedFinancialInput { get; }
    int pendingMaterial;
    public bool RequiresFinancialJoin => Volatile.Read(ref pendingMaterial) != 0;

    public EsDailyTypedFinancialBinding(
        Func<EsDailySnapshotCaptureTrigger, CancellationToken, ValueTask<EsDailySnapshotAuxiliaryPublication>> readAuthorityAsync,
        IEsDailySnapshotDecisionSink audit, Func<CancellationToken, Task<EsDailyAuditSinkStatus>> drainAuditAsync,
        IEsDailySnapshotPostDecisionHandoff handoff, Func<CancellationToken, ValueTask> joinFinancialOwnerAsync,
        CancellationToken materialLifetime, bool initiallyRequiresFinancialJoin = false,
        Func<EsDailyRuntimeGroupResult, bool>? observeRuntime = null, EsDailyTypedAsyncHandoff? asyncHandoff = null, Func<EsDailySnapshotCaptureTrigger, EsDailySnapshotAuxiliaryPublication>? readCachedAuthority = null,
        Func<EsDailySnapshotCaptureTrigger, EsDailyWaveFinancialInput>? readCachedPositionState = null,
        Func<EsDailySnapshotCaptureTrigger, EsDailyTypedFinancialCapture>? readCachedFinancialInput = null)
    {
        ArgumentNullException.ThrowIfNull(readAuthorityAsync); ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(drainAuditAsync); ArgumentNullException.ThrowIfNull(handoff);
        ArgumentNullException.ThrowIfNull(joinFinancialOwnerAsync);
        ReadAuthorityAsync = readAuthorityAsync; Audit = audit; DrainAuditAsync = drainAuditAsync;
        Handoff = handoff; JoinFinancialOwnerAsync = joinFinancialOwnerAsync; MaterialLifetime = materialLifetime;
        pendingMaterial = initiallyRequiresFinancialJoin ? 1 : 0;
        ObserveRuntime = observeRuntime;
        AsyncHandoff = asyncHandoff; ReadCachedAuthority = readCachedAuthority; ReadCachedPositionState = readCachedPositionState; ReadCachedFinancialInput = readCachedFinancialInput;
        if (observeRuntime is not null && readCachedAuthority is null && readCachedFinancialInput is null) throw new ArgumentException("Typed async mode requires an explicit synchronous financial cache reader.");
    }

    /// <summary>Called after confirmed decisions/audit. A lost reply remains owned by finance, independently of UI Stop.</summary>
    public async ValueTask DispatchAsync(EsDailyStrategySnapshot snapshot, ImmutableArray<EsDailyOperatorResult> decisions, CancellationToken admission)
    {
        admission.ThrowIfCancellationRequested();
        MaterialLifetime.ThrowIfCancellationRequested();
        Volatile.Write(ref pendingMaterial, 1);
        await Handoff.DispatchAsync(snapshot, decisions, MaterialLifetime).ConfigureAwait(false);
    }

    public void MarkMaterialAccepted() => Volatile.Write(ref pendingMaterial, 1);
    public async ValueTask JoinAsync()
    {
        if (!RequiresFinancialJoin) return;
        if (AsyncHandoff is not null) await AsyncHandoff.JoinAdmissionAsync(MaterialLifetime).ConfigureAwait(false);
        await JoinFinancialOwnerAsync(MaterialLifetime).ConfigureAwait(false);
        Volatile.Write(ref pendingMaterial, 0);
    }
}

public enum EsDailyTypedRecordingState { NotRequested, Pending, Confirmed, Failed }
public sealed record EsDailyTypedApplicationResult(EsDailyTypedEvaluation Evaluation, EsDailyRuntimeWireGroup? RecordedGroup,
    bool FinancialExecutionEnabled, EsDailyTypedRecordingState RecordingState = EsDailyTypedRecordingState.NotRequested,
    string? RecordingFailure = null, string? FinancialInputFailure = null, EsDailyAsyncHandoffState? FinancialHandoff = null);

/// <summary>Shared application boundary around the existing evaluator and financial handoff. Disabled by default.
/// One instance per backtest Run or live session; no waiting entry queue, strategy replay or ownership of exit processing.</summary>
public sealed class EsDailyTypedFinancialAdapter(EsDailyTypedWorkflowSession session, EsDailyCanonicalLimits limits, EsDailyTypedFinancialBinding? financial = null)
{
    int active;
    bool complete;
    public bool FinancialExecutionEnabled => financial is not null;
    public bool RequiresFinancialJoin => financial?.RequiresFinancialJoin == true;
    public EsDailyTypedEvaluation? LastEvaluation { get; private set; }
    public Action<EsDailyRuntimeGroupResult>? SubmissionProgress {get;set;}
    public long SubmissionProgressFailures {get;private set;}

    public async ValueTask<EsDailyTypedApplicationResult> EvaluateAsync(EsDailySnapshotCaptureTrigger trigger,
        EsDailyTypedSnapshotInputs inputs, CancellationToken token = default, IEsDailyRuntimeSourceAudit? sourceAudit = null)
    {
        if (Interlocked.CompareExchange(ref active, 1, 0) != 0)
            return ObserveBlockedDuringPending(trigger, inputs, token, sourceAudit);
        try
        {
            if (complete) throw new InvalidOperationException("ES_DAILY.TYPED.RUN_COMPLETED");
            token.ThrowIfCancellationRequested();
            if (financial is null)
            {
                LastEvaluation = session.Evaluate(trigger, inputs, token, sourceAudit);
                return new(LastEvaluation, null, false);
            }
            EsDailySnapshotAuxiliaryPublication? authority = null;
            string? financialFailure = inputs.FinancialBlockReason;
            string? admissionBlockReason = null;
            // Production pins the financial authority and position revision together in one synchronous
            // cache capture. No independent second read may replace that version during this wave.
            EsDailyWaveFinancialInput? positionInput = null;
            if (financial.ReadCachedFinancialInput is { } captureReader)
            {
                try
                {
                    var captured = captureReader(trigger);
                    authority = captured.AuthorityPublication ?? throw new InvalidDataException("Cached authority publication unavailable.");
                    positionInput = captured.PositionInput ?? throw new InvalidDataException("Cached position publication unavailable.");
                }
                catch (Exception error) when (!token.IsCancellationRequested)
                {
                    authority = null;
                    var reason = "Actual financial capture unavailable: " + error.GetType().Name;
                    positionInput = new() { Reason = reason };
                    financialFailure = (financialFailure is null ? "" : financialFailure + "; ") + reason;
                }
            }
            else
            {
                // Compatibility bindings retain their old explicit readers; the current RAM composition
                // always supplies the combined capture above.
                if (financial.ReadCachedPositionState is { } positionReader)
                {
                    try { positionInput = positionReader(trigger) ?? throw new InvalidDataException("Financial position publication unavailable."); }
                    catch (Exception error) when (!token.IsCancellationRequested)
                    {
                        var reason = "Actual financial position unavailable: " + error.GetType().Name;
                        positionInput = new() { Reason = reason };
                        financialFailure = (financialFailure is null ? "" : financialFailure + "; ") + reason;
                    }
                }
                try { authority = financial.ReadCachedAuthority is { } cached ? cached(trigger) : await financial.ReadAuthorityAsync(trigger, token).ConfigureAwait(false); }
                catch (Exception error) when (!token.IsCancellationRequested)
                { financialFailure = (financialFailure is null ? "" : financialFailure + "; ") + "Actual financial observation unavailable: " + error.GetType().Name + "; handoff disabled for this group."; }
            }
            if (positionInput is not null && (positionInput.AdmissionState != EsDailyStrategyAdmissionState.Normal ||
                positionInput.PositionState == EsDailyWavePositionState.UnavailableUnresolved))
                admissionBlockReason = positionInput.AdmissionState != EsDailyStrategyAdmissionState.Normal
                    ? positionInput.AdmissionState.ToString() + ": " + (positionInput.Reason ?? "Normal entry admission is disabled.")
                    : positionInput.Reason ?? "Financial position is unavailable or unresolved; entry admission is disabled.";
            inputs = EsDailyTypedSnapshotInputs.WithActualFinancialAuthority(trigger, inputs.Source, inputs.Publications, [], authority) with
            { PreparedSource = inputs.PreparedSource, NativeOrigin = inputs.NativeOrigin, RamOrigin = inputs.RamOrigin, FinancialBlockReason = inputs.FinancialBlockReason, WaveFinancialInput = positionInput, FinancialExecutionDisabled = false, EnabledStrategies = inputs.EnabledStrategies };
            var evaluated = session.Evaluate(trigger, inputs, token, sourceAudit, refreshFinancialAuthority: true);
            LastEvaluation = evaluated;
            if (financial.UsesDurableProposalEvidence)
                return await ObserveAndWaitAsync(evaluated, financialFailure, admissionBlockReason, token).ConfigureAwait(false);
            // Cold persistence/handoff boundary: hashing/encoding is never inside typed evaluation.
            EsDailyRuntimeWireGroup? wire = null;
            var recording = EsDailyTypedRecordingState.Pending;
            try
            {
                // An undrained group blocks more audit enqueue and financial handoff, never strategy calculation.
                RequireDrained(await financial.DrainAuditAsync(token).ConfigureAwait(false), accepting: true);
                wire = EsDailyRuntimeWireMaterializer.Materialize(evaluated.Runtime, limits, new EsDailyRuntimePayloadMaterializer());
                foreach (var snapshot in wire.Snapshots) await financial.Audit.RecordSnapshotAsync(snapshot, token).ConfigureAwait(false);
                foreach (var decision in wire.Decisions)
                    await financial.Audit.RecordAsync(wire.Snapshots.Single(s => s.Identity == decision.Identity), decision, token).ConfigureAwait(false);
                if (wire.Decisions.Any(RequiresHandoff))
                {
                    RequireDrained(await financial.DrainAuditAsync(token).ConfigureAwait(false), accepting: true);
                    recording = EsDailyTypedRecordingState.Confirmed;
                }
            }
            catch (Exception error) when (!token.IsCancellationRequested)
            {
                // Preserve business decisions; recording failure is not a NoTrade classification.
                return new(evaluated, wire, true, EsDailyTypedRecordingState.Failed,
                    "Recording boundary failed: " + error.GetType().Name + "; financial handoff not attempted.", financialFailure);
            }
            if (financialFailure is null && admissionBlockReason is null)
            foreach (var snapshot in wire!.Snapshots)
            {
                var decisions = wire.Decisions.Where(d => d.Identity == snapshot.Identity).ToImmutableArray();
                if (decisions.Any(RequiresHandoff)) await financial.DispatchAsync(snapshot, decisions, token).ConfigureAwait(false);
            }
            return new(evaluated, wire, true, recording, FinancialInputFailure: financialFailure);
        }
        finally { Volatile.Write(ref active, 0); }
    }

    EsDailyTypedApplicationResult ObserveBlockedDuringPending(EsDailySnapshotCaptureTrigger trigger,
        EsDailyTypedSnapshotInputs inputs,CancellationToken token,IEsDailyRuntimeSourceAudit? sourceAudit)
    {
        token.ThrowIfCancellationRequested();
        if(financial?.AsyncHandoff?.IsPending!=true)
            throw new InvalidOperationException("ES_DAILY.TYPED.GROUP_BUSY_NO_QUEUE");
        var position=financial.ReadCachedFinancialInput?.Invoke(trigger).PositionInput
            ??financial.ReadCachedPositionState?.Invoke(trigger);
        if(position is null)throw new InvalidOperationException("ES_DAILY.TYPED.PENDING_PUBLICATION_REQUIRED");
        var evaluated=session.Evaluate(trigger,inputs with{WaveFinancialInput=position},token,sourceAudit);
        if(evaluated.Runtime.Group.Routing?.Kind!=TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing.EsDailyRouteKind.BlockedNoTrade)
            throw new InvalidOperationException("ES_DAILY.TYPED.PENDING_GATE_CHANGED");
        // A later trigger is consumed once, never queued behind the pending broker reply.
        bool recorded;
        try{recorded=financial.ObserveRuntime?.Invoke(evaluated.Runtime)==true;}catch{recorded=false;}
        return new(evaluated,null,true,recorded?EsDailyTypedRecordingState.Pending:EsDailyTypedRecordingState.Failed,
            recorded?null:"Best-effort blocked-entry audit unavailable.");
    }

    /// <summary>Host shutdown/Run completion must join material ownership before disposing its financial scope.
    /// If joining fails this method leaves RequiresFinancialJoin true for retention and blocks no independent exit feed.</summary>
    public async ValueTask CompleteAsync(CancellationToken token = default)
        =>await CompleteCoreAsync(token,true).ConfigureAwait(false);

    /// <summary>Resident financial completion is independent of best-effort audit persistence.</summary>
    public ValueTask CompleteFinancialAsync(CancellationToken token=default)=>CompleteCoreAsync(token,false);

    async ValueTask CompleteCoreAsync(CancellationToken token,bool joinAudit)
    {
        if (Interlocked.CompareExchange(ref active, 1, 0) != 0)
            throw new InvalidOperationException("ES_DAILY.TYPED.GROUP_BUSY_NO_QUEUE");
        try
        {
            if (complete) return;
            if (financial is not null)
            {
                var lifetime = RequiresFinancialJoin ? financial.MaterialLifetime : token;
                if (RequiresFinancialJoin) await financial.JoinAsync().ConfigureAwait(false);
                if(joinAudit){var audit = await financial.DrainAuditAsync(lifetime).ConfigureAwait(false);
                if (financial.UsesDurableProposalEvidence)
                {
                    // Best-effort recording failures are reported separately; actual writer tasks still must join.
                    if (audit.RetainedItems != 0 || audit.ActiveAppends != 0 || audit.UnjoinedAppends != 0)
                        throw new InvalidOperationException("ES_DAILY.TYPED.AUDIT_OWNER_UNJOINED");
                }
                else RequireDrained(audit, accepting: false);
                }
            }
            complete = true;
        }
        finally { Volatile.Write(ref active, 0); }
    }

    async ValueTask<EsDailyTypedApplicationResult> ObserveAndWaitAsync(EsDailyTypedEvaluation evaluated, string? financialFailure, string? admissionBlockReason, CancellationToken token)
    {
        EsDailyAsyncHandoffState? handoff = null;
        if (evaluated.Runtime.Decisions.Any(d => d.Operator == EsDailyOperator.RiskManagement &&
            d.ExecutionStatus == EsDailyExecutionStatus.Evaluated && d.BusinessDecision == EsDailyBusinessDecision.RiskApproved))
        {
            var blocked = admissionBlockReason ?? financialFailure;
            handoff = blocked is not null
                ? new("Rejected", evaluated.Runtime.Group.GroupId, blocked)
                : financial!.AsyncHandoff?.TrySubmit(evaluated.Runtime, token)
                    ?? new("Rejected", evaluated.Runtime.Group.GroupId, "AsyncFinancialOwnerUnavailable");
            if (handoff.Phase == "Pending")
            {
                financial!.MarkMaterialAccepted();
                var pending=evaluated with{Runtime=evaluated.Runtime with{FinancialHandoff=new("Pending",evaluated.Runtime.Group.GroupId,"Awaiting broker acceptance")}};
                LastEvaluation=pending;
                try{SubmissionProgress?.Invoke(pending.Runtime);}catch{SubmissionProgressFailures++;}
                // Await only the broker submission result, never a future fill or the audit writer.
                // Independent financial ownership and callbacks outlive UI cancellation.
                try
                {
                    await financial.AsyncHandoff!.JoinAdmissionAsync(financial.MaterialLifetime).ConfigureAwait(false);
                    handoff = financial.AsyncHandoff.State;
                }
                catch (Exception error)
                {
                    handoff = new("Unknown", evaluated.Runtime.Group.GroupId, "Broker submission outcome unresolved: " + error.GetType().Name);
                }
            }
            // Input snapshots and operator results stay unchanged. This wave's handoff result is
            // separate immutable metadata, captured before best-effort cold audit is queued.
            evaluated = evaluated with { Runtime = evaluated.Runtime with
                { FinancialHandoff = new(handoff.Phase, handoff.GroupId ?? evaluated.Runtime.Group.GroupId, handoff.Reason) } };
            LastEvaluation = evaluated;
        }
        bool accepted;
        try { accepted = financial!.ObserveRuntime!(evaluated.Runtime); } catch (Exception) { accepted = false; }
        return new(evaluated, null, true, accepted ? EsDailyTypedRecordingState.Pending : EsDailyTypedRecordingState.Failed,
            accepted ? null : "Best-effort audit unavailable; financial evidence has its separate owner.", financialFailure, handoff);
    }

    static bool RequiresHandoff(EsDailyOperatorResult result) => result.Operator == EsDailyOperator.RiskManagement &&
        result.ExecutionStatus == EsDailyExecutionStatus.Evaluated && result.BusinessDecision == EsDailyBusinessDecision.RiskApproved;

    static void RequireDrained(EsDailyAuditSinkStatus status, bool accepting)
    {
        if (accepting && !status.Accepting || status.RetainedItems != 0 || status.ActiveAppends != 0 || status.UnjoinedAppends != 0 ||
            status.Dropped != 0 || status.AppendUnconfirmed != 0 || status.DeliveryUnconfirmed != 0)
            throw new InvalidOperationException("ES_DAILY.TYPED.AUDIT_UNCONFIRMED_NO_HANDOFF");
    }
}
