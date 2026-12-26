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

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command;
/// <summary>Handles failed Regime Discovery completion.</summary>
public static class FailRegimeDiscovery
{

    /// <param name="command">
    /// The concrete workflow command.
    /// The concrete command intent.
    /// </param>
    extension(FailRegimeDiscoveryCommand command)
    {
        /// <summary>Records the Regime failure or timeout and closes the workflow.</summary>
        ///
        /// <param name = "context">The authorized workflow services, clock, and logger.</param>
        /// <param name = "state">The authoritative workflow state.</param>
        /// <returns>The command acceptance or rejection.</returns>
        public ServiceResult<GuidResult> Execute(ICommandActorContext<IntrinsicTimeStrategyWorkflowCommandActor> context, IntrinsicTimeStrategyWorkflowCommandState state)
        {
            ArgumentNullException.ThrowIfNull(state);
            var preparation = new WorkflowSnapshotPreparation(state.DecisionView);
            var preparationResult = PrepareWorkflow(command, context, preparation);
            if (!preparationResult.Success)
                return preparationResult;
            var errorMsg = "IntrinsicTimeStrategyWorkflow.STATE.APPLY_FAILED: unable to apply FailRegimeDiscovery event";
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
        internal ServiceResult<GuidResult> PrepareWorkflow(ICommandActorContext<IntrinsicTimeStrategyWorkflowCommandActor> context, WorkflowSnapshotPreparation state)
        {
            ArgumentNullException.ThrowIfNull(command);
            ArgumentNullException.ThrowIfNull(context);
            ArgumentNullException.ThrowIfNull(state);
            var current = state.CurrentView;
            if (current is not { Status: WorkflowStrategyMachineStatus.Started } || current.WorkflowId != command.WorkflowId || current.WorkflowRevision != command.InputWorkflowRevision || current.CurrentStage != StrategyWorkflowStage.RegimeDiscovery || current.RegimeDiscovery.SourceEventId == command.SourceEventId)
            {
                LogStale(context, command, current);
                return Ok(command);
            }

            var now = context.TimeProvider.GetUtcNow().UtcDateTime;
            if (command.CheckTriggerFreshness && now < current.ExpiresAtUtc)
            {
                var stale = RegimeDiscoveryTriggerFreshness.StopIfStale(current, context.ExecutionOptions, now);
                if (stale is not null)
                    AppendSnapshot(state, command, current.Status, stale, now);
                return Ok(command);
            }
            var timedOut = now >= Runtime.WorkflowCalculationRuntime.EffectiveDeadline(current) || IsTimeout(command.Failure);
            var notReady = !timedOut && command.Failure.ErrorType == "ConfigurationUnavailable" &&
                command.Failure.ErrorData.Split(';').Contains("RD.INIT.PARAMETER_CACHE_NOT_READY", StringComparer.Ordinal);
            const string readinessReason = "Regime Discovery: The published parameter generation is not ready.";
            var updated = current with
            {
                Status = notReady ? WorkflowStrategyMachineStatus.Completed : timedOut ? WorkflowStrategyMachineStatus.TimedOut : WorkflowStrategyMachineStatus.Failed,
                Outcome = notReady ? StrategyWorkflowOutcome.NoTrade : timedOut ? StrategyWorkflowOutcome.TimedOut : StrategyWorkflowOutcome.PipelineFailed,
                WorkflowRevision = current.WorkflowRevision + 1,
                CausationId = command.CausationId,
                UpdatedAtUtc = now,
                TerminalAtUtc = now,
                StopReasonCode = notReady ? "RD.INIT.PARAMETER_CACHE_NOT_READY" : timedOut ? "PipelineTimedOut" : command.Failure.ErrorCode.ToString(System.Globalization.CultureInfo.InvariantCulture),
                RegimeDiscovery = current.RegimeDiscovery with
                {
                    ProcessingStatus = notReady ? StrategyActorProcessingStatus.Completed : timedOut ? StrategyActorProcessingStatus.TimedOut : StrategyActorProcessingStatus.Failed,
                    ContinuationDecision = notReady ? StrategyWorkflowContinuationDecision.Stop : current.RegimeDiscovery.ContinuationDecision,
                    ReasonSentence = notReady ? readinessReason : current.RegimeDiscovery.ReasonSentence,
                    FailedAtUtc = now,
                    Failure = command.Failure,
                    SourceEventId = command.SourceEventId,
                    ParameterSetId = command.ParameterSetId,
                    ParameterSetVersion = command.ParameterSetVersion,
                    ParameterPayloadSha256 = command.ParameterPayloadSha256
                }
            };
            AppendSnapshot(state, command, current.Status, updated, now);
            if (timedOut)
                LogDeadline(context, command, updated);
            return Ok(command);
        }
    }

    /// <summary>Evaluates is timeout business information.</summary>
    /// <param name = "failure">The failure business information.</param>
    /// <returns>The prepared business result or command acceptance.</returns>
    static bool IsTimeout(StrategyPipelineFailure failure) => failure.ErrorCode == 23103 || failure.ErrorType.Contains("Timeout", StringComparison.OrdinalIgnoreCase) || failure.ErrorType.Contains("TimedOut", StringComparison.OrdinalIgnoreCase);
    /// <summary>Evaluates append snapshot business information.</summary>
    /// <param name = "state">The authoritative state or local preparation snapshot, as declared by the method.</param>
    /// <param name = "command">The concrete command intent.</param>
    /// <param name = "previousStatus">The lifecycle status before this transition.</param>
    /// <param name = "view">The immutable workflow snapshot.</param>
    /// <param name = "now">The observed UTC time used for deadline and lifecycle decisions.</param>
    static void AppendSnapshot(WorkflowSnapshotPreparation state, FailRegimeDiscoveryCommand command, WorkflowStrategyMachineStatus previousStatus, IntrinsicTimeStrategyWorkflowView view, DateTime now) => state.Record(new WorkflowSnapshotChange { SnapshotEventId = Guid.CreateVersion7(new DateTimeOffset(now, TimeSpan.Zero)), EntityId = command.EntityId, WorkflowId = view.WorkflowId, WorkflowRevision = view.WorkflowRevision, CorrelationId = view.CorrelationId, CausationId = view.CausationId, PreviousStatus = previousStatus, WorkflowDefinition = view, UpdatedAtUtc = now }, command);
    /// <summary>Evaluates log stale business information.</summary>
    /// <param name = "context">The authorized actor services and logging context.</param>
    /// <param name = "command">The concrete command intent.</param>
    /// <param name = "current">The current business snapshot.</param>
    static void LogStale(ICommandActorContext<IntrinsicTimeStrategyWorkflowCommandActor> context, FailRegimeDiscoveryCommand command, IntrinsicTimeStrategyWorkflowView? current)
    {
        if (context.Logger.IsEnabled(global::Microsoft.Extensions.Logging.LogLevel.Warning))
            global::TomasAI.IFM.Domain.Trade.TradeBoundaryDiagnosticLog.Write69(context.Logger, nameof(FailRegimeDiscovery), nameof(LogStale), command.CommandName, command.Subject.EntityId, current?.WorkflowId, current?.WorkflowRevision);
    }

    /// <summary>Evaluates log deadline business information.</summary>
    /// <param name = "context">The authorized actor services and logging context.</param>
    /// <param name = "command">The concrete command intent.</param>
    /// <param name = "view">The immutable workflow snapshot.</param>
    static void LogDeadline(ICommandActorContext<IntrinsicTimeStrategyWorkflowCommandActor> context, FailRegimeDiscoveryCommand command, IntrinsicTimeStrategyWorkflowView view)
    {
        if (context.Logger.IsEnabled(global::Microsoft.Extensions.Logging.LogLevel.Warning))
            global::TomasAI.IFM.Domain.Trade.TradeBoundaryDiagnosticLog.Write70(context.Logger, nameof(FailRegimeDiscovery), nameof(LogDeadline), command.Subject.EntityId, view.WorkflowId, view.WorkflowRevision);
    }

    /// <summary>Evaluates ok business information.</summary>
    /// <param name = "command">The concrete command intent.</param>
    /// <returns>The prepared business result or command acceptance.</returns>
    static ServiceResult<GuidResult> Ok(FailRegimeDiscoveryCommand command) => new ServiceOk<GuidResult>(new GuidResult(command.CommandId));

    /// <param name="command">
    /// The concrete workflow intent.
    /// The originating workflow command.
    /// </param>
    extension(FailRegimeDiscoveryCommand command)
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
        internal IReadOnlyList<WorkflowStrategyStateUpdatedEvent> CreateWorkflowLifecycleEvents(WorkflowSnapshotTransition workflowTransition) => workflowTransition.WorkflowChanges.Select(change => new WorkflowStrategyStateUpdatedEvent { CommandId = command.CommandId, Subject = new(ActorType.Event, WorkflowStrategyStateUpdatedEvent.Actor, WorkflowStrategyStateUpdatedEvent.Verb, command.EntityId.Format()), Id = change.SnapshotEventId, EntityId = command.EntityId, AggregateId = command.EntityId.Format(), EventSource = command.EventSource, ReceivedOn = change.UpdatedAtUtc, WorkflowId = change.WorkflowId, WorkflowRevision = change.WorkflowRevision, CorrelationId = change.CorrelationId, CausationId = change.CausationId, PreviousStatus = change.PreviousStatus, WorkflowDefinition = change.WorkflowDefinition, UpdatedAtUtc = change.UpdatedAtUtc }).ToArray();
    }
}
