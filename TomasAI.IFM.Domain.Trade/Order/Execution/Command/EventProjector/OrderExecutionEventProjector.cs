using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Execution;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Execution;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Realtime;
using Microsoft.Extensions.Logging;
using System.Collections.Immutable;
using TomasAI.IFM.Application.EventProjector;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Domain.Trade.Futures.Option.Command.Actor;
using TomasAI.IFM.Domain.Trade.Futures.Command.Actor;
using TomasAI.IFM.Domain.Trade.Model;
using TomasAI.IFM.Domain.Trade.Order.Command.Actor;
using TomasAI.IFM.Domain.Trade.Order.Execution.Command.Actor;
using TomasAI.IFM.Domain.Trade.Order.Broker.Command.Actor;
using TomasAI.IFM.Domain.Trade.Shared.Futures.Option;
using TomasAI.IFM.Domain.Trade.Shared.Futures;
using TomasAI.IFM.Domain.Trade.Shared.Futures.Option.Position;
using TomasAI.IFM.Domain.Trade.Shared.Futures.Position;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Order;
using TomasAI.IFM.Domain.Trade.Shared.Order.Execution;
using TomasAI.IFM.Domain.Trade.Shared.Order.Broker;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Order.Execution.Command.EventProjector;
public sealed class OrderExecutionEventProjector : ConventionalEventProjector<OrderExecutionCommandActor>
{
    readonly IOrderExecutionCommandContext context;
    readonly ImmutableArray<EventProjectionDescriptor> descriptors;
    public OrderExecutionEventProjector(ICommandActorContext<OrderExecutionCommandActor> actorContext, EventProjectorReliabilityOptions? options = null) : base(Typed(actorContext).DurableReplayQueue, Typed(actorContext).DbEventSource, Typed(actorContext).Logger, options)
    {
        context = Typed(actorContext);
        descriptors = [DescribeNotification<OrderExecutionChangedEvent, OrderExecutionId>(ProjectAsync, publishProcessingAfterApply: true).WithReadModelRebuild(async (source, token) => await context.DbFactory.TradeDb.UpsertOrderExecutionAsync(((OrderExecutionChangedEvent)source).OrderExecutionDefinition, token).ConfigureAwait(false)), DescribeNotification<OrderSubscriptionOwnershipTransferredEvent, OrderExecutionId>(
            (changed, projection) => context.Container.Resolve<ICommittedCompositionSubscriptionProjector>().ProjectCommittedAsync(changed, projection))];
    }

    public override IReadOnlyCollection<EventProjectionDescriptor> ProjectionDescriptors => descriptors;
    public override IReadOnlyCollection<Type> ProjectedEventTypes => [typeof(OrderExecutionChangedEvent), typeof(OrderSubscriptionOwnershipTransferredEvent)];

    async Task ProjectAsync(OrderExecutionChangedEvent changed, ProjectionExecutionContext projection)
    {
        if (changed.VerifiedPriceCorrectionId != Guid.Empty) return;
        try
        {
            await ProjectCoreAsync(changed).ConfigureAwait(false);
            if (CanonicalSubscriptionOwnershipBridge.IsSelected(changed) || changed.OrderExecutionDefinition.PositionType == TradeOrderPositionType.Closing)
                await context.Container.Resolve<CanonicalSubscriptionOwnershipBridge>().ProjectAsync(changed, projection).ConfigureAwait(false);
            if ((changed.ClosedPositions.Length != 0 || changed.OrderExecutionDefinition.Order.StrategyWorkflowId is not null
                && changed.OrderExecutionDefinition.Fills.Length == 0
                && changed.OrderExecutionDefinition.Status is OrderExecutionStatus.Cancelled or OrderExecutionStatus.Rejected)
                && context.EsDailySettlement is { } capacity)
                await capacity.ClosedAsync(changed).ConfigureAwait(false);
            await Strategy.Workflow.IntrinsicTime.Execution.DailyFuturesEntrySettlement.NotifyAsync(context.ActorService,
                changed.OrderExecutionDefinition).ConfigureAwait(false);
            if (changed.OrderExecutionDefinition.Order.StrategyWorkflowId is not null)
            {
                var store = context.Container.Resolve<Strategy.Workflow.IntrinsicTime.Execution.Projection.StrategyExecutionHandoffReadStore>();
                if (await store.ReadAsync(changed.EntityId).ConfigureAwait(false) is { } opening)
                    await context.Container.Resolve<Strategy.Workflow.IntrinsicTime.Execution.StrategyExecutionHandoffProcessor>()
                        .StepAsync(opening).ConfigureAwait(false);
            }
        }
        catch (Exception error)
        {
            context.Logger.LogError(error, "Order execution projection remains pending for {ExecutionId}; source command {CommandId}.", changed.EntityId.Format(), changed.CommandId);
            throw;
        }
    }

    async Task ProjectCoreAsync(OrderExecutionChangedEvent changed)
    {
        if (changed.VerifiedPriceCorrectionId != Guid.Empty) return;
        context.Logger.LogInformation("OrderSubmission ExecutionEvent OrderId={OrderId} ExecutionId={ExecutionId} SourceEventId={SourceEventId} Status={Status} FilledQuantity={FilledQuantity} FillCount={FillCount} WorkflowId={WorkflowId}", changed.OrderExecutionDefinition.TradeOrderId.Format(), changed.EntityId.Format(), changed.Id, changed.OrderExecutionDefinition.Status, changed.OrderExecutionDefinition.CumulativeFilledQuantity, changed.OrderExecutionDefinition.Fills.Length, changed.OrderExecutionDefinition.Order.StrategyWorkflowId);
        if (!string.Equals(context.DbFactory.TradeDb.ProviderName, "System.Data.Postgres", StringComparison.Ordinal))
            await context.DbFactory.TradeDb.UpsertOrderExecutionAsync(changed.OrderExecutionDefinition).ConfigureAwait(false);
        if (changed.OrderExecutionDefinition.Status == OrderExecutionStatus.Pending && changed.OrderExecutionDefinition.Channel == ExecutionChannel.Broker)
        {
            await BeginBrokerExecutionAsync(changed).ConfigureAwait(false);
            return;
        }

        if (changed.OrderExecutionDefinition.Status is OrderExecutionStatus.Cancelled or OrderExecutionStatus.Rejected && changed.OrderExecutionDefinition.Fills.Length == 0)
        {
            if (changed.OrderExecutionDefinition.Order.StrategyWorkflowId is not null)
                Ensure(await context.PortfolioAccounting.PostConfirmedExecutionAsync(changed.OrderExecutionDefinition, changed.CommandId, EvidenceTime(changed)).ConfigureAwait(false));
            await ReleaseTradeOrderAsync(changed).ConfigureAwait(false);
            await FundExecutionLifecycle.ReleasedAsync(context.ActorService, changed.OrderExecutionDefinition).ConfigureAwait(false);
            return;
        }

        if (changed.OrderExecutionDefinition.Status == OrderExecutionStatus.PartiallyFilled)
        {
            if (changed.OrderExecutionDefinition.Order.StrategyWorkflowId is not null && changed.OrderExecutionDefinition.CumulativeFilledQuantity > 0)
                Ensure(await context.PortfolioAccounting.PostConfirmedExecutionAsync(changed.OrderExecutionDefinition, changed.CommandId, EvidenceTime(changed)).ConfigureAwait(false));
            await FundExecutionLifecycle.ProgressAsync(context.ActorService, changed.OrderExecutionDefinition,
                changed.Id == Guid.Empty ? changed.CommandId : changed.Id, EvidenceTime(changed)).ConfigureAwait(false);
            return;
        }
        if (changed.OrderExecutionDefinition.Status is not (OrderExecutionStatus.Filled or OrderExecutionStatus.Cancelled) || changed.OrderExecutionDefinition.Fills.Length == 0)
            return;
        // Broker completion is known even if accounting or position settlement must be reconciled.
        if (changed.OrderExecutionDefinition.Status == OrderExecutionStatus.Filled)
            await FundExecutionLifecycle.ProgressAsync(context.ActorService, changed.OrderExecutionDefinition,
                changed.Id == Guid.Empty ? changed.CommandId : changed.Id, changed.OrderExecutionDefinition.CompletedAtUtc ?? changed.ReceivedOn).ConfigureAwait(false);
        // Completion evidence also supports persisted events whose older envelope omitted ReceivedOn.
        var confirmedAt = changed.OrderExecutionDefinition.CompletedAtUtc ?? changed.ReceivedOn;
        if (confirmedAt == default)
            throw new InvalidOperationException("ORDER_EXECUTION.COMPLETION_TIME_MISSING");
        var confirmedAtUtc = confirmedAt.Kind == DateTimeKind.Utc ? confirmedAt : DateTime.SpecifyKind(confirmedAt, DateTimeKind.Utc);
        // Capacity evidence resolves the committed command UUID. Financial
        // journal/operation identities remain derived from the execution.
        Ensure(await context.PortfolioAccounting.PostConfirmedExecutionAsync(changed.OrderExecutionDefinition,
            changed.OrderExecutionDefinition.Order.StrategyWorkflowId is not null || changed.OrderExecutionDefinition.PositionType == TradeOrderPositionType.Closing
                ? changed.CommandId : changed.Id == Guid.Empty ? changed.CommandId : changed.Id, confirmedAtUtc).ConfigureAwait(false));
        foreach (var trade in changed.CreatedTrades)
        {
            await EstablishAsync(trade).ConfigureAwait(false);
            await FundExecutionLifecycle.OpenedAsync(context.ActorService, changed.OrderExecutionDefinition.Order, trade).ConfigureAwait(false);
        }

        foreach (var closedPosition in changed.ClosedPositions)
        {
            await CloseAsync(closedPosition).ConfigureAwait(false);
            await FundExecutionLifecycle.ClosedAsync(context.ActorService, changed.OrderExecutionDefinition.Order,
                closedPosition, changed.OrderExecutionDefinition.Status).ConfigureAwait(false);
        }

        var complete = new CompleteTradeOrderCommand
        {
            CommandId = TradeHandoffIdentity.Create("complete-order", changed.OrderExecutionDefinition.TradeOrderId.Format(), changed.OrderExecutionDefinition.ExecutionAttemptId.ToString("N")),
            Subject = new ActorSubject(ActorType.Command, TradeOrderCommandActor.ActorName, CompleteTradeOrderCommand.Verb, changed.OrderExecutionDefinition.TradeOrderId.Format()),
            EntityId = changed.OrderExecutionDefinition.TradeOrderId
        };
        Ensure(await context.ActorService.SendAsync<CompleteTradeOrderCommand, TradeOrderId>(complete, complete.EntityId).ConfigureAwait(false));
    }

    async ValueTask BeginBrokerExecutionAsync(OrderExecutionChangedEvent changed)
    {
        foreach (var component in changed.OrderExecutionDefinition.Components)
        {
            var brokerOrderId = new BrokerOrderId(changed.EntityId, component.ComponentId);
            var operationId = TradeHandoffIdentity.Create("broker-place-operation", brokerOrderId.Format());
            var create = new CreateBrokerOrderCommand
            {
                CommandId = TradeHandoffIdentity.Create("create-broker-order", brokerOrderId.Format()),
                Subject = new(ActorType.Command, BrokerOrderCommandActor.ActorName, CreateBrokerOrderCommand.Verb, brokerOrderId.Format()),
                EntityId = brokerOrderId,
                Order = changed.OrderExecutionDefinition.Order,
                OperationId = operationId,
                EffectiveAtUtc = changed.ReceivedOn.Kind == DateTimeKind.Utc ? changed.ReceivedOn : DateTime.SpecifyKind(changed.ReceivedOn, DateTimeKind.Utc)
            };
            context.Logger.LogInformation("OrderSubmission BrokerOrderCreateRequested ExecutionId={ExecutionId} BrokerOrderId={BrokerOrderId} OperationId={OperationId} CommandId={CommandId}", changed.EntityId.Format(), brokerOrderId.Format(), operationId, create.CommandId);
            Ensure(await context.ActorService.RequestAsync<CreateBrokerOrderCommand, BrokerOrderId>(create).ConfigureAwait(false));
        }
    }

    async ValueTask ReleaseTradeOrderAsync(OrderExecutionChangedEvent changed)
    {
        var release = new ReleaseTradeOrderExecutionCommand
        {
            CommandId = TradeHandoffIdentity.Create("release-order-execution", changed.OrderExecutionDefinition.TradeOrderId.Format(), changed.OrderExecutionDefinition.ExecutionAttemptId.ToString("N")),
            Subject = new ActorSubject(ActorType.Command, TradeOrderCommandActor.ActorName, ReleaseTradeOrderExecutionCommand.Verb, changed.OrderExecutionDefinition.TradeOrderId.Format()),
            EntityId = changed.OrderExecutionDefinition.TradeOrderId,
            ExecutionAttemptId = changed.OrderExecutionDefinition.ExecutionAttemptId,
            ZeroExposureConfirmed = true,
            EffectiveAtUtc = changed.ReceivedOn.Kind == DateTimeKind.Utc ? changed.ReceivedOn : DateTime.SpecifyKind(changed.ReceivedOn, DateTimeKind.Utc)
        };
        Ensure(await context.ActorService.SendAsync<ReleaseTradeOrderExecutionCommand, TradeOrderId>(release, release.EntityId).ConfigureAwait(false));
    }

    async ValueTask EstablishAsync(EstablishedTradeDefinition trade)
    {
        if (trade.AssetFamily == TradeAssetFamily.Futures)
        {
            var command = new CreateFuturesTradeCommand
            {
                CommandId = TradeHandoffIdentity.Create("futures-trade", trade.Id.Format()),
                Subject = new ActorSubject(ActorType.Command, FuturesTradeCommandActor.ActorName, CreateFuturesTradeCommand.Verb, trade.Id.Format()),
                EntityId = trade.Id,
                Trade = trade
            };
            Ensure(await context.ActorService.SendAsync<CreateFuturesTradeCommand, TradeEntityId>(command, command.EntityId).ConfigureAwait(false));
            return;
        }

        var optionCommand = new CreateOptionTradeCommand
        {
            CommandId = TradeHandoffIdentity.Create("option-trade", trade.Id.Format()),
            Subject = new ActorSubject(ActorType.Command, FuturesOptionTradeCommandActor.ActorName, CreateOptionTradeCommand.Verb, trade.Id.Format()),
            EntityId = trade.Id,
            Trade = trade
        };
        Ensure(await context.ActorService.SendAsync<CreateOptionTradeCommand, TradeEntityId>(optionCommand, optionCommand.EntityId).ConfigureAwait(false));
    }

    async ValueTask CloseAsync(PositionCloseExecution close)
    {
        var tradeId = close.PositionId.Trade;
        if (close.StrategyKind == TradeStrategyKind.FuturesOutright)
        {
            var begin = new BeginCloseFuturesTradeCommand
            {
                CommandId = TradeHandoffIdentity.Create("begin-close-futures-trade", tradeId.Format(), close.ExecutionAttemptId.ToString("N")),
                Subject = new(ActorType.Command, FuturesTradeCommandActor.ActorName, BeginCloseFuturesTradeCommand.Verb, tradeId.Format()),
                EntityId = tradeId
            };
            Ensure(await context.ActorService.SendAsync<BeginCloseFuturesTradeCommand, TradeEntityId>(begin, begin.EntityId).ConfigureAwait(false));
            var closeTrade = new CloseFuturesTradeCommand
            {
                CommandId = TradeHandoffIdentity.Create("close-futures-trade", tradeId.Format(), close.ExecutionAttemptId.ToString("N")),
                Subject = new(ActorType.Command, FuturesTradeCommandActor.ActorName, CloseFuturesTradeCommand.Verb, tradeId.Format()),
                EntityId = tradeId,
                ClosingFills = close.Fills,
                ClosedAtUtc = close.CompletedAtUtc
            };
            Ensure(await context.ActorService.SendAsync<CloseFuturesTradeCommand, TradeEntityId>(closeTrade, closeTrade.EntityId).ConfigureAwait(false));
            var closePosition = new CloseFuturesPositionCommand
            {
                CommandId = TradeHandoffIdentity.Create("close-futures-position", close.PositionId.Format(), close.ExecutionAttemptId.ToString("N")),
                Subject = new(ActorType.Command, FuturesPositionActorNames.Command, CloseFuturesPositionCommand.Verb, close.PositionId.Format()),
                EntityId = close.PositionId,
                ClosingFills = close.Fills,
                EffectiveAtUtc = close.CompletedAtUtc
            };
            Ensure(await context.ActorService.SendAsync<CloseFuturesPositionCommand, StrategyPositionId>(closePosition, closePosition.EntityId).ConfigureAwait(false));
            return;
        }

        var beginOption = new BeginCloseOptionTradeCommand
        {
            CommandId = TradeHandoffIdentity.Create("begin-close-option-trade", tradeId.Format(), close.ExecutionAttemptId.ToString("N")),
            Subject = new(ActorType.Command, FuturesOptionTradeCommandActor.ActorName, BeginCloseOptionTradeCommand.Verb, tradeId.Format()),
            EntityId = tradeId
        };
        Ensure(await context.ActorService.SendAsync<BeginCloseOptionTradeCommand, TradeEntityId>(beginOption, beginOption.EntityId).ConfigureAwait(false));
        var closeOption = new CloseOptionTradeCommand
        {
            CommandId = TradeHandoffIdentity.Create("close-option-trade", tradeId.Format(), close.ExecutionAttemptId.ToString("N")),
            Subject = new(ActorType.Command, FuturesOptionTradeCommandActor.ActorName, CloseOptionTradeCommand.Verb, tradeId.Format()),
            EntityId = tradeId,
            ClosingFills = close.Fills,
            ClosedAtUtc = close.CompletedAtUtc
        };
        Ensure(await context.ActorService.SendAsync<CloseOptionTradeCommand, TradeEntityId>(closeOption, closeOption.EntityId).ConfigureAwait(false));
        if (close.StrategyKind == TradeStrategyKind.IronCondor)
        {
            var closePosition = new CloseIronCondorPositionCommand
            {
                CommandId = TradeHandoffIdentity.Create("close-iron-condor-position", close.PositionId.Format(), close.ExecutionAttemptId.ToString("N")),
                Subject = new(ActorType.Command, PositionActorNames.IronCondorCommand, CloseIronCondorPositionCommand.Verb, close.PositionId.Format()),
                EntityId = close.PositionId,
                ClosingFills = close.Fills,
                EffectiveAtUtc = close.CompletedAtUtc
            };
            Ensure(await context.ActorService.SendAsync<CloseIronCondorPositionCommand, StrategyPositionId>(closePosition, closePosition.EntityId).ConfigureAwait(false));
            return;
        }

        if (close.StrategyKind == TradeStrategyKind.VerticalSpread)
        {
            var closePosition = new CloseVerticalSpreadPositionCommand
            {
                CommandId = TradeHandoffIdentity.Create("close-vertical-spread-position", close.PositionId.Format(), close.ExecutionAttemptId.ToString("N")),
                Subject = new(ActorType.Command, PositionActorNames.VerticalSpreadCommand, CloseVerticalSpreadPositionCommand.Verb, close.PositionId.Format()),
                EntityId = close.PositionId,
                ClosingFills = close.Fills,
                EffectiveAtUtc = close.CompletedAtUtc
            };
            Ensure(await context.ActorService.SendAsync<CloseVerticalSpreadPositionCommand, StrategyPositionId>(closePosition, closePosition.EntityId).ConfigureAwait(false));
            return;
        }

        throw new InvalidOperationException($"ORDER_EXECUTION.CLOSE_STRATEGY_UNSUPPORTED;{close.StrategyKind}");
    }

    static DateTime EvidenceTime(OrderExecutionChangedEvent source)
    {
        var execution = source.OrderExecutionDefinition;
        var value = source.ReceivedOn != default ? source.ReceivedOn : execution.CompletedAtUtc ??
            (execution.Fills.Length > 0 ? execution.Fills.Max(fill => fill.FilledAtUtc) : execution.StartedAtUtc);
        if (value == default) throw new InvalidOperationException("ORDER_EXECUTION.EVIDENCE_TIME_MISSING");
        return value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);
    }

    static void Ensure(ServiceResult<Guid> result)
    {
        if (!result.Success)
            throw new InvalidOperationException($"ORDER_EXECUTION.HANDOFF_FAILED;{result.ErrorCode};{result.ErrorMessage}");
    }

    static IOrderExecutionCommandContext Typed(ICommandActorContext<OrderExecutionCommandActor> actorContext) => actorContext as IOrderExecutionCommandContext ?? throw new ArgumentException("Typed Order Execution context required.", nameof(actorContext));
}
