using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventProjector;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session;

/// <summary>Only committed, capacity-owning decisions may enter the ordinary financial workflow.</summary>
public sealed class EsDailyOpeningDispatch(IEsDailyOpeningPreparation preparation, IActorService actors)
{
    public async Task DispatchAsync(EsDailySessionStateSnapshottedEvent source, ProjectionExecutionContext execution)
    {
        var definition = source.Definition;
        if (definition.Activation.CaptureOnly || definition.CapacityDecisionId is not { } decisionId) return;
        if (!source.NewDecisionIds.Contains(decisionId)) return;
        if (execution.EventId <= 0 || execution.StreamVersion <= 0)
            throw new InvalidOperationException("ES_DAILY.OPENING_SOURCE_NOT_COMMITTED");
        var decision = definition.Decisions.Single(value => value.Id == decisionId);
        if (!decision.Accepted) throw new InvalidOperationException("ES_DAILY.OPENING_SOURCE_REJECTED");
        var evidence = new EsDailyEntryEvidence
        {
            DecisionEventLogId = execution.EventId, DecisionStreamVersion = execution.StreamVersion,
            DecisionSourceEventId = source.Id, SessionId = source.EntityId, Decision = decision,
            EntryWindowEndUtc = EsDailyDecisionSourceVerifier.EntryWindowEnd(definition.Activation, decision)
                ?? throw new InvalidOperationException("ES_DAILY.OPENING_POLICY_UNKNOWN"),
            FlattenAtUtc = definition.Activation.FlattenUtc, Portfolio = definition.Activation.Portfolio,
            AssignmentId = definition.Activation.AssignmentId, AssignmentRevision = definition.Activation.AssignmentRevision,
            CalendarVersion = definition.Activation.CalendarVersion, SourceEpoch = definition.Activation.SourceEpoch
        };
        var request = await preparation.PrepareAsync(source, evidence, execution.CancellationToken).ConfigureAwait(false);
        var result = await actors.RequestAsync<ExecuteIntrinsicTimeStrategyWorkflowCommand, IntrinsicTimeStrategyWorkflowEntityId>(request, execution.CancellationToken).ConfigureAwait(false);
        if (!result.Success) throw new InvalidOperationException($"ES_DAILY.OPENING_WORKFLOW_REJECTED: {result.ErrorMessage}");
    }
}
