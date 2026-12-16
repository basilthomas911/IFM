using TomasAI.IFM.Application.EventProjector;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventProjector;

namespace TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;

/// <summary>Executes one idempotent owner operation after each saga commit; rebuilding views never dispatches effects.</summary>
public sealed class EsDailyDeploymentProjector : ConventionalEventProjector<EsDailyDeploymentCommandActor>
{
    readonly IReadOnlyCollection<EventProjectionDescriptor> descriptors;
    public EsDailyDeploymentProjector(ICommandActorContext<EsDailyDeploymentCommandActor> context, EventProjectorReliabilityOptions? options = null)
        : base(Typed(context).DurableReplayQueue, Typed(context).DbEventSource, Typed(context).Logger,
            ((options ?? new()) with { FencedExecutionEnabled = true, TransactionalOutboxEnabled = true,
                BoundedRecoveryEnabled = true, DurableProjectorAllowlist = [nameof(EsDailyDeploymentProjector)] }).Validate())
    {
        descriptors = [new EventProjectionDescriptor(typeof(EsDailyDeploymentStateSnapshottedEvent), EventProjectionIdempotencyStrategy.NaturalKeyMutation,
            async (source, execution) =>
            {
                var fact = (EsDailyDeploymentStateSnapshottedEvent)source;
                await Typed(context).Store.ProjectOwnershipAsync(fact.Definition, execution.CancellationToken).ConfigureAwait(false);
                if (fact.MarketPermissionPreparationOnly) return new EventProjectionApplyResult(EventProjectionApplyOutcome.Applied);
                var offered = fact.Definition;
                var current = await Typed(context).Store.ReadAsync(offered.Id, execution.CancellationToken).ConfigureAwait(false);
                if (current?.Revision != offered.Revision || current.Receipt.Phase == EsDailyDeploymentPhase.Activated && !current.Receipt.MarketPermissionPreparationRequested)
                    return new EventProjectionApplyResult(EventProjectionApplyOutcome.Applied);
                if (current.Receipt.Phase == EsDailyDeploymentPhase.Assigned && Typed(context).Effects.DeferActivation(current))
                    return new EventProjectionApplyResult(EventProjectionApplyOutcome.Applied);
                var next = await Typed(context).Effects.StepAsync(current, execution.CancellationToken).ConfigureAwait(false);
                var request = new AdvanceEsDailyDeploymentCommand
                {
                    CommandId = EsDailyDeploymentCommands.Operation(current.Id, $"advance/{current.Revision}"), EntityId = current.Id,
                    ExpectedRevision = current.Revision, Receipt = next,
                    Subject = new(ActorType.Command, AdvanceEsDailyDeploymentCommand.Actor, AdvanceEsDailyDeploymentCommand.Verb, current.Id.Format())
                };
                var result = await context.Container.Resolve<IActorService>().RequestAsync<AdvanceEsDailyDeploymentCommand, EsDailyDeploymentId>(request, execution.CancellationToken).ConfigureAwait(false);
                if (!result.Success) throw new InvalidOperationException($"ES_DAILY.DEPLOYMENT_ADVANCE_PENDING: {result.ErrorMessage}");
                return new EventProjectionApplyResult(EventProjectionApplyOutcome.Applied);
            }, _ => null, (_, _) => null, publishProcessingEvent: false, useDurableReplay: true, publishTerminalEvent: false)
            .WithReadModelRebuild((source, token) => Typed(context).Store.ProjectOwnershipAsync(
                ((EsDailyDeploymentStateSnapshottedEvent)source).Definition, token))];
    }
    public override IReadOnlyCollection<EventProjectionDescriptor> ProjectionDescriptors => descriptors;
    static IEsDailyDeploymentContext Typed(ICommandActorContext<EsDailyDeploymentCommandActor> context)
        => context as IEsDailyDeploymentContext ?? throw new ArgumentException("Typed ES/Daily deployment context required.", nameof(context));
}
