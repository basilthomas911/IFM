using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime;
﻿using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Identity;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Events;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RiskManager.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Portfolio;
using TomasAI.IFM.Domain.Trade.Shared.Order;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.Exceptions;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RiskManager.Realtime;
/// <summary>Maps committed workflow snapshots to preparation or the exact saved Function request. It never constructs fresh retry inputs.</summary>
public static class ExecuteRiskManagement
{

    extension(WorkflowStrategyStateUpdatedEvent snapshot)
    {
        public async ValueTask ExecuteAsync(IIntrinsicTimeStrategyWorkflowRealtimeContext context)
        {
            ArgumentNullException.ThrowIfNull(context);
            ArgumentNullException.ThrowIfNull(snapshot);
            if(await WorkflowPublicationDelivery.RecoverAsync(context,snapshot.State).ConfigureAwait(false))return;
            using var trace = WorkflowTrace.Start("risk.dispatch", snapshot.State);
            using var currentViewTrace = WorkflowTrace.Start("risk.dispatch.current_view", snapshot.State);
            var view = await context.ReadActiveWorkflowAsync(snapshot.EntityId).ConfigureAwait(false);
            currentViewTrace?.Stop();
            if (view is not { Status: WorkflowStrategyMachineStatus.Started, CurrentStage: StrategyWorkflowStage.RiskManagement } || view.WorkflowId != snapshot.WorkflowId || view.WorkflowRevision != snapshot.WorkflowRevision)
                return;
            if (view.ExecutionGrantId != Guid.Empty)
            {
                var route = context.Options.SubmissionRoute ?? throw new InvalidOperationException("ES_DAILY.OWNER_UNAVAILABLE");
                var receipt = await route.SubmitAsync(view).ConfigureAwait(false);
                await WorkflowPublicationDelivery.PublishAsync(context,view,new CompleteRiskManagementCommand
                {
                    CommandId = StableId(view.WorkflowId,view.WorkflowRevision,receipt,"EsDailySubmission"),
                    Subject = new(ActorType.Command,CompleteRiskManagementCommand.Actor,CompleteRiskManagementCommand.Verb,view.EntityId.Format()),
                    EntityId = view.EntityId, WorkflowId = view.WorkflowId, InputWorkflowRevision = view.WorkflowRevision,
                    SourceEventId = receipt, CorrelationId = view.CorrelationId, CausationId = view.OrderComposition.SourceEventId,
                    CompletedAtUtc = context.TimeProvider.GetUtcNow().UtcDateTime, SubmissionReceipt = receipt
                }).ConfigureAwait(false);
                return;
            }
            if (view.DecisionRuntimeVersion > 0)
            {
                if (view.EntryCommit is not null) await PreparedPortfolioRisk.CommitAsync(view, context).ConfigureAwait(false);
                else await PreparedPortfolioRisk.EvaluateAsync(view, context).ConfigureAwait(false);
                return;
            }
            if (view.RiskManagement.ProcessingStatus == StrategyActorProcessingStatus.Completed)
            {
                await view.ExecuteFinancialHandoffAsync(context).ConfigureAwait(false);
                return;
            }

            if (view.SelectionBinding?.SchemaVersion == 2)
            {
                await EvaluatePortfolioAsync(view, context).ConfigureAwait(false);
                return;
            }

            if (view.RiskExecution is not { } execute)
            {
                if(await WorkflowPublicationDelivery.RecoverAsync(context,view,"risk-prepare").ConfigureAwait(false))return;
                await EnsureFundCompositionAsync(view, context).ConfigureAwait(false);
                var prepare = new PrepareRiskManagementCommand
                {
                    CommandId = StableId(view.WorkflowId, view.WorkflowRevision, view.OrderComposition.SourceEventId, PrepareRiskManagementCommand.Verb),
                    EntityId = view.EntityId,
                    Subject = new(ActorType.Command, PrepareRiskManagementCommand.Actor, PrepareRiskManagementCommand.Verb, view.EntityId.Format()),
                    WorkflowId = view.WorkflowId,
                    InputWorkflowRevision = view.WorkflowRevision,
                    EvidenceCollected = true
                };
                var candidate = view.OrderComposition.Result!.ReadCompositionResult().Candidate!;
                var reference = view.SelectionBinding!.CatalogDefinitions
                    .Single(x => x.Key == candidate.DeploymentKey).PipelineParameters
                    .SingleOrDefault(x => x.Kind == CatalogPipelineParameterKind.RiskManagement);
                if (reference is not null)
                {
                    var policy = await context.ConfigurationDb.GetSelectionPipelinePolicyAsync(reference.Kind, reference.Id, reference.Version).ConfigureAwait(false);
                    if (policy is not null)
                    {
                        var financial = await context.FinancialApi.GetFinancialAdmissionSnapshotAsync(
                            new() { PortfolioId = candidate.PortfolioId, FundId = candidate.FundId, Access = new("IntrinsicTimeStrategyWorkflow", ["LedgerRead"], [candidate.PortfolioId]) },
                            new(candidate.DeploymentKey, FinancialScopeKeys.Underlying(candidate.Product.Symbol, candidate.Product.Exchange, candidate.Product.Currency))).ConfigureAwait(false);
                        prepare = global::TomasAI.IFM.Shared.EventModelActor.MessageOrigins.Copy(prepare, prepare with
                        {
                            Policy = policy,
                            Financial = financial.Success ? financial.Value : null,
                            EvidenceCollectedAtUtc = context.TimeProvider.GetUtcNow().UtcDateTime
                        });
                    }
                }
                await WorkflowPublicationDelivery.PublishAsync(context,view,prepare,"risk-prepare").ConfigureAwait(false);
                return;
            }

            RiskUnitModel.Require(string.Equals(execute.InputSha256, execute.Fingerprint(), StringComparison.Ordinal) && execute.WorkflowId == view.WorkflowId && execute.InputWorkflowRevision == view.WorkflowRevision, "RM.DISPATCH.INVALID");
            var remaining = execute.ExpiresAtUtc - context.TimeProvider.GetUtcNow().UtcDateTime;
            using var timeout = new CancellationTokenSource((remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero) + TimeSpan.FromSeconds(5));
            // A lost reply is recoverable by redispatching this persisted invocation, not by inventing a failed business outcome.
            var reply = await context.RequestFunctionAsync<ExecuteRiskManagementPipelineCommand, RiskManagementExecutionId, FunctionResult<RiskManagementFunctionCompletedEvent, RiskManagementFunctionFailedEvent>>(execute, timeout.Token).ConfigureAwait(false);
            var terminal = reply.Value ?? throw new InvalidDataException("Missing Risk Function reply.");
            RiskUnitModel.Require(terminal.IsTerminal, "RM.RESULT.INVALID");
            if (terminal.Completed is { } completed)
            {
                RiskUnitModel.Require(completed.Id == execute.CommandId && completed.CommandId == execute.CommandId && completed.WorkflowId == execute.WorkflowId && completed.EntityId == execute.WorkflowEntityId && completed.InputWorkflowRevision == execute.InputWorkflowRevision && string.Equals(completed.RequestFingerprint, execute.InputSha256, StringComparison.Ordinal), "RM.RESULT.INVALID");
                var command = new CompleteRiskManagementCommand
                {
                    CommandId = StableId(execute.WorkflowId, execute.InputWorkflowRevision, execute.CommandId, CompleteRiskManagementCommand.Verb),
                    Subject = new(ActorType.Command, CompleteRiskManagementCommand.Actor, CompleteRiskManagementCommand.Verb, execute.WorkflowEntityId.Format()),
                    EntityId = execute.WorkflowEntityId,
                    WorkflowId = execute.WorkflowId,
                    InputWorkflowRevision = execute.InputWorkflowRevision,
                    SourceEventId = completed.Id,
                    Result = StrategyStageResultEnvelope.CreateRisk(completed.Result),
                    CorrelationId = execute.CorrelationId,
                    CausationId = completed.Id,
                    CompletedAtUtc = completed.Result.ProducedAtUtc
                };
                await WorkflowPublicationDelivery.PublishAsync(context,view,command).ConfigureAwait(false);
            }
            else
            {
                var failed = terminal.Failed!;
                RiskUnitModel.Require(failed.CommandId == execute.CommandId && failed.WorkflowId == execute.WorkflowId && failed.EntityId == execute.WorkflowEntityId && failed.InputWorkflowRevision == execute.InputWorkflowRevision, "RM.RESULT.INVALID");
                var command = new FailRiskManagementCommand
                {
                    CommandId = StableId(execute.WorkflowId, execute.InputWorkflowRevision, execute.CommandId, FailRiskManagementCommand.Verb),
                    Subject = new(ActorType.Command, FailRiskManagementCommand.Actor, FailRiskManagementCommand.Verb, execute.WorkflowEntityId.Format()),
                    EntityId = execute.WorkflowEntityId,
                    WorkflowId = execute.WorkflowId,
                    InputWorkflowRevision = execute.InputWorkflowRevision,
                    SourceEventId = execute.CommandId,
                    CorrelationId = execute.CorrelationId,
                    CausationId = execute.CommandId,
                    FailedAtUtc = failed.ErrorDate,
                    Failure = new()
                    {
                        ErrorCode = failed.ErrorCode,
                        ErrorType = "RiskManagementFailed",
                        ErrorMessage = failed.ErrorMessage,
                        ErrorData = failed.ReasonCode,
                        FailedAtUtc = failed.ErrorDate
                    }
                };
                await WorkflowPublicationDelivery.PublishAsync(context,view,command).ConfigureAwait(false);
            }
        }
    }

    static Guid StableId(StrategyWorkflowId workflow, long revision, Guid invocation, string verb) => new(SHA256.HashData(Encoding.UTF8.GetBytes($"{workflow}|{revision}|{invocation}|{verb}")).AsSpan(0, 16));
    static async ValueTask EvaluatePortfolioAsync(IntrinsicTimeStrategyWorkflowView view, IIntrinsicTimeStrategyWorkflowRealtimeContext context)
    {
        var now = context.TimeProvider.GetUtcNow().UtcDateTime;
        EvaluatePortfolioOrderCompositionCommand request;
        try
        {
            request = context.Publications?.FreezeInput(WorkflowPublicationDelivery.Key(view,"portfolio-request"),WorkflowPublicationDelivery.Digest(view),
                ()=>PortfolioOrderCompositionMapper.CreateRequest(view, context.Options.PortfolioId, now))
                ?? PortfolioOrderCompositionMapper.CreateRequest(view, context.Options.PortfolioId, now);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or OverflowException)
        {
            await FailAsync(view, context, "RM.PORTFOLIO.MAPPING_FAILED", ex.Message, now).ConfigureAwait(false);
            return;
        }

        using var timeout = new CancellationTokenSource((request.ExpiresAtUtc > now ? request.ExpiresAtUtc - now : TimeSpan.Zero) + TimeSpan.FromSeconds(5));
        using var authorizationTrace = WorkflowTrace.Start("risk.portfolio.evaluate", view);
        var reply = await context.PortfolioOrderComposition.EvaluateAsync(request, timeout.Token).ConfigureAwait(false);
        authorizationTrace?.Stop();
        if (!reply.Success || reply.Value is null)
        {
            // A transport refusal or missing reply is not proof that the financial
            // operation did not commit. Retry/reconcile its exact frozen request.
            throw new IOException($"RM.PORTFOLIO.OUTCOME_UNKNOWN: ErrorCode={reply.ErrorCode};ErrorMessage={reply.ErrorMessage}");
        }

        if (reply.Value.Failed is { } failed)
        {
            await FailAsync(view, context, "RM.PORTFOLIO.DECISION_FAILED", $"ErrorCode={failed.ErrorCode};ErrorType={failed.ErrorType};ErrorMessage={failed.ErrorMessage};ErrorData={failed.ErrorData}", failed.ErrorDate).ConfigureAwait(false);
            return;
        }

        var completed = reply.Value.Completed;
        if (completed is null)
        {
            await FailAsync(view, context, "RM.PORTFOLIO.RESULT_MISSING", "Portfolio returned no terminal result.", now).ConfigureAwait(false);
            return;
        }

        try
        {
            PortfolioOrderCompositionMapper.ValidateCompletion(view, request, completed);
            // The accepted Portfolio decision is committed by CompleteRiskManagement first.
            // Its durable projector admits opening execution; no broker effect precedes that commit.
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or OverflowException)
        {
            await FailAsync(view, context, "RM.TRADE_ORDER.DISPATCH_FAILED", ex.Message, now).ConfigureAwait(false);
            return;
        }

        var command = new CompleteRiskManagementCommand
        {
            CommandId = StableId(view.WorkflowId, view.WorkflowRevision, completed.Id, "CompletePortfolioRiskManagement"),
            Subject = new(ActorType.Command, CompleteRiskManagementCommand.Actor, CompleteRiskManagementCommand.Verb, view.EntityId.Format()),
            EntityId = view.EntityId,
            WorkflowId = view.WorkflowId,
            InputWorkflowRevision = view.WorkflowRevision,
            SourceEventId = completed.Id,
            CorrelationId = view.CorrelationId,
            CausationId = completed.Id,
            CompletedAtUtc = completed.CommittedAtUtc,
            PortfolioDecision = PortfolioOrderCompositionMapper.ToDecision(completed.Receipt)
        };
        await WorkflowPublicationDelivery.PublishAsync(context,view,command).ConfigureAwait(false);
    }

    internal static async ValueTask FailAsync(IntrinsicTimeStrategyWorkflowView view, IIntrinsicTimeStrategyWorkflowRealtimeContext context, string reasonCode, string details, DateTime failedAtUtc)
    {
        var source = PortfolioOrderCompositionMapper.StableId(view.WorkflowId.Value, reasonCode + "/" + view.WorkflowRevision);
        var command = new FailRiskManagementCommand
        {
            CommandId = StableId(view.WorkflowId, view.WorkflowRevision, source, FailRiskManagementCommand.Verb),
            Subject = new(ActorType.Command, FailRiskManagementCommand.Actor, FailRiskManagementCommand.Verb, view.EntityId.Format()),
            EntityId = view.EntityId,
            WorkflowId = view.WorkflowId,
            InputWorkflowRevision = view.WorkflowRevision,
            SourceEventId = source,
            CorrelationId = view.CorrelationId,
            CausationId = view.OrderComposition.SourceEventId,
            FailedAtUtc = DateTime.SpecifyKind(failedAtUtc, DateTimeKind.Utc),
            Failure = new StrategyPipelineFailure
            {
                ErrorCode = 23026,
                ErrorType = "PortfolioOrderCompositionFailed",
                ErrorMessage = "RiskManager-to-Portfolio order composition failed.",
                ErrorData = $"{reasonCode};{details}",
                FailedAtUtc = DateTime.SpecifyKind(failedAtUtc, DateTimeKind.Utc)
            }
        };
        await WorkflowPublicationDelivery.PublishAsync(context,view,command).ConfigureAwait(false);
    }

    // Only a workflow-accepted Composer result may advance the Fund. Read each committed
    // checkpoint first so redispatch after a lost reply never repeats a versioned mutation.
    internal static async Task EnsureFundCompositionAsync(IntrinsicTimeStrategyWorkflowView view, IIntrinsicTimeStrategyWorkflowRealtimeContext context)
    {
        using var trace = WorkflowTrace.Start("risk.fund_composition", view);
        var result = view.OrderComposition.Result!.ReadCompositionResult();
        var candidate = result.Candidate!;
        using var readTrace = WorkflowTrace.Start("risk.fund_composition.get_order", view);
        var read = await context.PortfolioQueries.GetOrderAsync(checked((int)candidate.OrderId)).ConfigureAwait(false);
        readTrace?.Stop();
        var order = read.Value;
        RiskUnitModel.Require(read.Success && order is not null && order.WorkflowId == view.WorkflowId.Value && order.PortfolioId == candidate.PortfolioId && order.FundId == candidate.FundId, "RM.HANDOFF.FUND_NOT_READY");
        var id = new Domain.Portfolio.Shared.Identities.PortfolioFundOrderId(candidate.PortfolioId, candidate.FundId, checked((int)candidate.OrderId));
        if (string.Equals(order!.Status, "TemplateSelected", StringComparison.Ordinal))
        {
            using var composingTrace = WorkflowTrace.Start("risk.fund_composition.mark_composing", view);
            read = await context.PortfolioCommands.MarkComposingAsync(id, order.AggregateVersion, view.CompositionExecution!.CommandId).ConfigureAwait(false);
            RiskUnitModel.Require(read.Success && read.Value is not null, "RM.HANDOFF.FUND_NOT_READY");
            order = read.Value!;
        }

        if (string.Equals(order.Status, "Composing", StringComparison.Ordinal))
        {
            using var composedTrace = WorkflowTrace.Start("risk.fund_composition.record_composed", view);
            read = await context.PortfolioCommands.RecordComposedAsync(id, order.AggregateVersion, new() { ResultId = result.ResultId, ResultSha256 = view.OrderComposition.Result.PayloadSha256, InvocationId = view.CompositionExecution!.CommandId, EvaluatedAtUtc = view.CompositionExecution.EvaluatedAtUtc, ExpiresAtUtc = candidate.ValidUntilUtc }).ConfigureAwait(false);
            RiskUnitModel.Require(read.Success && read.Value is not null, "RM.HANDOFF.FUND_NOT_READY");
            order = read.Value!;
        }

        RiskUnitModel.Require(string.Equals(order.Status, "RiskPending", StringComparison.Ordinal) && order.CompositionResultId == result.ResultId && string.Equals(order.CompositionResultHash, view.OrderComposition.Result.PayloadSha256, StringComparison.Ordinal), "RM.HANDOFF.FUND_NOT_READY");
    }
}
