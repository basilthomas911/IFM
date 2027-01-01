using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Identity;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.TradeSelection;
using TomasAI.IFM.Shared.EventModelActor;
using System.Text.Json;
using TomasAI.IFM.Framework.Serialization;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Realtime;
/// <summary>Requests acceptance first; only the committed dispatch may cross the composition pipeline boundary.</summary>
public static class ExecuteOrderComposition
{
    static readonly JsonSerializerOptions MarketDataSerializerOptions = new() { UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow };

    extension(WorkflowStrategyStateUpdatedEvent snapshot)
    {
        public async ValueTask ExecuteAsync(IIntrinsicTimeStrategyWorkflowRealtimeContext context)
        {
            ArgumentNullException.ThrowIfNull(context);
            ArgumentNullException.ThrowIfNull(snapshot);
            try
            {
                await PrepareOrDispatchAsync(snapshot, context).ConfigureAwait(false);
            }
            catch (CompositionMarketSourceException failure)
            {
                var view = snapshot.State;
                var now = context.TimeProvider.GetUtcNow().UtcDateTime;
                var command = new FailOrderCompositionCommand
                {
                    CommandId = snapshot.Id,
                    Subject = new(ActorType.Command, FailOrderCompositionCommand.Actor, FailOrderCompositionCommand.Verb, view.EntityId.Format()),
                    EntityId = view.EntityId,
                    WorkflowId = view.WorkflowId,
                    InputWorkflowRevision = view.WorkflowRevision,
                    SourceEventId = snapshot.Id,
                    CorrelationId = view.CorrelationId,
                    CausationId = snapshot.Id,
                    FailedAtUtc = now,
                    Failure = new()
                    {
                        ErrorCode = StartOrderCompositionPipelineCommand.ErrorId,
                        ErrorType = failure.CacheUnavailable ? "OptionChainUnavailable" : "OrderCompositionPreparationFailed",
                        ErrorMessage = failure.Code,
                        ErrorData = failure.Code,
                        FailedAtUtc = now
                    }
                };
                await IntrinsicTimeStrategyWorkflowRealtimeActor.FreezeCompositionFailureAsync(context, snapshot, command).ConfigureAwait(false);
            }
        }
    }

    static async ValueTask PrepareOrDispatchAsync(WorkflowStrategyStateUpdatedEvent snapshot, IIntrinsicTimeStrategyWorkflowRealtimeContext context)
    {
        var view = snapshot.State;
        if(await WorkflowPublicationDelivery.RecoverAsync(context,view,"composition-prepare").ConfigureAwait(false))return;
        using var preparationTrace = WorkflowTrace.Start("composer.prepare_or_dispatch", view);
        if (view.CompositionExecution is { } execution)
        {
            using var timing_composer_function_dispatch = WorkflowTrace.Start("composer.function_dispatch", view);
            await execution.DispatchAsync(context).ConfigureAwait(false);
            timing_composer_function_dispatch?.Stop();
            return;
        }

        if (view.CompositionDispatch is not null)
            throw new CompositionMarketSourceException("HistoricalCompositionRequiresNewWorkflow");
        var key = CompositionPreparationAcceptance.Key(view);
        using var timing_composer_preparation_read = WorkflowTrace.Start("composer.preparation.read", view);
        CompositionPreparation? prepared;
        if (view.DecisionRuntimeVersion > 0 || view.DailyFuturesEntry?.EsDaily is not null)
        {
            var inputs = context.CompositionInputs ?? throw new CompositionMarketSourceException("OC.INPUT.CACHE_NOT_READY");
            var capture = await inputs.CaptureAsync(view, context.ValueDateProvider.ValueDate).ConfigureAwait(false);
            prepared = capture.Preparation ?? throw new CompositionMarketSourceException(capture.Failure?.Code ?? "OC.INPUT.CACHE_NOT_READY");
        }
        else prepared = await context.CompositionPreparations.ReadAsync(key, default).ConfigureAwait(false);
        timing_composer_preparation_read?.Stop();
        if (prepared is null)
        {
            var selection = TradeSelectionContracts.ReadResult(view.TradeSelection.Result!);
            var policy = TradeSelectionContracts.Policy(view.SelectionBinding!, selection.SelectedCandidate!.CompositionPolicyReference);
            var construction = SelectionConstructionPolicy.Read(policy.PayloadJson);
            using var timing_composer_market_prepare = WorkflowTrace.Start("composer.market.prepare", view);
            var preparationDeadline = view.SelectionBinding?.SchemaVersion == 2 ? view.OrderComposition.ExpiresAtUtc ?? view.ExpiresAtUtc : view.CompositionHandoff!.Request.ExpiresAtUtc;
            CompositionPreparationResult result;
            if (construction.CachePolicy(selection.SelectedCandidate.StructureKey) is { } cached)
            {
                var bias = string.Equals(selection.SelectedCandidate.Bias, "Balanced", StringComparison.Ordinal) ? "Neutral" : selection.SelectedCandidate.Bias;
                var valueDate = context.ValueDateProvider.ValueDate;
                var horizon = view.TriggerEvent.EntityId.TimePeriod.ToString();
                var scope = global::TomasAI.IFM.Application.MarketData.OptionChainCache.StrategyOptionChainScope.Key(cached.ParameterSetId, cached.Version, valueDate, bias, horizon);
                var request = new global::TomasAI.IFM.Application.MarketData.Contracts.OptionChainSnapshotRequest(scope, Guid.Empty, valueDate, horizon, new(preparationDeadline), cached.MaximumQuoteAgeMilliseconds, cached.MaximumQuoteSkewMilliseconds)
                {
                    ConfigurationDigest = cached.ConfigurationDigest,
                    StrategyDefinitionId = selection.SelectedCandidate.StructureKey.Id,
                    StrategyDefinitionVersion = selection.SelectedCandidate.StructureKey.Version,
                    InstrumentRoot = selection.SelectedCandidate.Product.Symbol,
                    WorkflowId = view.WorkflowId.Value,
                    WorkflowRevision = view.WorkflowRevision
                };
                result = await context.MarketDataApi.PrepareCachedCompositionAsync(key, request, default).ConfigureAwait(false);
            }
            else
            {
                if (construction.MarketData is not { } marketData)
                    throw new CompositionMarketSourceException("CompositionUniverseUnqualified");
                CompositionMarketDataPlan plan;
                try
                {
                    plan = marketData.Deserialize<CompositionMarketDataPlan>(MarketDataSerializerOptions) ?? throw new CompositionMarketSourceException("CompositionUniverseUnqualified");
                }
                catch (JsonException)
                {
                    throw new CompositionMarketSourceException("CompositionUniverseUnqualified");
                }

                if (!string.Equals(plan.Root, selection.SelectedCandidate.Product.Symbol, StringComparison.Ordinal))
                    throw new CompositionMarketSourceException("CompositionUniverseUnqualified");
                // Futures retain their existing bounded preparation. Automated option composition never waits on cold acquisition.
                if (plan.IncludeOptions)
                    throw new CompositionMarketSourceException("OptionChainCachePolicyRequired");
                result = await context.MarketDataApi.PrepareCompositionAsync(key, plan, view.TriggerEvent.EntityId.TimePeriod.ToString(), new(preparationDeadline), default).ConfigureAwait(false);
            }

            timing_composer_market_prepare?.Stop();
            prepared = result.Preparation ?? throw new CompositionMarketSourceException(result.Failure?.Code ?? "CompositionPreparationUnavailable", result.Failure is { Input: "OptionChainCache", Detail: "Deferred" or "NoTrade" });
        }

        using var timing_composer_preparation_validate = WorkflowTrace.Start("composer.preparation.validate", view);
        CompositionPreparationService.Validate(prepared);
        timing_composer_preparation_validate?.Stop();
        var command = new AcceptOrderCompositionPreparationCommand
        {
            // Snapshot identity was durably chosen before this notification; retries retain one command identity.
            CommandId = prepared.Snapshot.SnapshotId,
            Subject = new(ActorType.Command, AcceptOrderCompositionPreparationCommand.Actor, AcceptOrderCompositionPreparationCommand.Verb, view.EntityId.Format()),
            EntityId = view.EntityId,
            WorkflowId = view.WorkflowId,
            InputWorkflowRevision = view.WorkflowRevision,
            Evidence = CompositionPreparationAcceptance.Reference(prepared),
            PreparedMarketPayload = MessagePackBinarySerializer.Shared.Serialize(prepared)
        };
        if (MessagePackBinarySerializer.MeasureEncoded(command) >= TradeSelectionContracts.MaximumTransportBytes)
            throw new CompositionMarketSourceException("CompositionPreparationPayloadTooLarge");
        using var timing_composer_acceptance_send = WorkflowTrace.Start("composer.acceptance.send", view);
        await WorkflowPublicationDelivery.PublishAsync(context,view,command,"composition-prepare").ConfigureAwait(false);
        timing_composer_acceptance_send?.Stop();
    }
}
