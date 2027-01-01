using System.Collections.Immutable;
using System.Globalization;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.Selection;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Explicit technical ownership for one qualified session. It grants no financial capability.</summary>
public sealed record EsDailySnapshotNonfinancialRoleOptions(
    string RoleId, string Namespace, string EvaluationScopeId, string Contract, DateOnly ValueDate,
    string PhysicalClockDomain, DateTimeOffset AdmissionExpiresUtc, TimeSpan MaximumLifetime,
    TimeSpan GroupDeadline, int MaximumGroups, int MaximumClaims, int MaximumPreparedItems,
    long MaximumPreparedBytes)
{
    public void Validate(DateTimeOffset now)
    {
        foreach (var value in new[] { RoleId, Namespace, EvaluationScopeId, Contract, PhysicalClockDomain })
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (AdmissionExpiresUtc.Offset != TimeSpan.Zero || AdmissionExpiresUtc <= now
            || MaximumLifetime <= TimeSpan.Zero || GroupDeadline <= TimeSpan.Zero
            || GroupDeadline > MaximumLifetime || MaximumGroups <= 0 || MaximumClaims <= 0
            || MaximumPreparedItems <= 0 || MaximumPreparedBytes <= 0)
            throw new ArgumentException("ES_DAILY.NORMAL_ROLE.EXPLICIT_FINITE_BOUNDS_REQUIRED");
    }
}

/// <summary>
/// A single immutable session owner, not an automatic session rotator. Retirement never resets claims
/// into an active session. The composition owner must authorize a genuinely new qualified session.
/// No broker, account reader, commit API, source read or executable delegate is retained here.
/// </summary>
public sealed class EsDailySnapshotNonfinancialRole : IEsDailySnapshotSelectionBinding,
    IEsDailySnapshotPostDecisionHandoff, IEsDailySnapshotPhysicalClock, IDisposable
{
    readonly TimeProvider time;
    readonly long started;
    readonly object gate = new();
    readonly Dictionary<string, DateTimeOffset> deadlines = new(StringComparer.Ordinal);
    readonly EsDailySnapshotSelectionCoordinator selection;
    readonly EsDailySnapshotOpeningHandoff collector;
    bool retired;
    bool admissionExpired;

    public EsDailySnapshotNonfinancialRole(EsDailySnapshotNonfinancialRoleOptions options,
        TimeProvider physicalTime, EsDailyCanonicalLimits limits,
        Action<EsDailySnapshotOpeningReceipt> observe)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(physicalTime);
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(observe);
        options.Validate(physicalTime.GetUtcNow());
        Options = options;
        time = physicalTime;
        started = time.GetTimestamp();
        selection = new(time, Deadline, limits, options.MaximumGroups, options.MaximumClaims);
        Preparation = new EsDailySnapshotOpeningPreparation();
        Capability = new EsDailyHandoffCapability(options.RoleId, true, false);
        collector = new(Preparation, Capability, options.MaximumPreparedItems,
            options.MaximumPreparedBytes, observe);
    }

    public EsDailySnapshotNonfinancialRoleOptions Options { get; }
    public IEsDailySnapshotOpeningPreparation Preparation { get; }
    public EsDailyHandoffCapability Capability { get; }
    public string PhysicalClockDomain => Options.PhysicalClockDomain;
    public EsDailyClockMapping Mapping => EsDailySnapshotPhysicalClock.IdentityMapping(PhysicalClockDomain);
    public long PhysicalNowNs() => checked((time.GetUtcNow().UtcTicks - DateTime.UnixEpoch.Ticks) * 100);
    public ImmutableArray<EsDailySnapshotOpeningReceipt> Collected => collector.Collected;

    public DateTimeOffset Deadline(EsDailyStrategySnapshot snapshot)
    {
        lock (gate)
        {
            RequireActive(snapshot);
            if (deadlines.TryGetValue(snapshot.Identity.GroupId, out var prior)) return prior;
            // Never evict an original deadline and silently rearm a replayed group.
            if (deadlines.Count >= Options.MaximumGroups)
                throw new InvalidOperationException("ES_DAILY.NORMAL_ROLE.GROUP_CAPACITY");
            var remaining = Options.MaximumLifetime - time.GetElapsedTime(started);
            var local = time.GetUtcNow() + (remaining < Options.GroupDeadline ? remaining : Options.GroupDeadline);
            var deadline = local < Options.AdmissionExpiresUtc ? local : Options.AdmissionExpiresUtc;
            deadlines.Add(snapshot.Identity.GroupId, deadline);
            return deadline;
        }
    }

    public ValueTask<EsDailyOperatorResult> ResolveAsync(EsDailyStrategySnapshot snapshot,
        EsDailyEconomicAssessment? assessment, ImmutableArray<EsDailyOperatorResult> priorResults,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate) RequireActive(snapshot);
        return selection.ResolveAsync(snapshot, assessment, priorResults, cancellationToken);
    }

    public ValueTask ObserveTerminalAsync(EsDailyStrategySnapshot snapshot,
        ImmutableArray<EsDailyOperatorResult> actualResults, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate) RequireActive(snapshot);
        return selection.ObserveTerminalAsync(snapshot, actualResults, cancellationToken);
    }

    public ValueTask ObserveWorkflowFailureAsync(EsDailyStrategySnapshot snapshot,
        ImmutableArray<EsDailyOperatorResult> actualPrefix,EsDailySnapshotObserverFailure failure,CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock(gate) RequireActive(snapshot);
        return selection.ObserveWorkflowFailureAsync(snapshot,actualPrefix,failure,cancellationToken);
    }

    public ValueTask DispatchAsync(EsDailyStrategySnapshot snapshot,
        ImmutableArray<EsDailyOperatorResult> actualResults, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate) RequireActive(snapshot);
        return collector.DispatchAsync(snapshot, actualResults, cancellationToken);
    }

    void RequireActive(EsDailyStrategySnapshot snapshot)
    {
        ObjectDisposedException.ThrowIf(retired, this);
        if (admissionExpired || time.GetUtcNow() >= Options.AdmissionExpiresUtc || time.GetElapsedTime(started) >= Options.MaximumLifetime)
        {
            admissionExpired = true;
            throw new InvalidOperationException("ES_DAILY.NORMAL_ROLE.EXPIRED");
        }
        if (snapshot.Identity.Namespace != Options.Namespace || snapshot.Identity.EvaluationScopeId != Options.EvaluationScopeId)
            throw new InvalidDataException("ES_DAILY.NORMAL_ROLE.SCOPE_MISMATCH");
        var session = snapshot.InstrumentSession.Value;
        // Missing business facts must still reach all five operators. Only contradictory present
        // session identity is a technical ownership violation; no eligibility is decided here.
        if (session?.Contract is { Status: EsDailyFieldStatus.Present, Value: not null } contract
            && contract.Value != Options.Contract
            || session?.ValueDate is { Status: EsDailyFieldStatus.Present, Value: not null } date
            && date.Value != Options.ValueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
            throw new InvalidDataException("ES_DAILY.NORMAL_ROLE.SESSION_MISMATCH");
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (retired) return;
            retired = true;
            // No reset/reinitialization method exists. This disposed owner cannot reopen claims.
        }
        // Preserve coordinator->deadline lock order while retiring pending groups.
        selection.Dispose();
    }
}
