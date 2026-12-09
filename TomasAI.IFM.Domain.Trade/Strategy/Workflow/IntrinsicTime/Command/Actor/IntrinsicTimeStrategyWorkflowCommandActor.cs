using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Validation;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Identity;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.RegimeDiscovery;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.MarketCondition;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Extensions;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Execution;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution;
using System.Diagnostics;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Logging;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.State;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Application.CommandPipeline;
using TomasAI.IFM.Shared.Validation;
using System.Collections.Frozen;
using TomasAI.IFM.Application.Storage.EventSourceDb.CommandAudit;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Actor;
/// <summary>Owns atomic snapshot transitions for one Intrinsic Time Strategy Workflow entity.</summary>
/// <remarks>
/// Appends durable queue admissions and workflow snapshots. The projector publishes committed workflow transitions.
/// </remarks>
public sealed class IntrinsicTimeStrategyWorkflowCommandActor(ICommandActorContext<IntrinsicTimeStrategyWorkflowCommandActor> actorContext) : BaseEventSourceCommandActor<IntrinsicTimeStrategyWorkflowCommandActor>(actorContext, actorContext.Logger)
{
    /// <summary>Defers PostgreSQL command audit reservation to the atomic source-and-projection commit.</summary>
    readonly bool _atomicAudit = actorContext is IntrinsicTimeStrategyWorkflowCommandContext workflowContext
        && string.Equals(workflowContext.DbFactory.TradeDb.ProviderName, "System.Data.Postgres", StringComparison.Ordinal);

    protected override bool AuditIsCommittedWithState(ICommand command) => _atomicAudit;

    protected override bool IsCommittedDuplicateException(ICommand command, Exception exception) =>
        _atomicAudit && exception is CommandAuditDuplicateException { HasCommittedEvents: true } duplicate &&
        duplicate.CommandId == command.CommandId;

    static readonly FrozenDictionary<Type, Func<ICommand, CancellationToken, ValueTask<bool>>> _duplicateRetryMap = new Dictionary<Type, Func<ICommand, CancellationToken, ValueTask<bool>>>
    {
        // This idempotent observer can be deferred by a running decision without committing any effect.
        [typeof(SettleDailyFuturesEntryCommand)] = static (_, _) => ValueTask.FromResult(true),
        [typeof(AdvanceRiskFinancialHandoffCommand)] = static (command, token) => ((AdvanceRiskFinancialHandoffCommand)command).ResumeAfterAuditAsync(token),
        [typeof(PrepareRiskManagementCommand)] = static (command, token) => ((PrepareRiskManagementCommand)command).ResumeAfterAuditAsync(token),
        [typeof(AcceptOrderCompositionPreparationCommand)] = static (command, token) => ((AcceptOrderCompositionPreparationCommand)command).ResumeAfterAuditAsync(token)
    }.ToFrozenDictionary();
    protected override ValueTask<bool> ShouldProcessDuplicateAsync(ICommandActorContext<IntrinsicTimeStrategyWorkflowCommandActor> context, ICommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _duplicateRetryMap.TryGetValue(command.GetType(), out var handler) ? handler(command, cancellationToken) : ValueTask.FromResult(false);
    }

    static readonly IReadOnlyDictionary<string, Func<IActorMessage, ICommand>> _parseMap = new Dictionary<string, Func<IActorMessage, ICommand>>(StringComparer.Ordinal)
    {
        [TransferWorkflowSubscriptionOwnershipCommand.Verb] = message => message.AsCommand<TransferWorkflowSubscriptionOwnershipCommand>()!,
        [SettleDailyFuturesEntryCommand.Verb] = message => message.AsCommand<SettleDailyFuturesEntryCommand>()!,
        [AdvanceRiskFinancialHandoffCommand.Verb] = message => message.AsCommand<AdvanceRiskFinancialHandoffCommand>()!,
        [PrepareRiskManagementCommand.Verb] = message => message.AsCommand<PrepareRiskManagementCommand>()!,
        [AcceptOrderCompositionPreparationCommand.Verb] = message => message.AsCommand<AcceptOrderCompositionPreparationCommand>()!,
        [ExecuteIntrinsicTimeStrategyWorkflowCommand.Verb] = message => message.AsCommand<ExecuteIntrinsicTimeStrategyWorkflowCommand>()!,
        [CompleteRegimeDiscoveryCommand.Verb] = message => message.AsCommand<CompleteRegimeDiscoveryCommand>()!,
        [CompleteMarketConditionCommand.Verb] = message => message.AsCommand<CompleteMarketConditionCommand>()!,
        [RedispatchCurrentStrategyPipelineCommand.Verb] = message => message.AsCommand<RedispatchCurrentStrategyPipelineCommand>()!,
        [CompleteTradeSelectionReservationCommand.Verb] = message => message.AsCommand<CompleteTradeSelectionReservationCommand>()!,
        [CompleteTradeSelectionCommand.Verb] = message => message.AsCommand<CompleteTradeSelectionCommand>()!,
        [CompleteOrderCompositionCommand.Verb] = message => message.AsCommand<CompleteOrderCompositionCommand>()!,
        [CompleteRiskManagementCommand.Verb] = message => message.AsCommand<CompleteRiskManagementCommand>()!,
        [FailRegimeDiscoveryCommand.Verb] = message => message.AsCommand<FailRegimeDiscoveryCommand>()!,
        [FailMarketConditionCommand.Verb] = message => message.AsCommand<FailMarketConditionCommand>()!,
        [FailTradeSelectionCommand.Verb] = message => message.AsCommand<FailTradeSelectionCommand>()!,
        [FailOrderCompositionCommand.Verb] = message => message.AsCommand<FailOrderCompositionCommand>()!,
        [FailRiskManagementCommand.Verb] = message => message.AsCommand<FailRiskManagementCommand>()!,
        [TimeoutMarketConditionCommand.Verb] = message => message.AsCommand<TimeoutMarketConditionCommand>()!,
        [TimeoutTradeSelectionCommand.Verb] = message => message.AsCommand<TimeoutTradeSelectionCommand>()!,
        [TimeoutOrderCompositionCommand.Verb] = message => message.AsCommand<TimeoutOrderCompositionCommand>()!,
        [TimeoutRiskManagementCommand.Verb] = message => message.AsCommand<TimeoutRiskManagementCommand>()!,
        [CancelIntrinsicTimeStrategyWorkflowCommand.Verb] = message => message.AsCommand<CancelIntrinsicTimeStrategyWorkflowCommand>()!
    };
    static readonly IReadOnlyDictionary<Type, Func<ICommand, List<ValidationError>>> _validationMap = new Dictionary<Type, Func<ICommand, List<ValidationError>>>
    {
        [typeof(TransferWorkflowSubscriptionOwnershipCommand)] = static command => {
            var typed = (TransferWorkflowSubscriptionOwnershipCommand)command;
            return new List<ValidationError>().ValidateCommandId(typed.CommandId, typed.CommandName).ValidateWorkflowEntityId(typed.EntityId).ValidateWorkflowCommand(typed);
        },
        [typeof(SettleDailyFuturesEntryCommand)] = static command => {
            var typed=(SettleDailyFuturesEntryCommand)command;
            return new List<ValidationError>().ValidateCommandId(typed.CommandId,typed.CommandName).ValidateWorkflowEntityId(typed.EntityId).ValidateWorkflowCommand(typed);
        },
        [typeof(AdvanceRiskFinancialHandoffCommand)] = static command =>
        {
            var typed = (AdvanceRiskFinancialHandoffCommand)command;
            return new List<ValidationError>()
                .ValidateCommandId(typed.CommandId, typed.CommandName)
                .ValidateWorkflowEntityId(typed.EntityId)
                .ValidateWorkflowCommand(typed);
        },
        [typeof(PrepareRiskManagementCommand)] = static command =>
        {
            var typed = (PrepareRiskManagementCommand)command;
            return new List<ValidationError>()
                .ValidateCommandId(typed.CommandId, typed.CommandName)
                .ValidateWorkflowEntityId(typed.EntityId)
                .ValidateWorkflowCommand(typed);
        },
        [typeof(AcceptOrderCompositionPreparationCommand)] = static command =>
        {
            var typed = (AcceptOrderCompositionPreparationCommand)command;
            return new List<ValidationError>()
                .ValidateCommandId(typed.CommandId, typed.CommandName)
                .ValidateWorkflowEntityId(typed.EntityId)
                .ValidateWorkflowCommand(typed);
        },
        [typeof(ExecuteIntrinsicTimeStrategyWorkflowCommand)] = static command =>
        {
            var typed = (ExecuteIntrinsicTimeStrategyWorkflowCommand)command;
            return new List<ValidationError>()
                .ValidateCommandId(typed.CommandId, typed.CommandName)
                .ValidateWorkflowEntityId(typed.EntityId)
                .ValidateWorkflowCommand(typed);
        },
        [typeof(CompleteRegimeDiscoveryCommand)] = static command =>
        {
            var typed = (CompleteRegimeDiscoveryCommand)command;
            return new List<ValidationError>()
                .ValidateCommandId(typed.CommandId, typed.CommandName)
                .ValidateWorkflowEntityId(typed.EntityId)
                .ValidateWorkflowCommand(typed);
        },
        [typeof(CompleteMarketConditionCommand)] = static command =>
        {
            var typed = (CompleteMarketConditionCommand)command;
            return new List<ValidationError>()
                .ValidateCommandId(typed.CommandId, typed.CommandName)
                .ValidateWorkflowEntityId(typed.EntityId)
                .ValidateWorkflowCommand(typed);
        },
        [typeof(RedispatchCurrentStrategyPipelineCommand)] = static command =>
        {
            var typed = (RedispatchCurrentStrategyPipelineCommand)command;
            return new List<ValidationError>()
                .ValidateCommandId(typed.CommandId, typed.CommandName)
                .ValidateWorkflowEntityId(typed.EntityId)
                .ValidateWorkflowCommand(typed);
        },
        [typeof(CompleteTradeSelectionReservationCommand)] = static command =>
        {
            var typed = (CompleteTradeSelectionReservationCommand)command;
            return new List<ValidationError>()
                .ValidateCommandId(typed.CommandId, typed.CommandName)
                .ValidateWorkflowEntityId(typed.EntityId)
                .ValidateWorkflowCommand(typed);
        },
        [typeof(CompleteTradeSelectionCommand)] = static command =>
        {
            var typed = (CompleteTradeSelectionCommand)command;
            return new List<ValidationError>()
                .ValidateCommandId(typed.CommandId, typed.CommandName)
                .ValidateWorkflowEntityId(typed.EntityId)
                .ValidateWorkflowCommand(typed);
        },
        [typeof(CompleteOrderCompositionCommand)] = static command =>
        {
            var typed = (CompleteOrderCompositionCommand)command;
            return new List<ValidationError>()
                .ValidateCommandId(typed.CommandId, typed.CommandName)
                .ValidateWorkflowEntityId(typed.EntityId)
                .ValidateWorkflowCommand(typed);
        },
        [typeof(CompleteRiskManagementCommand)] = static command =>
        {
            var typed = (CompleteRiskManagementCommand)command;
            return new List<ValidationError>()
                .ValidateCommandId(typed.CommandId, typed.CommandName)
                .ValidateWorkflowEntityId(typed.EntityId)
                .ValidateWorkflowCommand(typed);
        },
        [typeof(FailRegimeDiscoveryCommand)] = static command =>
        {
            var typed = (FailRegimeDiscoveryCommand)command;
            return new List<ValidationError>()
                .ValidateCommandId(typed.CommandId, typed.CommandName)
                .ValidateWorkflowEntityId(typed.EntityId)
                .ValidateWorkflowCommand(typed);
        },
        [typeof(FailMarketConditionCommand)] = static command =>
        {
            var typed = (FailMarketConditionCommand)command;
            return new List<ValidationError>()
                .ValidateCommandId(typed.CommandId, typed.CommandName)
                .ValidateWorkflowEntityId(typed.EntityId)
                .ValidateWorkflowCommand(typed);
        },
        [typeof(FailTradeSelectionCommand)] = static command =>
        {
            var typed = (FailTradeSelectionCommand)command;
            return new List<ValidationError>()
                .ValidateCommandId(typed.CommandId, typed.CommandName)
                .ValidateWorkflowEntityId(typed.EntityId)
                .ValidateWorkflowCommand(typed);
        },
        [typeof(FailOrderCompositionCommand)] = static command =>
        {
            var typed = (FailOrderCompositionCommand)command;
            return new List<ValidationError>()
                .ValidateCommandId(typed.CommandId, typed.CommandName)
                .ValidateWorkflowEntityId(typed.EntityId)
                .ValidateWorkflowCommand(typed);
        },
        [typeof(FailRiskManagementCommand)] = static command =>
        {
            var typed = (FailRiskManagementCommand)command;
            return new List<ValidationError>()
                .ValidateCommandId(typed.CommandId, typed.CommandName)
                .ValidateWorkflowEntityId(typed.EntityId)
                .ValidateWorkflowCommand(typed);
        },
        [typeof(TimeoutMarketConditionCommand)] = static command =>
        {
            var typed = (TimeoutMarketConditionCommand)command;
            return new List<ValidationError>()
                .ValidateCommandId(typed.CommandId, typed.CommandName)
                .ValidateWorkflowEntityId(typed.EntityId)
                .ValidateWorkflowCommand(typed);
        },
        [typeof(TimeoutTradeSelectionCommand)] = static command =>
        {
            var typed = (TimeoutTradeSelectionCommand)command;
            return new List<ValidationError>()
                .ValidateCommandId(typed.CommandId, typed.CommandName)
                .ValidateWorkflowEntityId(typed.EntityId)
                .ValidateWorkflowCommand(typed);
        },
        [typeof(TimeoutOrderCompositionCommand)] = static command =>
        {
            var typed = (TimeoutOrderCompositionCommand)command;
            return new List<ValidationError>()
                .ValidateCommandId(typed.CommandId, typed.CommandName)
                .ValidateWorkflowEntityId(typed.EntityId)
                .ValidateWorkflowCommand(typed);
        },
        [typeof(TimeoutRiskManagementCommand)] = static command =>
        {
            var typed = (TimeoutRiskManagementCommand)command;
            return new List<ValidationError>()
                .ValidateCommandId(typed.CommandId, typed.CommandName)
                .ValidateWorkflowEntityId(typed.EntityId)
                .ValidateWorkflowCommand(typed);
        },
        [typeof(CancelIntrinsicTimeStrategyWorkflowCommand)] = static command =>
        {
            var typed = (CancelIntrinsicTimeStrategyWorkflowCommand)command;
            return new List<ValidationError>()
                .ValidateCommandId(typed.CommandId, typed.CommandName)
                .ValidateWorkflowEntityId(typed.EntityId)
                .ValidateWorkflowCommand(typed);
        },
    };

    static readonly IReadOnlyDictionary<Type, Func<ICommand, ICommandActorContext<IntrinsicTimeStrategyWorkflowCommandActor>, IntrinsicTimeStrategyWorkflowCommandState, ValueTask<ServiceResult<GuidResult>>>> _receiveMap = new Dictionary<Type, Func<ICommand, ICommandActorContext<IntrinsicTimeStrategyWorkflowCommandActor>, IntrinsicTimeStrategyWorkflowCommandState, ValueTask<ServiceResult<GuidResult>>>>()
    {
        [typeof(TransferWorkflowSubscriptionOwnershipCommand)] = static (command,context,state) => ((TransferWorkflowSubscriptionOwnershipCommand)command).ExecuteAsync(context,state),
        [typeof(SettleDailyFuturesEntryCommand)] = static (command,context,state) => ((SettleDailyFuturesEntryCommand)command).ExecuteAsync(context,state),
        [typeof(AdvanceRiskFinancialHandoffCommand)] = static (command, context, state) => ((AdvanceRiskFinancialHandoffCommand)command).ExecuteAsync(context, state),
        [typeof(PrepareRiskManagementCommand)] = static (command, context, state) => ((PrepareRiskManagementCommand)command).ExecuteAsync(context, state),
        [typeof(AcceptOrderCompositionPreparationCommand)] = static (command, context, state) => ((AcceptOrderCompositionPreparationCommand)command).ExecuteAsync(context, state),
        [typeof(ExecuteIntrinsicTimeStrategyWorkflowCommand)] = static (command, context, state) => ValueTask.FromResult(((ExecuteIntrinsicTimeStrategyWorkflowCommand)command).Execute(context, state)),
        [typeof(CompleteRegimeDiscoveryCommand)] = static (command, context, state) => ValueTask.FromResult(((CompleteRegimeDiscoveryCommand)command).Execute(context, state)),
        [typeof(CompleteMarketConditionCommand)] = static (command, context, state) => ValueTask.FromResult(((CompleteMarketConditionCommand)command).Execute(context, state)),
        [typeof(RedispatchCurrentStrategyPipelineCommand)] = static (command, context, state) => ValueTask.FromResult(((RedispatchCurrentStrategyPipelineCommand)command).Execute(context, state)),
        [typeof(CompleteTradeSelectionReservationCommand)] = static (command, context, state) => ValueTask.FromResult(((CompleteTradeSelectionReservationCommand)command).Execute(context, state)),
        [typeof(CompleteTradeSelectionCommand)] = static (command, context, state) => ValueTask.FromResult(((CompleteTradeSelectionCommand)command).Execute(context, state)),
        [typeof(CompleteOrderCompositionCommand)] = static (command, context, state) => ((CompleteOrderCompositionCommand)command).ExecutePreparedAsync(context, state),
        [typeof(CompleteRiskManagementCommand)] = static (command, context, state) => ValueTask.FromResult(((CompleteRiskManagementCommand)command).Execute(context, state)),
        [typeof(FailRegimeDiscoveryCommand)] = static (command, context, state) => ValueTask.FromResult(((FailRegimeDiscoveryCommand)command).Execute(context, state)),
        [typeof(FailMarketConditionCommand)] = static (command, context, state) => ValueTask.FromResult(((FailMarketConditionCommand)command).Execute(context, state)),
        [typeof(FailTradeSelectionCommand)] = static (command, context, state) => ValueTask.FromResult(((FailTradeSelectionCommand)command).Execute(context, state)),
        [typeof(FailOrderCompositionCommand)] = static (command, context, state) => ValueTask.FromResult(((FailOrderCompositionCommand)command).Execute(context, state)),
        [typeof(FailRiskManagementCommand)] = static (command, context, state) => ValueTask.FromResult(((FailRiskManagementCommand)command).Execute(context, state)),
        [typeof(TimeoutMarketConditionCommand)] = static (command, context, state) => ValueTask.FromResult(((TimeoutMarketConditionCommand)command).Execute(context, state)),
        [typeof(TimeoutTradeSelectionCommand)] = static (command, context, state) => ValueTask.FromResult(((TimeoutTradeSelectionCommand)command).Execute(context, state)),
        [typeof(TimeoutOrderCompositionCommand)] = static (command, context, state) => ValueTask.FromResult(((TimeoutOrderCompositionCommand)command).Execute(context, state)),
        [typeof(TimeoutRiskManagementCommand)] = static (command, context, state) => ValueTask.FromResult(((TimeoutRiskManagementCommand)command).Execute(context, state)),
        [typeof(CancelIntrinsicTimeStrategyWorkflowCommand)] = static (command, context, state) => ValueTask.FromResult(((CancelIntrinsicTimeStrategyWorkflowCommand)command).Execute(context, state))
    };
    /// <summary>Gets the workflow Command actor name.</summary>
    public const string ActorName = ExecuteIntrinsicTimeStrategyWorkflowCommand.Actor;
    /// <summary>Applies one manager-owned decision continuation without transport, audit reads or persistence.</summary>
    internal static ValueTask<ServiceResult<GuidResult>> ApplyLocalDecisionAsync(ICommand command,
        ICommandActorContext<IntrinsicTimeStrategyWorkflowCommandActor> context, IntrinsicTimeStrategyWorkflowCommandState state)
    {
        if (command is not (CompleteRegimeDiscoveryCommand or CompleteMarketConditionCommand or CompleteTradeSelectionCommand
            or AcceptOrderCompositionPreparationCommand or CompleteOrderCompositionCommand or CompleteRiskManagementCommand
            or FailRegimeDiscoveryCommand or FailMarketConditionCommand or FailTradeSelectionCommand
            or FailOrderCompositionCommand or FailRiskManagementCommand or RedispatchCurrentStrategyPipelineCommand))
            throw new InvalidOperationException("WF.DECISION.NON_LOCAL_COMMAND");
        return _receiveMap[command.GetType()](command, context, state);
    }
    IIntrinsicTimeStrategyWorkflowCommandContext ActorContext => Context as IIntrinsicTimeStrategyWorkflowCommandContext ?? throw new InvalidOperationException($"{nameof(Context)} must implement {nameof(IIntrinsicTimeStrategyWorkflowCommandContext)}.");

    /// <inheritdoc/>
    protected override async ValueTask OnStartup(ICommandActorContext<IntrinsicTimeStrategyWorkflowCommandActor> context) => await ActorContext.EventProjector.StartAsync(context).ConfigureAwait(false);
    /// <inheritdoc/>
    protected override async ValueTask OnShutdown(ICommandActorContext<IntrinsicTimeStrategyWorkflowCommandActor> context) => await ActorContext.EventProjector.StopAsync().ConfigureAwait(false);
    /// <inheritdoc/>
    protected override ICommand ParseMessage(ICommandActorContext<IntrinsicTimeStrategyWorkflowCommandActor> context, IActorMessage message) => ParseMappedCommand(context, message, _parseMap);
    protected override ValueTask<ICommand> ResolveCommandAsync(ICommandActorContext<IntrinsicTimeStrategyWorkflowCommandActor> context,
        ICommand command, CancellationToken cancellationToken)
    {
        if (command is not ExecuteIntrinsicTimeStrategyWorkflowCommand start
            || context is not IntrinsicTimeStrategyWorkflowCommandContext { WorkflowStartsEnabled: true } runtime)
            return ValueTask.FromResult(command);
        // The local manager accepts only its producer-published catalog, including for explicitly pinned requests.
        // Historical transports retain their original frozen-binding contract.
        if (start.SelectionBinding is not null && !runtime.WorkflowOptions.LocalDecisionRuntimeEnabled)
            return ValueTask.FromResult(command);
        var now = runtime.TimeProvider.GetUtcNow().UtcDateTime;
        var view = new TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model.IntrinsicTimeStrategyWorkflowView
        {
            EntityId = start.EntityId, WorkflowId = start.ProposedWorkflowId, CorrelationId = start.CorrelationId,
            TriggerEvent = start.TriggerEvent, StartedAtUtc = now,
            ExpiresAtUtc = now.Add(runtime.ExecutionOptions.MaximumExecutionDuration)
        };
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!runtime.Container.Resolve<TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.TradeSelection.WorkflowSelectionConfigurationCache>()
                .TryResolveReady(runtime.Container.Resolve<TomasAI.IFM.Application.Storage.ConfigurationDb.IConfigurationDbContext>(),
                    runtime.WorkflowOptions, view, out var binding)) throw new InvalidOperationException("TS.CONFIG.CACHE_NOT_READY");
            return ValueTask.FromResult<ICommand>(MessageOrigins.Copy(start, start with { SelectionBinding = binding }));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            return ValueTask.FromResult<ICommand>(MessageOrigins.Copy(start, start with { SelectionInitializationFailure = new()
            { ErrorCode = 23023, ErrorType = "ConfigurationUnavailable", ErrorMessage = error.Message, FailedAtUtc = now } }));
        }
    }
    /// <inheritdoc/>
    protected override ValueTask OnValidateAsync(ICommandActorContext<IntrinsicTimeStrategyWorkflowCommandActor> context, ActorThreadId threadId, ICommand command)
        => OnValidateAsync(context, threadId, command, default);

    protected override async ValueTask OnValidateAsync(ICommandActorContext<IntrinsicTimeStrategyWorkflowCommandActor> context,
        ActorThreadId threadId, ICommand command, CancellationToken cancellationToken)
    {
        ValidateMappedCommand(command, _validationMap);
        if (command is ExecuteIntrinsicTimeStrategyWorkflowCommand { EsDailyEntry: not null } start
            && !await context.Container.Resolve<EsDaily.EsDailyDecisionSourceVerifier>()
                .VerifyStartAsync(start, cancellationToken).ConfigureAwait(false))
            throw new InvalidOperationException("WF.ES_DAILY.COMMITTED_DECISION_SOURCE_MISMATCH");
    }

    /// <inheritdoc/>
    protected override async ValueTask<IActorState> OnLoadStateAsync(ICommandActorContext<IntrinsicTimeStrategyWorkflowCommandActor> context, ActorThreadId threadId, ICommand command) => await ActorContext.StateRepository.LoadStateAsync(command).ConfigureAwait(false);
    /// <inheritdoc/>
    protected override async ValueTask OnSaveStateAsync(ICommandActorContext<IntrinsicTimeStrategyWorkflowCommandActor> context, ActorThreadId threadId, IActorState state, ICommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(state);
        var workflowState = (IntrinsicTimeStrategyWorkflowCommandState)state;
        await ActorContext.StateRepository.SaveStateAsync(context, workflowState, command).ConfigureAwait(false);
        if (workflowState.CurrentView is { } view && ActorContext.Logger.IsEnabled(global::Microsoft.Extensions.Logging.LogLevel.Information))
        {
            var loggingArgument1 = view.WorkflowId.ToString();
            var loggingArgument2 = view.EntityId.Format();
            var loggingArgument3 = view.CurrentStage.ToString();
            var loggingArgument4 = view.Status.ToString();
            var loggingArgument5 = view.Outcome.ToString();
            IntrinsicTimeStrategyWorkflowLogging.StateCommitted(ActorContext.Logger, command.CommandId, loggingArgument1, loggingArgument2, view.WorkflowRevision, loggingArgument3, loggingArgument4, loggingArgument5);
        }
    }

    /// <inheritdoc/>
    protected override async ValueTask<ServiceResult<GuidResult>> ReceiveAsync(ICommandActorContext<IntrinsicTimeStrategyWorkflowCommandActor> context, IActorState state, ICommand command)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(command);
        var started = Stopwatch.GetTimestamp();
        var entityId = command.Subject.EntityId;
        IntrinsicTimeStrategyWorkflowLogging.CommandReceived(ActorContext.Logger, command.CommandId, entityId, command.CommandName);
        var workflowState = (IntrinsicTimeStrategyWorkflowCommandState)state;
        var receive = ResolveMappedCommandHandler(command, _receiveMap);
        var result = await receive(command, context, workflowState).ConfigureAwait(false);
        if (result.Success && workflowState.NextSignal is not null)
            ExecuteIntrinsicTimeStrategyWorkflow.PromoteQueuedSignals(context, workflowState, command,
                expireActive: command is ExecuteIntrinsicTimeStrategyWorkflowCommand ||
                    command is RedispatchCurrentStrategyPipelineCommand
                    { RequestedBy: IntrinsicTimeSignalQueueRecoveryService.RequestSource });
        if (ActorContext.Logger.IsEnabled(global::Microsoft.Extensions.Logging.LogLevel.Debug))
        {
            var loggingArgument1 = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            IntrinsicTimeStrategyWorkflowLogging.CommandHandled(ActorContext.Logger, command.CommandId, entityId, command.CommandName, result.Success, result.ErrorCode, loggingArgument1);
        }

        return result;
    }

    /// <inheritdoc/>
    protected override ValueTask<ServiceResult<GuidResult>> OnExceptionAsync(ICommandActorContext<IntrinsicTimeStrategyWorkflowCommandActor> context, ActorThreadId threadId, ICommand command, Exception ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        IntrinsicTimeStrategyWorkflowLogging.CommandFailed(ActorContext.Logger, ex, command?.CommandId ?? Guid.Empty, command?.Subject.EntityId ?? threadId.ToString(), command?.CommandName ?? "Unknown", ex.GetType().Name, ex.Message);
        return ValueTask.FromResult<ServiceResult<GuidResult>>(new ServiceResult<GuidResult>(command?.ErrorCode ?? 21000, ex.Message));
    }
}
