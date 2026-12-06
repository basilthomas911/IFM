using System.Collections.Frozen;
using TomasAI.IFM.Application.CommandPipeline;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.Validation;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History.Actor;

/// <summary>Stable cross-session history owner; startup initializes infrastructure only.</summary>
public sealed class EsDailyStrategyHistoryCommandActor(ICommandActorContext<EsDailyStrategyHistoryCommandActor> context)
    : BaseEventSourceCommandActor<EsDailyStrategyHistoryCommandActor>(context, Typed(context).Logger)
{
    public const string ActorName = AcceptEsDailyHistorySessionCommand.Actor;
    readonly IEsDailyStrategyHistoryCommandContext services = Typed(context);
    static readonly IReadOnlyDictionary<string, Func<IActorMessage, ICommand>> _parseMap = new Dictionary<string, Func<IActorMessage, ICommand>>(StringComparer.Ordinal)
    { [AcceptEsDailyHistorySessionCommand.Verb] = static message => message.AsCommand<AcceptEsDailyHistorySessionCommand>()!,
      [CalculateEsDailyGuardCommand.Verb] = static message => message.AsCommand<CalculateEsDailyGuardCommand>()! }.ToFrozenDictionary(StringComparer.Ordinal);
    static readonly IReadOnlyDictionary<Type, Func<ICommand, List<ValidationError>>> _validationMap = new Dictionary<Type, Func<ICommand, List<ValidationError>>>
    { [typeof(AcceptEsDailyHistorySessionCommand)] = static command => new List<ValidationError>().ValidateCommandId(command.CommandId, command.CommandName),
      [typeof(CalculateEsDailyGuardCommand)] = static command => new List<ValidationError>().ValidateCommandId(command.CommandId, command.CommandName) }.ToFrozenDictionary();
    static readonly IReadOnlyDictionary<Type, Func<ICommand, EsDailyHistoryCommandState, ServiceResult<GuidResult>>> _receiveMap = new Dictionary<Type, Func<ICommand, EsDailyHistoryCommandState, ServiceResult<GuidResult>>>
    { [typeof(AcceptEsDailyHistorySessionCommand)] = static (command, state) => ((AcceptEsDailyHistorySessionCommand)command).Execute(state),
      [typeof(CalculateEsDailyGuardCommand)] = static (command, state) => ((CalculateEsDailyGuardCommand)command).Execute(state) }.ToFrozenDictionary();
    protected override ValueTask OnStartup(ICommandActorContext<EsDailyStrategyHistoryCommandActor> context) => services.EventProjector.StartAsync(context);
    protected override ValueTask OnShutdown(ICommandActorContext<EsDailyStrategyHistoryCommandActor> context) => services.EventProjector.StopAsync();
    protected override ICommand ParseMessage(ICommandActorContext<EsDailyStrategyHistoryCommandActor> context, IActorMessage message) => ParseMappedCommand(context, message, _parseMap);
    protected override ValueTask OnValidateAsync(ICommandActorContext<EsDailyStrategyHistoryCommandActor> context, ActorThreadId threadId, ICommand command)
        => OnValidateAsync(context, threadId, command, default);
    protected override async ValueTask OnValidateAsync(ICommandActorContext<EsDailyStrategyHistoryCommandActor> context, ActorThreadId threadId, ICommand command, CancellationToken token)
    {
        ValidateMappedCommand(command, _validationMap);
        if (command is AcceptEsDailyHistorySessionCommand accept && !await services.ReceiptVerifier.VerifyAsync(accept, token).ConfigureAwait(false))
            throw new InvalidOperationException("ES_DAILY.HISTORY_SOURCE_RECEIPT_MISMATCH");
    }
    protected override ValueTask<bool> ShouldProcessDuplicateAsync(ICommandActorContext<EsDailyStrategyHistoryCommandActor> context, ICommand command, CancellationToken token)
        => ValueTask.FromResult(true);
    protected override async ValueTask<IActorState> OnLoadStateAsync(ICommandActorContext<EsDailyStrategyHistoryCommandActor> context, ActorThreadId threadId, ICommand command)
        => await services.StateRepository.LoadStateAsync(command).ConfigureAwait(false);
    protected override async ValueTask<IActorState> OnLoadStateAsync(ICommandActorContext<EsDailyStrategyHistoryCommandActor> context, ActorThreadId threadId, ICommand command, CancellationToken token)
        => await services.StateRepository.LoadStateAsync(command, token).ConfigureAwait(false);
    protected override ValueTask OnSaveStateAsync(ICommandActorContext<EsDailyStrategyHistoryCommandActor> context, ActorThreadId threadId, IActorState state, ICommand command)
        => services.StateRepository.SaveStateAsync(context, (EsDailyHistoryCommandState)state, command);
    protected override ValueTask OnSaveStateAsync(ICommandActorContext<EsDailyStrategyHistoryCommandActor> context, ActorThreadId threadId, IActorState state, ICommand command, CancellationToken token)
        => services.StateRepository.SaveStateAsync(context, (EsDailyHistoryCommandState)state, command, token);
    protected override ValueTask<ServiceResult<GuidResult>> ReceiveAsync(ICommandActorContext<EsDailyStrategyHistoryCommandActor> context, IActorState state, ICommand command)
        => ValueTask.FromResult(ResolveMappedCommandHandler(command, _receiveMap)(command, (EsDailyHistoryCommandState)state));
    protected override ValueTask<ServiceResult<GuidResult>> OnExceptionAsync(ICommandActorContext<EsDailyStrategyHistoryCommandActor> context, ActorThreadId threadId, ICommand command, Exception error)
        => ValueTask.FromResult<ServiceResult<GuidResult>>(new ServiceFailed<GuidResult>(command.ErrorCode, error.Message));
    static IEsDailyStrategyHistoryCommandContext Typed(ICommandActorContext<EsDailyStrategyHistoryCommandActor> context)
        => context as IEsDailyStrategyHistoryCommandContext ?? throw new ArgumentException("Typed ES Daily history context required.", nameof(context));
}
