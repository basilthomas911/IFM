using Microsoft.Extensions.Logging;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Extensions;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.State;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RegimeDiscovery.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command;
/// <summary>Handles workflow execution admission.</summary>
public static class ExecuteIntrinsicTimeStrategyWorkflow
{

    /// <param name="command">
    /// The concrete workflow command.
    /// The concrete command intent.
    /// </param>
    extension(ExecuteIntrinsicTimeStrategyWorkflowCommand command)
    {
        /// <summary>Starts a free workflow or atomically expires and replaces an overdue workflow.</summary>
        ///
        /// <param name = "context">The authorized workflow services, clock, and logger.</param>
        /// <param name = "state">The authoritative workflow state.</param>
        /// <returns>The command acceptance or rejection.</returns>
        public ServiceResult<GuidResult> Execute(ICommandActorContext<IntrinsicTimeStrategyWorkflowCommandActor> context, IntrinsicTimeStrategyWorkflowCommandState state)
        {
            ArgumentNullException.ThrowIfNull(state);
            if (state.IsDuplicateTrigger(command.TriggerEventId))
                return Ok(command);
            var now = context.TimeProvider.GetUtcNow().UtcDateTime;
            if (context is not IntrinsicTimeStrategyWorkflowCommandContext { WorkflowStartsEnabled: false } &&
                (state.NextSignal is not null || state.CurrentView is { Status: WorkflowStrategyMachineStatus.Started } active &&
                    !CanExpire(active, now)))
            {
                var queued = new IntrinsicTimeStrategySignalQueuedEvent
                {
                    Id = Guid.NewGuid(),
                    CommandId = command.CommandId,
                    Subject = new(ActorType.Event, WorkflowStrategyStateUpdatedEvent.Actor, "SignalQueued", command.EntityId.Format()),
                    EntityId = command.EntityId,
                    AggregateId = command.EntityId.Format(),
                    EventSource = command.EventSource,
                    ReceivedOn = now,
                    Request = command
                };
                return state.Update(queued, command) ? Ok(command) : command.UpdateFailed("Unable to queue the ITI signal.");
            }
            var preparation = new WorkflowSnapshotPreparation(state.DecisionView);
            var preparationResult = command.PrepareWorkflow(context, preparation, now);
            if (!preparationResult.Success)
                return preparationResult;
            var errorMsg = "IntrinsicTimeStrategyWorkflow.STATE.APPLY_FAILED: unable to apply ExecuteIntrinsicTimeStrategyWorkflow event";
            var updated = command.Compute(preparation.Freeze(), out var workflowTransition) switch
            {
                _ when workflowTransition.RejectionReason is not null => command.UpdateFailed(ref errorMsg, workflowTransition.RejectionReason),
                _ => state.Update(command.CreateWorkflowLifecycleEvents(workflowTransition), command)
            };
            return updated ? new ServiceOk<GuidResult>(new GuidResult(command.CommandId)) : command.UpdateFailed(errorMsg);
        }

        /// <summary>Prepares immutable workflow changes while preserving deadline, stale-result, and financial-read ordering.</summary>
        ///
        /// <param name = "context">The authorized actor services and logging context.</param>
        /// <param name = "state">The authoritative state or local preparation snapshot, as declared by the method.</param>
        /// <returns>The prepared business result or command acceptance.</returns>
        internal ServiceResult<GuidResult> PrepareWorkflow(ICommandActorContext<IntrinsicTimeStrategyWorkflowCommandActor> context,
            WorkflowSnapshotPreparation state, DateTime? observedAtUtc = null)
        {
            ArgumentNullException.ThrowIfNull(command);
            ArgumentNullException.ThrowIfNull(context);
            ArgumentNullException.ThrowIfNull(state);
            var maximumExecutionDuration = context.ExecutionOptions.MaximumExecutionDuration;
            if (maximumExecutionDuration <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(context), maximumExecutionDuration, "Maximum execution duration must be positive.");
            var now = observedAtUtc ?? context.TimeProvider.GetUtcNow().UtcDateTime;
            var current = state.CurrentView;
            if (current?.TriggerEventId == command.TriggerEventId)
                return Ok(command);
            // A disabled host may replay established authority, but must not admit
            // a new ITI-triggered workflow through direct or event-bridged commands.
            // Regime Discovery qualifies the required signals for the selected horizon after admission.
            if (context is IntrinsicTimeStrategyWorkflowCommandContext { WorkflowStartsEnabled: false })
            {
                context.Logger.LogWarning(
                    "Strategy workflow start blocked. Reason={ReasonCode}; EntityId={EntityId}; ValueDate={ValueDate}; TriggerEventId={TriggerEventId}; CommandId={CommandId}; ProposedWorkflowId={ProposedWorkflowId}.",
                    "WORKFLOW.START.DISABLED", command.EntityId.Format(), command.TriggerEvent.FuturesItiSignal?.ValueDate ?? default,
                    command.TriggerEventId, command.CommandId, command.ProposedWorkflowId);
                return Ok(command);
            }
            if (current is { Status: WorkflowStrategyMachineStatus.Started } && !CanExpire(current, now))
            {
                if (context.Logger.IsEnabled(global::Microsoft.Extensions.Logging.LogLevel.Warning))
                    global::TomasAI.IFM.Domain.Trade.TradeBoundaryDiagnosticLog.Write16(context.Logger, nameof(ExecuteIntrinsicTimeStrategyWorkflow), nameof(Execute), command.EntityId.Format(), current.WorkflowId, current.WorkflowRevision);
                return Ok(command);
            }

            if (current is { Status: WorkflowStrategyMachineStatus.Started })
            {
                var expired = CreateExpiredView(current, command.CommandId, now);
                AppendSnapshot(state, command, current.Status, expired, now);
                if (context.Logger.IsEnabled(global::Microsoft.Extensions.Logging.LogLevel.Warning))
                    global::TomasAI.IFM.Domain.Trade.TradeBoundaryDiagnosticLog.Write17(context.Logger, nameof(ExecuteIntrinsicTimeStrategyWorkflow), nameof(Execute), current.WorkflowId, command.ProposedWorkflowId, command.EntityId.Format());
                current = expired;
            }

            return PrepareStart(command, context, state, current?.Status ?? WorkflowStrategyMachineStatus.Empty, now);
        }
    }

    static ServiceResult<GuidResult> PrepareStart(ExecuteIntrinsicTimeStrategyWorkflowCommand command,
        ICommandActorContext<IntrinsicTimeStrategyWorkflowCommandActor> context, WorkflowSnapshotPreparation state,
        WorkflowStrategyMachineStatus previousStatus, DateTime now)
    {
        var started = CreateStartedView(command, now, now.Add(context.ExecutionOptions.MaximumExecutionDuration));
        if (context is IntrinsicTimeStrategyWorkflowCommandContext { WorkflowOptions.LocalDecisionRuntimeEnabled: true } local)
            started = started with { DecisionRuntimeVersion = 1, DecisionRuntimeSessionId = local.DecisionRuntime.SessionId,
                ExpiresAtUtc = new[] { started.ExpiresAtUtc, now.AddSeconds(10) }.Min() };
        var stale = RegimeDiscoveryTriggerFreshness.StopIfStale(started, context.ExecutionOptions, now);
        started = started with { ExecutionGrantId = command.ExecutionGrantId, DailyFuturesEntry = command.AnalysisOnly ? null : command.EsDailyEntry is { } opportunity
            ? EsDaily.EsDailyWorkflowEntry.Create(opportunity, command.ProposedWorkflowId.Value)
            : TradeSelection.Model.DailyFuturesEntryRules.Advance(state.CurrentView?.DailyFuturesEntry, started, stale is not null) };
        if (stale is not null) stale = stale with { DailyFuturesEntry = started.DailyFuturesEntry };
        if (stale is null && !started.AnalysisOnly && context is IntrinsicTimeStrategyWorkflowCommandContext
            { WorkflowStartsEnabled: true, OpeningExecutionsEnabled: true } openingContext)
        {
            var broker = openingContext.Container.Resolve<TomasAI.IFM.Application.TradeBroker.Contracts.ITradeBroker>();
            if (broker.Environment != TomasAI.IFM.Application.TradeBroker.Contracts.BrokerEnvironment.Emulator || string.IsNullOrWhiteSpace(broker.AccountAlias))
                return new ServiceFailed<GuidResult>(command.ErrorCode, "EXECUTION.ROUTE.DEVELOPMENT_EMULATOR_REQUIRED");
            var route = new TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Execution.StrategyOpeningExecutionRoute
            { AccountAlias = broker.AccountAlias, Environment = TomasAI.IFM.Domain.Trade.Shared.BrokerEnvironment.Emulator };
            started = started with { OpeningExecutionRoute = route with { PolicyHash = TomasAI.IFM.Domain.Portfolio.Shared.Financial.FinancialCanonicalHash.Compute(route) } };
        }
        AppendSnapshot(state, command, previousStatus, started, now);
        if (stale is not null)
            AppendSnapshot(state, command, started.Status, stale, now);
        return Ok(command);
    }

    internal static void PromoteQueuedSignals(ICommandActorContext<IntrinsicTimeStrategyWorkflowCommandActor> context,
        IntrinsicTimeStrategyWorkflowCommandState state, ICommand causation, bool expireActive = false)
    {
        var now = context.TimeProvider.GetUtcNow().UtcDateTime;
        while (state.NextSignal is { } next && state.CurrentView is { } current)
        {
            var preparation = new WorkflowSnapshotPreparation(current);
            if (current.Status == WorkflowStrategyMachineStatus.Started)
            {
                if (!expireActive || !CanExpire(current, now))
                    return;
                current = CreateExpiredView(current, causation.CommandId, now);
                AppendSnapshot(preparation, next, WorkflowStrategyMachineStatus.Started, current, now);
            }

            var result = PrepareStart(next, context, preparation, current.Status, now);
            if (!result.Success)
                throw new InvalidOperationException(result.ErrorMessage ?? "Could not start the next queued ITI signal.");
            var events = next.CreateWorkflowLifecycleEvents(new(preparation.Freeze()));
            foreach (var source in events)
                if (!state.Update(source with { CommandId = causation.CommandId }, causation))
                    throw new InvalidOperationException("Could not apply the next queued ITI signal.");
            expireActive = false;
        }
    }

    internal static bool CanExpire(IntrinsicTimeStrategyWorkflowView view, DateTime now) =>
        view.EntryCommit?.Phase is not (WorkflowEntryCommitPhase.Approved or WorkflowEntryCommitPhase.OutcomeUnknown) &&
        now >= Runtime.WorkflowCalculationRuntime.EffectiveDeadline(view) && view.FinancialHandoff?.Phase is not
            (RiskFinancialHandoffPhase.ConsumePending or RiskFinancialHandoffPhase.Consumed or
             RiskFinancialHandoffPhase.Submitted or RiskFinancialHandoffPhase.Authorized);

    /// <summary>Creates the initial workflow snapshot with the fixed deadline and pinned selection authority.</summary>
    static IntrinsicTimeStrategyWorkflowView CreateStartedView(ExecuteIntrinsicTimeStrategyWorkflowCommand command,
        DateTime now, DateTime expiresAtUtc)
    {
        return new IntrinsicTimeStrategyWorkflowView
        {
            EntityId = command.EntityId,
            FundId = command.FundId,
            WorkflowId = command.ProposedWorkflowId,
            TriggerEventId = command.TriggerEventId,
            CorrelationId = command.CorrelationId,
            CausationId = command.CausationId,
            WorkflowDefinitionVersion = command.WorkflowDefinitionVersion,
            AnalysisOnly = command.AnalysisOnly,
            Status = WorkflowStrategyMachineStatus.Started,
            CurrentStage = StrategyWorkflowStage.RegimeDiscovery,
            WorkflowRevision = 1,
            StartedAtUtc = now,
            UpdatedAtUtc = now,
            ExpiresAtUtc = expiresAtUtc,
            RegimeDiscovery = new StrategyWorkflowStageState
            {
                ProcessingStatus = StrategyActorProcessingStatus.Processing,
                StartedAtUtc = now,
                InputWorkflowRevision = 1,
                ExpiresAtUtc = expiresAtUtc
            },
            Outcome = StrategyWorkflowOutcome.None,
            TriggerEvent = command.TriggerEvent,
            // Explicitly pinned starts retain their frozen selection authority. The
            // Trade Selection boundary validates it before any Function dispatch.
            SelectionBinding = command.SelectionBinding,
            AssessmentBinding = command.AssessmentBinding,
            SelectionInitializationFailure = command.SelectionInitializationFailure
        };
    }

    /// <summary>Creates the command-owned source event from accepted business information.</summary>
    /// <param name = "current">The current business snapshot.</param>
    /// <param name = "causationId">The causation id business information.</param>
    /// <param name = "now">The observed UTC time used for deadline and lifecycle decisions.</param>
    /// <returns>The prepared business result or command acceptance.</returns>
    internal static IntrinsicTimeStrategyWorkflowView CreateExpiredView(IntrinsicTimeStrategyWorkflowView current, Guid causationId, DateTime now)
    {
        var failure = new StrategyPipelineFailure
        {
            ErrorCode = 23103,
            ErrorMessage = "The fixed workflow execution deadline was reached.",
            ErrorType = "RegimeDiscoveryTimedOut",
            FailedAtUtc = now
        };
        var stage = CurrentStage(current) with
        {
            ProcessingStatus = StrategyActorProcessingStatus.TimedOut,
            FailedAtUtc = now,
            Failure = failure
        };
        var expired = current with
        {
            Status = WorkflowStrategyMachineStatus.TimedOut,
            Outcome = StrategyWorkflowOutcome.TimedOut,
            WorkflowRevision = current.WorkflowRevision + 1,
            CausationId = causationId,
            UpdatedAtUtc = now,
            TerminalAtUtc = now,
            StopReasonCode = "WorkflowExecutionExpired"
        };
        return SetCurrentStage(expired, stage);
    }

    /// <summary>Evaluates current stage business information.</summary>
    /// <param name = "view">The immutable workflow snapshot.</param>
    /// <returns>The prepared business result or command acceptance.</returns>
    static StrategyWorkflowStageState CurrentStage(IntrinsicTimeStrategyWorkflowView view) => view.CurrentStage switch
    {
        StrategyWorkflowStage.RegimeDiscovery => view.RegimeDiscovery,
        StrategyWorkflowStage.MarketCondition => view.MarketCondition,
        StrategyWorkflowStage.TradeSelection => view.TradeSelection,
        StrategyWorkflowStage.OrderComposition => view.OrderComposition,
        StrategyWorkflowStage.RiskManagement => view.RiskManagement,
        _ => throw new ArgumentOutOfRangeException(nameof(view), view.CurrentStage, "A concrete stage is required.")
    };
    /// <summary>Evaluates set current stage business information.</summary>
    /// <param name = "view">The immutable workflow snapshot.</param>
    /// <param name = "stage">The stage business information.</param>
    /// <returns>The prepared business result or command acceptance.</returns>
    static IntrinsicTimeStrategyWorkflowView SetCurrentStage(IntrinsicTimeStrategyWorkflowView view, StrategyWorkflowStageState stage) => view.CurrentStage switch
    {
        StrategyWorkflowStage.RegimeDiscovery => view with
        {
            RegimeDiscovery = stage
        },
        StrategyWorkflowStage.MarketCondition => view with
        {
            MarketCondition = stage
        },
        StrategyWorkflowStage.TradeSelection => view with
        {
            TradeSelection = stage
        },
        StrategyWorkflowStage.OrderComposition => view with
        {
            OrderComposition = stage
        },
        StrategyWorkflowStage.RiskManagement => view with
        {
            RiskManagement = stage
        },
        _ => throw new ArgumentOutOfRangeException(nameof(view), view.CurrentStage, "A concrete stage is required.")
    };
    /// <summary>Evaluates append snapshot business information.</summary>
    /// <param name = "state">The authoritative state or local preparation snapshot, as declared by the method.</param>
    /// <param name = "command">The concrete command intent.</param>
    /// <param name = "previousStatus">The lifecycle status before this transition.</param>
    /// <param name = "view">The immutable workflow snapshot.</param>
    /// <param name = "now">The observed UTC time used for deadline and lifecycle decisions.</param>
    static void AppendSnapshot(WorkflowSnapshotPreparation state, ExecuteIntrinsicTimeStrategyWorkflowCommand command, WorkflowStrategyMachineStatus previousStatus, IntrinsicTimeStrategyWorkflowView view, DateTime now) => state.Record(new WorkflowSnapshotChange { SnapshotEventId = Guid.CreateVersion7(new DateTimeOffset(now, TimeSpan.Zero)), EntityId = command.EntityId, WorkflowId = view.WorkflowId, WorkflowRevision = view.WorkflowRevision, CorrelationId = view.CorrelationId, CausationId = view.CausationId, PreviousStatus = previousStatus, WorkflowDefinition = view, UpdatedAtUtc = now }, command);
    /// <summary>Evaluates ok business information.</summary>
    /// <param name = "command">The concrete command intent.</param>
    /// <returns>The prepared business result or command acceptance.</returns>
    static ServiceResult<GuidResult> Ok(ExecuteIntrinsicTimeStrategyWorkflowCommand command) => new ServiceOk<GuidResult>(new GuidResult(command.CommandId));

    /// <param name="command">
    /// The concrete workflow intent.
    /// The originating workflow command.
    /// </param>
    extension(ExecuteIntrinsicTimeStrategyWorkflowCommand command)
    {
        /// <summary>Checks ownership and required data of prepared workflow changes without mutation.</summary>
        ///
        /// <param name = "workflowChanges">The immutable proposals prepared from the current workflow and observed inputs.</param>
        /// <param name = "workflowTransition">The accepted proposals or business rejection.</param>
        /// <returns>True when every proposed workflow snapshot belongs to the command.</returns>
        internal bool Compute(IReadOnlyList<WorkflowSnapshotChange> workflowChanges, out WorkflowSnapshotTransition workflowTransition)
        {
            workflowTransition = workflowChanges.Any(change => change.WorkflowDefinition is null || !Equals(change.EntityId, command.EntityId)) ? new([], "IntrinsicTimeStrategyWorkflow: the computed workflow snapshot is missing or belongs to another entity.") : new(workflowChanges);
            return workflowTransition.RejectionReason is null;
        }

        /// <summary>Creates each ordered source event with the originating command identity.</summary>
        ///
        /// <param name = "workflowTransition">The accepted workflow snapshots.</param>
        /// <returns>The source events ready for state application.</returns>
        internal IReadOnlyList<WorkflowStrategyStateUpdatedEvent> CreateWorkflowLifecycleEvents(WorkflowSnapshotTransition workflowTransition) =>
            workflowTransition.WorkflowChanges.Select(change =>
            {
                var started = change.WorkflowRevision == 1 && change.WorkflowDefinition.Status == WorkflowStrategyMachineStatus.Started;
                var stale = started && workflowTransition.WorkflowChanges.Any(candidate => candidate.WorkflowId == change.WorkflowId &&
                    candidate.WorkflowDefinition.StopReasonCode == RegimeDiscoveryTriggerFreshness.StaleReason);
                return new WorkflowStrategyStateUpdatedEvent
                {
                    CommandId = command.CommandId, Subject = new(ActorType.Event, WorkflowStrategyStateUpdatedEvent.Actor, WorkflowStrategyStateUpdatedEvent.Verb, command.EntityId.Format()), Id = change.SnapshotEventId, EntityId = command.EntityId, AggregateId = command.EntityId.Format(), EventSource = command.EventSource, ReceivedOn = change.UpdatedAtUtc, WorkflowId = change.WorkflowId, WorkflowRevision = change.WorkflowRevision, CorrelationId = change.CorrelationId, CausationId = change.CausationId, PreviousStatus = change.PreviousStatus, WorkflowDefinition = change.WorkflowDefinition, UpdatedAtUtc = change.UpdatedAtUtc,
                    DispatchRegimeDiscovery = started && !stale, SkipPipelineDispatch = stale
                };
            }).ToArray();
    }
}
