using TomasAI.IFM.Application.EventProjector;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History.Actor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventProjector;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History;

/// <summary>Qualifies queryable source views after commit; business publication belongs to the application coordinator.</summary>
public sealed class EsDailyHistoryEventProjector(ICommandActorContext<EsDailyStrategyHistoryCommandActor> context,
    EventProjectorReliabilityOptions? options = null) : ConventionalEventProjector<EsDailyStrategyHistoryCommandActor>(
        ((IEsDailyStrategyHistoryCommandContext)context).DurableReplayQueue,
        ((IEsDailyStrategyHistoryCommandContext)context).DbEventSource,
        ((IEsDailyStrategyHistoryCommandContext)context).Logger, EsDailyProjectorReliability.For(nameof(EsDailyHistoryEventProjector), options))
{
    public override IReadOnlyCollection<EventProjectionDescriptor> ProjectionDescriptors { get; } =
        [new EventProjectionDescriptor(typeof(EsDailyHistoryStateSnapshottedEvent), EventProjectionIdempotencyStrategy.NaturalKeyMutation,
            async (fact, execution) =>
            {
                var expected = (EsDailyHistoryStateSnapshottedEvent)fact;
                var view = await context.Container.Resolve<EsDailySourceReadStore>().HistoryAsync(expected.EntityId, execution.CancellationToken).ConfigureAwait(false);
                if (view is null || view.Revision < expected.Definition.Revision)
                    throw new InvalidOperationException("ES_DAILY.HISTORY_COMMITTED_VIEW_MISSING");
                return new EventProjectionApplyResult(EventProjectionApplyOutcome.Applied);
            }, _ => null, (_, _) => null, publishProcessingEvent: false, useDurableReplay: true, publishTerminalEvent: false)
                .WithReadModelRebuild(static (_, _) => Task.CompletedTask),
         new EventProjectionDescriptor(typeof(EsDailyGuardCalibratedEvent), EventProjectionIdempotencyStrategy.NaturalKeyMutation,
            async (fact, execution) =>
            {
                var expected = (EsDailyGuardCalibratedEvent)fact;
                var view = await context.Container.Resolve<EsDailySourceReadStore>().HistoryAsync(expected.EntityId, execution.CancellationToken).ConfigureAwait(false);
                if (view?.Calibrations.Any(value => value.Id == expected.Id) != true)
                    throw new InvalidOperationException("ES_DAILY.GUARD_COMMITTED_VIEW_MISSING");
                return new EventProjectionApplyResult(EventProjectionApplyOutcome.Applied);
            }, _ => null, (_, _) => null, publishProcessingEvent: false, useDurableReplay: true, publishTerminalEvent: false)
                .WithReadModelRebuild(static (_, _) => Task.CompletedTask)];
}
