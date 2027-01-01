using System.Collections.Immutable;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;

namespace IFM.Qualification.EsDailyLiveSource;

public sealed record EconomicParticipation(string Strategy,string Participation,string ReasonCode,string Explanation);
public sealed record ProcessedDecision(string Operator, string Status, string? BusinessDecision, string ReasonCode, string Explanation)
{
    public ImmutableArray<EconomicParticipation> EconomicAssessments { get; init; } = [];
}
public sealed record ObservedOutcome(long? OriginalOrdinal, long? EventNs, long? GeneratedNs, string? PublicationKind,
    string RouteKind, string RouteCode, string RouteDescription, string? Strategy, int Snapshots,
    ImmutableArray<ProcessedDecision> Decisions, bool AnySnapshotHasContentHash);

public static class QualificationOutcomeSemantics
{
    public static bool IsError(ProcessedDecision decision) =>
        decision.Status is "Failed" or "TimedOut" or "Interrupted" ||
        decision.BusinessDecision is "InputUnavailable" or "ConfigurationUnavailable" or "NoDecision";
}

/// <summary>Bounded in-memory observation only. Encoding/writing happen after the source host joins.</summary>
public sealed class OutcomeRecorder
{
    readonly object gate = new();
    readonly List<ObservedOutcome> items = [];
    TaskCompletionSource<bool> changed = NewSignal();
    public const int MaximumOutcomes = 4096;
    public int Count { get { lock (gate) return items.Count; } }
    public ImmutableArray<ObservedOutcome> Snapshot() { lock (gate) return items.ToImmutableArray(); }
    static TaskCompletionSource<bool> NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    public void Observe(EsDailyTypedLiveOutcome outcome)
    {
        var workflow = outcome.Workflow;
        var recorded = new ObservedOutcome(outcome.Trigger.SourceOrdinal, outcome.Trigger.EventNs,
            outcome.Trigger.GeneratedNs, outcome.Trigger.PublicationKind, outcome.Routing.Kind.ToString(),
            outcome.Routing.Code, outcome.Routing.Description, outcome.Routing.Strategy?.ToString(),
            workflow?.SnapshotCount ?? 0,
            workflow?.Decisions.Select(d => new ProcessedDecision(d.Operator.ToString(), d.ExecutionStatus.ToString(),
                d.BusinessDecision?.ToString(), d.ReasonCode, d.Explanation) {
                    EconomicAssessments = d.Payload is EsDailyRuntimeSelectionPayload selection
                        ? selection.Evidence.Assessments.Select(a => new EconomicParticipation(a.Snapshot.Strategy.ToString(),a.Participation.ToString(),a.ReasonCode,a.Explanation)).ToImmutableArray() : []
                }).ToImmutableArray() ?? [],
            workflow?.Group.Snapshots.Any(s => s.Facts.SnapshotHash is not null) == true);
        TaskCompletionSource<bool> signal;
        lock (gate)
        {
            if (items.Count >= MaximumOutcomes) throw new InvalidDataException("IN04 observation capacity exceeded.");
            items.Add(recorded); signal = changed; changed = NewSignal();
        }
        signal.TrySetResult(true);
    }
    public async Task WaitForChangeAsync(int previousCount, CancellationToken token)
    {
        Task next;
        lock (gate) { if (items.Count > previousCount) return; next = changed.Task; }
        await next.WaitAsync(TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
    }
}
