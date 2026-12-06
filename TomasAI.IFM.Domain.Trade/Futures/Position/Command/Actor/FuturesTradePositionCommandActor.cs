using TomasAI.IFM.Domain.Trade.Futures.Command.Validation;
using System.Collections.Frozen;
using TomasAI.IFM.Domain.Trade.Futures.Position.Command.State;
using TomasAI.IFM.Domain.Trade.Shared.Futures.Position;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Trade.Position;
using TomasAI.IFM.Application.CommandPipeline;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.Validation;

namespace TomasAI.IFM.Domain.Trade.Futures.Position.Command.Actor;
public sealed class FuturesTradePositionCommandActor(ICommandActorContext<FuturesTradePositionCommandActor> context, InMemoryEventSourceActorOptions? options = null) : BaseInMemoryEventSourceCommandActor<FuturesTradePositionCommandActor, FuturesPositionCommandState>(context, Typed(context).Logger, options)
{
    public const string ActorName = FuturesPositionActorNames.Command;
    readonly IFuturesPositionCommandContext services = Typed(context);
    static readonly IReadOnlyDictionary<string, Func<IActorMessage, ICommand>> _parseMap = new Dictionary<string, Func<IActorMessage, ICommand>>(StringComparer.Ordinal)
    {
        [OpenFuturesPositionCommand.Verb] = message => message.AsCommand<OpenFuturesPositionCommand>()!,
        [AdvanceEsDailyPositionMonitoringCommand.Verb] = message => message.AsCommand<AdvanceEsDailyPositionMonitoringCommand>()!,
        [UpdateFuturesPositionMarketPriceCommand.Verb] = message => message.AsCommand<UpdateFuturesPositionMarketPriceCommand>()!,
        [ChangeTradeLegDataCommand.Verb] = message => message.AsCommand<ChangeTradeLegDataCommand>()!,
        [EndOfDayFuturesPositionCommand.Verb] = message => message.AsCommand<EndOfDayFuturesPositionCommand>()!,
        [CloseFuturesPositionCommand.Verb] = message => message.AsCommand<CloseFuturesPositionCommand>()!,
        [CorrectFuturesPositionBasisCommand.Verb] = message => message.AsCommand<CorrectFuturesPositionBasisCommand>()!,
        [SnapshotFuturesPositionCommand.Verb] = message => message.AsCommand<SnapshotFuturesPositionCommand>()!
    }.ToFrozenDictionary(StringComparer.Ordinal);
    static readonly IReadOnlyDictionary<Type, Func<ICommand, List<ValidationError>>> _validationMap = new Dictionary<Type, Func<ICommand, List<ValidationError>>>
    {
        [typeof(AdvanceEsDailyPositionMonitoringCommand)] = static command =>
        {
            var typed = (AdvanceEsDailyPositionMonitoringCommand)command;
            var errors = new List<ValidationError>().ValidateCommandId(typed.CommandId, typed.CommandName)
                .ValidateStrategyPositionId(typed.EntityId, typed.CommandName);
            if (typed.Subject.EntityId != typed.EntityId.Format() || typed.SourceEventLogId <= 0 || typed.SourceStreamVersion <= 0 || typed.SourceEventId == Guid.Empty)
                errors.Add(new("Exact committed ES/Daily source journal receipt required."));
            return errors;
        },
        [typeof(OpenFuturesPositionCommand)] = static command =>
        {
            var typed = (OpenFuturesPositionCommand)command;
            return new List<ValidationError>().ValidateCommandId(typed.CommandId, typed.CommandName).ValidateStrategyPositionId(typed.EntityId, typed.CommandName).ValidatePositionCommand(typed, TradeAssetFamily.Futures, TradeStrategyKind.FuturesOutright);
        },
        [typeof(UpdateFuturesPositionMarketPriceCommand)] = static command =>
        {
            var typed = (UpdateFuturesPositionMarketPriceCommand)command;
            return new List<ValidationError>().ValidateCommandId(typed.CommandId, typed.CommandName).ValidateStrategyPositionId(typed.EntityId, typed.CommandName).ValidatePositionCommand(typed, TradeAssetFamily.Futures, TradeStrategyKind.FuturesOutright);
        },
        [typeof(ChangeTradeLegDataCommand)] = static command =>
        {
            var typed = (ChangeTradeLegDataCommand)command;
            return new List<ValidationError>().ValidateCommandId(typed.CommandId, typed.CommandName).ValidateStrategyPositionId(typed.EntityId, typed.CommandName).ValidatePositionCommand(typed, TradeAssetFamily.Futures, TradeStrategyKind.FuturesOutright);
        },
        [typeof(EndOfDayFuturesPositionCommand)] = static command =>
        {
            var typed = (EndOfDayFuturesPositionCommand)command;
            return new List<ValidationError>().ValidateCommandId(typed.CommandId, typed.CommandName).ValidateStrategyPositionId(typed.EntityId, typed.CommandName).ValidatePositionCommand(typed, TradeAssetFamily.Futures, TradeStrategyKind.FuturesOutright);
        },
        [typeof(CloseFuturesPositionCommand)] = static command =>
        {
            var typed = (CloseFuturesPositionCommand)command;
            return new List<ValidationError>().ValidateCommandId(typed.CommandId, typed.CommandName).ValidateStrategyPositionId(typed.EntityId, typed.CommandName).ValidatePositionCommand(typed, TradeAssetFamily.Futures, TradeStrategyKind.FuturesOutright);
        },
        [typeof(CorrectFuturesPositionBasisCommand)] = static command =>
        {
            var typed = (CorrectFuturesPositionBasisCommand)command;
            return new List<ValidationError>().ValidateCommandId(typed.CommandId, typed.CommandName).ValidateStrategyPositionId(typed.EntityId, typed.CommandName).ValidatePositionCommand(typed, TradeAssetFamily.Futures, TradeStrategyKind.FuturesOutright);
        },
        [typeof(SnapshotFuturesPositionCommand)] = static command =>
        {
            var typed = (SnapshotFuturesPositionCommand)command;
            return new List<ValidationError>().ValidateCommandId(typed.CommandId, typed.CommandName).ValidateStrategyPositionId(typed.EntityId, typed.CommandName).ValidatePositionCommand(typed, TradeAssetFamily.Futures, TradeStrategyKind.FuturesOutright);
        },
    }.ToFrozenDictionary();
    static readonly IReadOnlyDictionary<Type, Func<ICommand, FuturesPositionCommandState, IFuturesPositionCommandContext, CancellationToken, ValueTask<ServiceResult<GuidResult>>>> _receiveMap = new Dictionary<Type, Func<ICommand, FuturesPositionCommandState, IFuturesPositionCommandContext, CancellationToken, ValueTask<ServiceResult<GuidResult>>>>
    {
        [typeof(AdvanceEsDailyPositionMonitoringCommand)] = static (command, state, services, token) => new(((AdvanceEsDailyPositionMonitoringCommand)command).ExecuteAsync(state, services.DbEventSource, services.Container.Resolve<Strategy.Workflow.IntrinsicTime.EsDaily.EsDailySourceReadStore>(), token)),
        [typeof(OpenFuturesPositionCommand)] = static (command, state, _, _) => ValueTask.FromResult(((OpenFuturesPositionCommand)command).Execute(state)),
        [typeof(UpdateFuturesPositionMarketPriceCommand)] = static (command, state, _, _) => ValueTask.FromResult(((UpdateFuturesPositionMarketPriceCommand)command).Execute(state)),
        [typeof(ChangeTradeLegDataCommand)] = static (command, state, _, _) => ValueTask.FromResult(((ChangeTradeLegDataCommand)command).Execute(state)),
        [typeof(EndOfDayFuturesPositionCommand)] = static (command, state, _, _) => ValueTask.FromResult(((EndOfDayFuturesPositionCommand)command).Execute(state)),
        [typeof(CloseFuturesPositionCommand)] = static (command, state, _, _) => ValueTask.FromResult(((CloseFuturesPositionCommand)command).Execute(state)),
        [typeof(CorrectFuturesPositionBasisCommand)] = static (command, state, _, _) => ValueTask.FromResult(((CorrectFuturesPositionBasisCommand)command).Execute(state)),
        [typeof(SnapshotFuturesPositionCommand)] = static (command, state, _, _) => ValueTask.FromResult(((SnapshotFuturesPositionCommand)command).Execute(state))
    }.ToFrozenDictionary();
    protected override bool IsCommittedDuplicateException(ICommand command, Exception exception)
        => PersistsCommandAuditAtomically(command)
            && exception is TomasAI.IFM.Application.Storage.EventSourceDb.CommandAudit.CommandAuditDuplicateException
                { HasCommittedEvents: true } duplicate && duplicate.CommandId == command.CommandId;

    protected override bool PersistsCommandAuditAtomically(ICommand command)
        => string.Equals(services.DbFactory.TradeDb.ProviderName, "System.Data.Postgres", StringComparison.Ordinal);
    protected override bool IsResidentCommand(ICommand command) => command is UpdateFuturesPositionMarketPriceCommand or ChangeTradeLegDataCommand;
    protected override bool IsResidentMessage(ActorSubject subject) => subject.Verb is UpdateFuturesPositionMarketPriceCommand.Verb or ChangeTradeLegDataCommand.Verb;
    protected override ValueTask OnInMemoryStartupAsync(ICommandActorContext<FuturesTradePositionCommandActor> context) => services.EventProjector.StartAsync(context);
    protected override ValueTask OnInMemoryShutdownAsync(ICommandActorContext<FuturesTradePositionCommandActor> context) => services.EventProjector.StopAsync();
    protected override ICommand ParseMessage(ICommandActorContext<FuturesTradePositionCommandActor> context, IActorMessage message) => ParseMappedCommand(context, message, _parseMap);
    protected override async ValueTask<ICommand> ResolveCommandAsync(ICommandActorContext<FuturesTradePositionCommandActor> context,
        ICommand command, CancellationToken cancellationToken)
    {
        if (command is not OpenFuturesPositionCommand open) return command;
        if (open.Trade.DailyFuturesEntry?.EsDaily is null)
        {
            if (open.InitialEsDailyMonitoring is not null) throw new InvalidOperationException("ES_DAILY.UNEXPECTED_MONITOR_HANDOFF");
            return command;
        }
        var monitor = await context.Container.Resolve<Strategy.Workflow.IntrinsicTime.EsDaily.EsDailyOpeningMonitorHandoff>()
            .PrepareAsync(open.Trade, cancellationToken).ConfigureAwait(false);
        return MessageOrigins.Copy(open, open with { InitialEsDailyMonitoring = monitor });
    }
    protected override ValueTask OnValidateAsync(ICommandActorContext<FuturesTradePositionCommandActor> context, ActorThreadId threadId, ICommand command)
    {
        ValidateMappedCommand(command, _validationMap);
        return ValueTask.CompletedTask;
    }

    protected override ValueTask<ServiceResult<GuidResult>> ReceiveAsync(ICommandActorContext<FuturesTradePositionCommandActor> context, IActorState state, ICommand command)
        => ReceiveAsync(context, state, command, default);
    protected override ValueTask<ServiceResult<GuidResult>> ReceiveAsync(ICommandActorContext<FuturesTradePositionCommandActor> context, IActorState state, ICommand command, CancellationToken token)
        => ResolveMappedCommandHandler(command, _receiveMap)(command, (FuturesPositionCommandState)state, services, token);
    protected override ValueTask<FuturesPositionCommandState> LoadStateFromStoreAsync(ICommandActorContext<FuturesTradePositionCommandActor> context, ActorThreadId threadId, ICommand command, CancellationToken cancellationToken) => services.StateRepository.LoadStateAsync(command, cancellationToken);
    protected override ValueTask SaveStateToStoreAsync(ICommandActorContext<FuturesTradePositionCommandActor> context, ActorThreadId threadId, FuturesPositionCommandState state, ICommand command, CancellationToken cancellationToken) => services.StateRepository.SaveStateAsync(context, state, command, cancellationToken);
    protected override ValueTask PersistResidentEventsAsync(ICommandActorContext<FuturesTradePositionCommandActor> context, ICommand command, DomainEventCollection events, long expectedStreamVersion, CancellationToken cancellationToken) => services.StateRepository.SaveResidentEventsAsync(context, events, command, expectedStreamVersion, cancellationToken);
    protected override ValueTask<ServiceResult<GuidResult>> HandleCommandExceptionAsync(ICommandActorContext<FuturesTradePositionCommandActor> context, ActorThreadId threadId, ICommand command, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(exception);
        return ValueTask.FromResult<ServiceResult<GuidResult>>(new ServiceFailed<GuidResult>(command.ErrorCode, exception.Message));
    }

    static IFuturesPositionCommandContext Typed(ICommandActorContext<FuturesTradePositionCommandActor> context) => context as IFuturesPositionCommandContext ?? throw new ArgumentException("Typed Futures position context required.", nameof(context));
}
