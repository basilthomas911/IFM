using System.Collections.Frozen;
using TomasAI.IFM.Application.CommandPipeline;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.Validation;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session.Actor;

/// <summary>Serializes complete source frames and all three ES policies under one capacity owner.</summary>
public sealed class EsDailyStrategySessionCommandActor(ICommandActorContext<EsDailyStrategySessionCommandActor> context)
    : BaseEventSourceCommandActor<EsDailyStrategySessionCommandActor>(context, Typed(context).Logger)
{
    public const string ActorName = ActivateEsDailySessionCommand.Actor;
    readonly IEsDailyStrategySessionCommandContext services = Typed(context);
    static readonly IReadOnlyDictionary<string, Func<IActorMessage, ICommand>> _parseMap = new Dictionary<string, Func<IActorMessage, ICommand>>(StringComparer.Ordinal)
    {
        [ActivateEsDailySessionCommand.Verb] = static message => message.AsCommand<ActivateEsDailySessionCommand>()!,
        [ImportEsDailyArchiveSessionCommand.Verb] = static message => message.AsCommand<ImportEsDailyArchiveSessionCommand>()!,
        [SettleEsDailyCapacityCommand.Verb] = static message => message.AsCommand<SettleEsDailyCapacityCommand>()!,
        [ObserveEsDailyFramesCommand.Verb] = static message => message.AsCommand<ObserveEsDailyFramesCommand>()!
    }.ToFrozenDictionary(StringComparer.Ordinal);
    static readonly IReadOnlyDictionary<Type, Func<ICommand, List<ValidationError>>> _validationMap = new Dictionary<Type, Func<ICommand, List<ValidationError>>>
    {
        [typeof(ActivateEsDailySessionCommand)] = static command => new List<ValidationError>().ValidateCommandId(command.CommandId, command.CommandName),
        [typeof(ImportEsDailyArchiveSessionCommand)] = static command => new List<ValidationError>().ValidateCommandId(command.CommandId, command.CommandName),
        [typeof(SettleEsDailyCapacityCommand)] = static command => new List<ValidationError>().ValidateCommandId(command.CommandId, command.CommandName),
        [typeof(ObserveEsDailyFramesCommand)] = static command => new List<ValidationError>().ValidateCommandId(command.CommandId, command.CommandName)
    }.ToFrozenDictionary();
    static readonly IReadOnlyDictionary<Type, Func<ICommand, EsDailySessionCommandState, IEsDailyStrategySessionCommandContext, ServiceResult<GuidResult>>> _receiveMap =
        new Dictionary<Type, Func<ICommand, EsDailySessionCommandState, IEsDailyStrategySessionCommandContext, ServiceResult<GuidResult>>>
    {
        [typeof(ActivateEsDailySessionCommand)] = static (command, state, _) => ((ActivateEsDailySessionCommand)command).Execute(state),
        [typeof(SettleEsDailyCapacityCommand)] = static (command, state, _) => ((SettleEsDailyCapacityCommand)command).Execute(state),
        [typeof(ObserveEsDailyFramesCommand)] = static (command, state, services) => ((ObserveEsDailyFramesCommand)command).Execute(state, services.Detector, services.SourceFacts)
    }.ToFrozenDictionary();
    protected override ValueTask OnStartup(ICommandActorContext<EsDailyStrategySessionCommandActor> context) => services.EventProjector.StartAsync(context);
    protected override ValueTask OnShutdown(ICommandActorContext<EsDailyStrategySessionCommandActor> context) => services.EventProjector.StopAsync();
    protected override ICommand ParseMessage(ICommandActorContext<EsDailyStrategySessionCommandActor> context, IActorMessage message) => ParseMappedCommand(context, message, _parseMap);
    protected override ValueTask OnValidateAsync(ICommandActorContext<EsDailyStrategySessionCommandActor> context, ActorThreadId threadId, ICommand command)
        => OnValidateAsync(context, threadId, command, default);
    protected override async ValueTask OnValidateAsync(ICommandActorContext<EsDailyStrategySessionCommandActor> context, ActorThreadId threadId, ICommand command, CancellationToken token)
    {
        ValidateMappedCommand(command, _validationMap);
        var rejection = command switch
        {
            ImportEsDailyArchiveSessionCommand => null,
            ActivateEsDailySessionCommand activate => await services.Admission.ActivationRejectionAsync(activate, token).ConfigureAwait(false),
            ObserveEsDailyFramesCommand observe => await services.Admission.SourceRejectionAsync(observe, token).ConfigureAwait(false),
            SettleEsDailyCapacityCommand settle => await context.Container.Resolve<EsDailyCapacitySettlementService>().VerifyAsync(settle, token).ConfigureAwait(false)
                ? null : "ES_DAILY.CAPACITY_SOURCE_RECEIPT_NOT_SETTLED",
            _ => "ES_DAILY.COMMAND_UNKNOWN"
        };
        if (rejection is not null) throw new InvalidOperationException(rejection);
    }
    protected override ValueTask<bool> ShouldProcessDuplicateAsync(ICommandActorContext<EsDailyStrategySessionCommandActor> context, ICommand command, CancellationToken token)
        => ValueTask.FromResult(true);
    protected override async ValueTask<IActorState> OnLoadStateAsync(ICommandActorContext<EsDailyStrategySessionCommandActor> context, ActorThreadId threadId, ICommand command)
        => await services.StateRepository.LoadStateAsync(command).ConfigureAwait(false);
    protected override async ValueTask<IActorState> OnLoadStateAsync(ICommandActorContext<EsDailyStrategySessionCommandActor> context, ActorThreadId threadId, ICommand command, CancellationToken token)
        => await services.StateRepository.LoadStateAsync(command, token).ConfigureAwait(false);
    protected override ValueTask OnSaveStateAsync(ICommandActorContext<EsDailyStrategySessionCommandActor> context, ActorThreadId threadId, IActorState state, ICommand command)
        => services.StateRepository.SaveStateAsync(context, (EsDailySessionCommandState)state, command);
    protected override ValueTask OnSaveStateAsync(ICommandActorContext<EsDailyStrategySessionCommandActor> context, ActorThreadId threadId, IActorState state, ICommand command, CancellationToken token)
        => services.StateRepository.SaveStateAsync(context, (EsDailySessionCommandState)state, command, token);
    protected override ValueTask<ServiceResult<GuidResult>> ReceiveAsync(ICommandActorContext<EsDailyStrategySessionCommandActor> context, IActorState state, ICommand command)
        => ReceiveAsync(context, state, command, CancellationToken.None);
    protected override async ValueTask<ServiceResult<GuidResult>> ReceiveAsync(ICommandActorContext<EsDailyStrategySessionCommandActor> context, IActorState state, ICommand command, CancellationToken token)
    {
        if (command is ImportEsDailyArchiveSessionCommand import)
        {
            var current = (EsDailySessionCommandState)state;
            if (EsDailySessionCommands.ImportedDuplicate(import, current)) return new ServiceOk<GuidResult>(new(import.CommandId));
            var computed = await context.Container.Resolve<IEsDailyArchiveImportReader>().ReadAsync(import, token).ConfigureAwait(false);
            return EsDailySessionCommands.ImportArchive(import, current, computed);
        }
        if (command is ObserveEsDailyFramesCommand { NativeCursor: { } cursor } observed
            && ((EsDailySessionCommandState)state).Definition?.NativeCursor is { } head && cursor.Epoch == head.Epoch
            && cursor.LastOrdinal <= head.LastOrdinal && await services.Admission.SourceAlreadyCommittedAsync(observed, token).ConfigureAwait(false))
            return new ServiceOk<GuidResult>(new(command.CommandId));
        return ResolveMappedCommandHandler(command, _receiveMap)(command, (EsDailySessionCommandState)state, services);
    }
    protected override ValueTask<ServiceResult<GuidResult>> OnExceptionAsync(ICommandActorContext<EsDailyStrategySessionCommandActor> context, ActorThreadId threadId, ICommand command, Exception error)
        => ValueTask.FromResult<ServiceResult<GuidResult>>(new ServiceFailed<GuidResult>(command.ErrorCode, error.Message));
    static IEsDailyStrategySessionCommandContext Typed(ICommandActorContext<EsDailyStrategySessionCommandActor> context)
        => context as IEsDailyStrategySessionCommandContext ?? throw new ArgumentException("Typed ES Daily session context required.", nameof(context));
}
