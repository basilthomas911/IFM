using TomasAI.IFM.Domain.Trade.Shared;
using System.Collections.Frozen;
using TomasAI.IFM.Application.CommandPipeline;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Identity;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.RegimeDiscovery;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Events;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RegimeDiscovery.Function;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RegimeDiscovery.Function.State;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RegimeDiscovery.Command.Validation;
using TomasAI.IFM.Shared.Validation;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RegimeDiscovery.Function.Actor;

/// <summary>Executes and synchronously returns one completed or failed Regime Discovery pipeline result.</summary>
public sealed class RegimeDiscoveryFunctionActor(
    IRegimeDiscoveryFunctionContext actorContext)
    : BaseEventSourceFunctionActor<
        RegimeDiscoveryFunctionActor,
        ExecuteRegimeDiscoveryPipelineCommand,
        RegimeDiscoveryExecutionEntityId,
        IntrinsicTimeStrategyWorkflowEntityId,
        RegimeDiscoveryFunctionState,
        RegimeDiscoveryPipelineCompletedEvent,
        RegimeDiscoveryPipelineFailedEvent>(
            actorContext ?? throw new ArgumentNullException(nameof(actorContext)),
            actorContext.StateRepository,
            actorContext.StateRepository is TomasAI.IFM.Domain.Trade.Persistence.INativeTradeFunctionRepository { UsesAtomicPersistence: true }
                ? null : actorContext.FunctionProjector,
            actorContext.Logger)
{
    readonly IRegimeDiscoveryFunctionContext _context = actorContext;

    public const string ActorName = ExecuteRegimeDiscoveryPipelineCommand.Actor;

    static readonly IReadOnlyDictionary<string, Func<IActorMessage, ExecuteRegimeDiscoveryPipelineCommand>>
        _parseMap = new Dictionary<string, Func<IActorMessage, ExecuteRegimeDiscoveryPipelineCommand>>(
            StringComparer.Ordinal)
        {
            [ExecuteRegimeDiscoveryPipelineCommand.Verb] =
                message => message.AsCommand<ExecuteRegimeDiscoveryPipelineCommand>()!
        }.ToFrozenDictionary(StringComparer.Ordinal);

    static readonly IReadOnlyDictionary<Type, Func<ICommand, List<ValidationError>>>
        _validationMap = new Dictionary<Type, Func<ICommand, List<ValidationError>>>
        {
            [typeof(ExecuteRegimeDiscoveryPipelineCommand)] = command =>
            {
                var request = (ExecuteRegimeDiscoveryPipelineCommand)command;
                return new List<ValidationError>()
                    .ValidateCommandId(request.CommandId, request.CommandName)
                    .ValidateRegimeDiscoveryExecutionEntityId(request.EntityId)
                    .ValidateRegimeDiscoveryRevision(request.InputWorkflowRevision)
                    .ValidateRegimeDiscoveryWorkflowView(request.WorkflowView)
                    .ValidateRegimeDiscoveryTrigger(request.TriggerEvent)
                    .ValidateRegimeDiscoveryTraceId(request.CorrelationId, nameof(request.CorrelationId))
                    .ValidateRegimeDiscoveryTraceId(request.CausationId, nameof(request.CausationId))
                    .ValidateRegimeDiscoveryTimestamp(request.RequestedAtUtc, nameof(request.RequestedAtUtc))
                    .ValidateRegimeDiscoveryTimestamp(request.ExpiresAtUtc, nameof(request.ExpiresAtUtc))
                    .ValidateRegimeDiscoveryExecutionParameters(request)
                    .ValidateRegimeDiscoveryParameterHash(request.ParameterPayloadSha256)
                    .ValidateRegimeDiscoveryTargetHorizon(request.TargetHorizon)
                    .ValidateRegimeDiscoveryConsistency(request);
            }
        }.ToFrozenDictionary();

    static readonly IReadOnlyDictionary<Type, Func<
        ExecuteRegimeDiscoveryPipelineCommand,
        IRegimeDiscoveryFunctionContext,
        Func<FunctionEventContext<ExecuteRegimeDiscoveryPipelineCommand>, FunctionResult<RegimeDiscoveryPipelineCompletedEvent, RegimeDiscoveryPipelineFailedEvent>>,
        CancellationToken,
        ValueTask<FunctionResult<RegimeDiscoveryPipelineCompletedEvent, RegimeDiscoveryPipelineFailedEvent>>>>
        _receiveMap = new Dictionary<Type, Func<
            ExecuteRegimeDiscoveryPipelineCommand,
            IRegimeDiscoveryFunctionContext,
            Func<FunctionEventContext<ExecuteRegimeDiscoveryPipelineCommand>, FunctionResult<RegimeDiscoveryPipelineCompletedEvent, RegimeDiscoveryPipelineFailedEvent>>,
            CancellationToken,
            ValueTask<FunctionResult<RegimeDiscoveryPipelineCompletedEvent, RegimeDiscoveryPipelineFailedEvent>>>>
        {
            [typeof(ExecuteRegimeDiscoveryPipelineCommand)] =
                (request, context, dispatchEvent, cancellationToken) => request.ExecuteAsync(context, dispatchEvent, cancellationToken)
        }.ToFrozenDictionary();

    static readonly IReadOnlyDictionary<Type, Func<FunctionEventContext<ExecuteRegimeDiscoveryPipelineCommand>, TimeProvider,
        FunctionResult<RegimeDiscoveryPipelineCompletedEvent, RegimeDiscoveryPipelineFailedEvent>>> _eventMap =
        new Dictionary<Type, Func<FunctionEventContext<ExecuteRegimeDiscoveryPipelineCommand>, TimeProvider,
            FunctionResult<RegimeDiscoveryPipelineCompletedEvent, RegimeDiscoveryPipelineFailedEvent>>>
        {
            [typeof(RegimeDiscoveryPipelineCompletedEvent)] = (input, _) => input.Complete(),
            [typeof(RegimeDiscoveryPipelineFailedEvent)] = (input, clock) => input.Fail(clock)
        }.ToFrozenDictionary();

    static readonly IReadOnlyDictionary<Type, Func<ExecuteRegimeDiscoveryPipelineCommand, FunctionFailureStage,
        IRegimeDiscoveryFunctionContext, FunctionExecutionPolicy>> _executionPolicyMap =
        new Dictionary<Type, Func<ExecuteRegimeDiscoveryPipelineCommand, FunctionFailureStage,
            IRegimeDiscoveryFunctionContext, FunctionExecutionPolicy>>
        {
            [typeof(ExecuteRegimeDiscoveryPipelineCommand)] = static (request, stage, context) => request.ResolveExecutionPolicy(stage, context)
        }.ToFrozenDictionary();

    /// <summary>Maps lifecycle policy requests without interpreting actor-specific deadlines or settings.</summary>
    protected override FunctionExecutionPolicy ResolveExecutionPolicy(ExecuteRegimeDiscoveryPipelineCommand request, FunctionFailureStage stage)
        {
        var policy = DispatchMappedExecutionPolicy(request, stage, _context, _executionPolicyMap);
        return _context.StateRepository is TomasAI.IFM.Domain.Trade.Persistence.INativeTradeFunctionRepository { UsesAtomicPersistence: true }
            ? new FunctionExecutionPolicy(policy.Clock, policy.DeadlineUtc, FunctionCompletionMode.AtomicBusinessAndEvent) : policy;
    }

    protected override ExecuteRegimeDiscoveryPipelineCommand ParseMessage(
        IFunctionActorContext<RegimeDiscoveryFunctionActor> context,
        IActorMessage message)
        => ParseMappedFunction(context, message, _parseMap);

    protected override ValueTask ValidateAsync(
        IFunctionActorContext<RegimeDiscoveryFunctionActor> context,
        ActorThreadId threadId,
        ExecuteRegimeDiscoveryPipelineCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        ValidateMappedCommand(request, _validationMap);
        return request.WorkflowView.DailyFuturesEntry?.EsDaily is not null
            ? VerifyFrozenCohortAsync(context, request, cancellationToken) : ValueTask.CompletedTask;
    }

    internal static async ValueTask VerifyFrozenCohortAsync(IFunctionActorContext<RegimeDiscoveryFunctionActor> context,
        ExecuteRegimeDiscoveryPipelineCommand request, CancellationToken cancellationToken)
    {
        if (request.WorkflowView.DailyFuturesEntry?.EsDaily is { } evidence)
        {
            if (!await context.Container.Resolve<EsDaily.EsDailyDecisionSourceVerifier>().VerifyAsync(evidence, cancellationToken).ConfigureAwait(false))
                throw new InvalidOperationException("RD.ES_DAILY.COMMITTED_DECISION_SOURCE_MISMATCH");
            var expected = EsDaily.EsDailyFrozenRegime.Snapshot(evidence, request.Snapshot.CapturedAtUtc);
            if (request.CalculationPolicy == EsDaily.EsDailyFrozenRegime.StagePolicy
                && !EsDaily.EsDailyFrozenRegime.ConfigurationMatches(evidence, request.ParameterSet, request.ParameterPayloadSha256))
                throw new InvalidOperationException("RD.ES_DAILY.FROZEN_POLICY_MISMATCH");
            if (request.CalculationPolicy is not (Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RegimeDiscovery.Model.EmaStackRegimePolicy.Version or EsDaily.EsDailyFrozenRegime.StagePolicy)
                || !MessagePack.MessagePackSerializer.Serialize(expected).SequenceEqual(MessagePack.MessagePackSerializer.Serialize(request.Snapshot)))
                throw new InvalidOperationException("RD.ES_DAILY.FROZEN_COHORT_MISMATCH");
        }
    }

    protected override ValueTask<FunctionResult<
        RegimeDiscoveryPipelineCompletedEvent,
        RegimeDiscoveryPipelineFailedEvent>> ExecuteFunctionAsync(
        IFunctionActorContext<RegimeDiscoveryFunctionActor> context,
        RegimeDiscoveryFunctionState state,
        ExecuteRegimeDiscoveryPipelineCommand request,
        CancellationToken cancellationToken)
    {
        var receive = ResolveMappedFunctionHandler(request, _receiveMap);
        return receive(request, _context, input => HandleFunctionEvent(context, input), cancellationToken);
    }

    /// <summary>Routes lifecycle failures and calculation outcomes through the exact-type event map.</summary>
    /// <param name="context">The framework lifecycle context; the execution clock comes from the injected domain context.</param>
    /// <param name="input">The target terminal event and the information needed by its extension handler.</param>
    /// <returns>The completed candidate or non-durable failed response produced by the mapped extension.</returns>
    protected override FunctionResult<RegimeDiscoveryPipelineCompletedEvent, RegimeDiscoveryPipelineFailedEvent> HandleFunctionEvent(
        IFunctionActorContext<RegimeDiscoveryFunctionActor> context,
        FunctionEventContext<ExecuteRegimeDiscoveryPipelineCommand> input)
        => MapEvent(input, _context.TimeProvider);

    /// <summary>Resolves terminal-event handlers for Function execution and workflow transport failures.</summary>
    /// <param name="input">The exact event type and its outcome or lifecycle failure details.</param>
    /// <param name="timeProvider">The clock used by failure handlers.</param>
    /// <returns>The single terminal value produced by the mapped extension.</returns>
    internal static FunctionResult<RegimeDiscoveryPipelineCompletedEvent, RegimeDiscoveryPipelineFailedEvent> MapEvent(
        FunctionEventContext<ExecuteRegimeDiscoveryPipelineCommand> input, TimeProvider timeProvider)
        => DispatchMappedFunctionEvent(input, timeProvider, _eventMap);

}
