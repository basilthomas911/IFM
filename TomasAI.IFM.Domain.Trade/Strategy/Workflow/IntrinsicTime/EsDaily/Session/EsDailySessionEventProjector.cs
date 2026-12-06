using TomasAI.IFM.Application.EventProjector;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session.Actor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventProjector;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session;

/// <summary>Committed session views and receipt handoffs; replay rebuilds views without creating market inputs.</summary>
public sealed class EsDailySessionEventProjector : ConventionalEventProjector<EsDailyStrategySessionCommandActor>
{
    readonly IReadOnlyCollection<EventProjectionDescriptor> descriptors;
    public EsDailySessionEventProjector(ICommandActorContext<EsDailyStrategySessionCommandActor> context, EventProjectorReliabilityOptions? options = null)
        : base(((IEsDailyStrategySessionCommandContext)context).DurableReplayQueue,
            ((IEsDailyStrategySessionCommandContext)context).DbEventSource, ((IEsDailyStrategySessionCommandContext)context).Logger,
            EsDailyProjectorReliability.For(nameof(EsDailySessionEventProjector), options))
    {
        descriptors = [new EventProjectionDescriptor(typeof(EsDailySessionStateSnapshottedEvent), EventProjectionIdempotencyStrategy.NaturalKeyMutation,
            async (fact, execution) =>
            {
                var snapshot = (EsDailySessionStateSnapshottedEvent)fact;
                var view = await context.Container.Resolve<EsDailySourceReadStore>().SessionAsync(snapshot.EntityId, execution.CancellationToken).ConfigureAwait(false);
                if (view is null || view.Revision < snapshot.Definition.Revision)
                    throw new InvalidOperationException("ES_DAILY.SESSION_COMMITTED_VIEW_MISSING");
                if (!snapshot.Definition.Activation.CaptureOnly && snapshot.NewDecisionIds.Length != 0)
                    await context.Container.Resolve<EsDailyOpeningDispatch>().DispatchAsync(snapshot, execution).ConfigureAwait(false);
                return new EventProjectionApplyResult(EventProjectionApplyOutcome.Applied);
            }, _ => null, (_, _) => null, publishProcessingEvent: false, useDurableReplay: true, publishTerminalEvent: false)
                .WithReadModelRebuild(static (_, _) => Task.CompletedTask),
          new EventProjectionDescriptor(typeof(EsDailyFramesObservedEvent), EventProjectionIdempotencyStrategy.NaturalKeyMutation,
            async (fact, execution) =>
            {
                var batch = (EsDailyFramesObservedEvent)fact;
                var session = await context.Container.Resolve<EsDailySourceReadStore>().SessionAsync(batch.EntityId, execution.CancellationToken).ConfigureAwait(false);
                if (session?.Activation.CaptureOnly == false)
                    await context.Container.Resolve<EsDailyPositionMonitorDispatch>().DispatchAsync(batch, execution).ConfigureAwait(false);
                return new EventProjectionApplyResult(EventProjectionApplyOutcome.Applied);
            },
            _ => null, (_, _) => null, publishProcessingEvent: false, useDurableReplay: true, publishTerminalEvent: false)
                .WithReadModelRebuild(static (_, _) => Task.CompletedTask),
          new EventProjectionDescriptor(typeof(EsDailySessionHistoryCompletedEvent), EventProjectionIdempotencyStrategy.NaturalKeyMutation,
            async (fact, execution) =>
            {
                await context.Container.Resolve<EsDailyHistorySessionHandoff>().ForwardAsync((EsDailySessionHistoryCompletedEvent)fact, execution).ConfigureAwait(false);
                return new EventProjectionApplyResult(EventProjectionApplyOutcome.Applied);
            }, _ => null, (_, _) => null, publishProcessingEvent: false, useDurableReplay: true, publishTerminalEvent: false)
                .WithReadModelRebuild(static (_, _) => Task.CompletedTask)];
    }
    public override IReadOnlyCollection<EventProjectionDescriptor> ProjectionDescriptors => descriptors;
}
