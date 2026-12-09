using System.Collections.Frozen;
using TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Command.State;
using TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Command.Validation;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Commands;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.Extensions;
using TomasAI.IFM.Shared.Validation;
namespace TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Command.Actor;
/// <summary>Routes concrete Backtesting run commands through validation, event-owned state and source persistence.</summary>
public sealed class SystemAdminBacktestingRunCommandActor(ICommandActorContext<SystemAdminBacktestingRunCommandActor> context)
    : BaseEventSourceCommandActor<SystemAdminBacktestingRunCommandActor>(context, ((SystemAdminBacktestingRunCommandContext)context).Logger)
{
    public const string Actor = "SystemAdminBacktestingRunCommand";
    private readonly SystemAdminBacktestingRunCommandContext _owner = context as SystemAdminBacktestingRunCommandContext ?? throw new ArgumentException("Typed Backtesting control context required.", nameof(context));
    /// <summary>Gets the complete set of routed concrete command types.</summary>
    public static IReadOnlyCollection<Type> SupportedCommandTypes =>CachedSupportedCommandTypes.Value;
    private static readonly IReadOnlyDictionary<string, Func<IActorMessage, ICommand>> _parseMap = new Dictionary<string, Func<IActorMessage, ICommand>>(StringComparer.Ordinal)
    {
        [StartSystemAdminBacktestingRunCommand.Verb] = message => message.AsCommand<StartSystemAdminBacktestingRunCommand>()!,
        [RecordSystemAdminBacktestingRunQuiescenceCommand.Verb] = message => message.AsCommand<RecordSystemAdminBacktestingRunQuiescenceCommand>()!,
        [RecordSystemAdminBacktestingRunResetCommand.Verb] = message => message.AsCommand<RecordSystemAdminBacktestingRunResetCommand>()!,
        [RecordSystemAdminBacktestingRunPreparationCommand.Verb] = message => message.AsCommand<RecordSystemAdminBacktestingRunPreparationCommand>()!,
        [BeginSystemAdminBacktestingReplayCommand.Verb] = message => message.AsCommand<BeginSystemAdminBacktestingReplayCommand>()!,
        [StopSystemAdminBacktestingRunCommand.Verb] = message => message.AsCommand<StopSystemAdminBacktestingRunCommand>()!,
        [RecordSystemAdminBacktestingRunStoppedCommand.Verb] = message => message.AsCommand<RecordSystemAdminBacktestingRunStoppedCommand>()!,
        [CompleteSystemAdminBacktestingRunCommand.Verb] = message => message.AsCommand<CompleteSystemAdminBacktestingRunCommand>()!,
        [FailSystemAdminBacktestingRunCommand.Verb] = message => message.AsCommand<FailSystemAdminBacktestingRunCommand>()!,
    }.ToFrozenDictionary();
    private static readonly IReadOnlyDictionary<Type, Func<ICommand, List<ValidationError>>> _validationMap = new Dictionary<Type, Func<ICommand, List<ValidationError>>>
    {
        [typeof(StartSystemAdminBacktestingRunCommand)] = command => BacktestingRunCommandValidation.Validate((StartSystemAdminBacktestingRunCommand)command, StartSystemAdminBacktestingRunCommand.Verb),
        [typeof(RecordSystemAdminBacktestingRunQuiescenceCommand)] = command => BacktestingRunCommandValidation.Validate((RecordSystemAdminBacktestingRunQuiescenceCommand)command, RecordSystemAdminBacktestingRunQuiescenceCommand.Verb),
        [typeof(RecordSystemAdminBacktestingRunResetCommand)] = command => BacktestingRunCommandValidation.Validate((RecordSystemAdminBacktestingRunResetCommand)command, RecordSystemAdminBacktestingRunResetCommand.Verb),
        [typeof(RecordSystemAdminBacktestingRunPreparationCommand)] = command => BacktestingRunCommandValidation.Validate((RecordSystemAdminBacktestingRunPreparationCommand)command, RecordSystemAdminBacktestingRunPreparationCommand.Verb),
        [typeof(BeginSystemAdminBacktestingReplayCommand)] = command => BacktestingRunCommandValidation.Validate((BeginSystemAdminBacktestingReplayCommand)command, BeginSystemAdminBacktestingReplayCommand.Verb),
        [typeof(StopSystemAdminBacktestingRunCommand)] = command => BacktestingRunCommandValidation.Validate((StopSystemAdminBacktestingRunCommand)command, StopSystemAdminBacktestingRunCommand.Verb),
        [typeof(RecordSystemAdminBacktestingRunStoppedCommand)] = command => BacktestingRunCommandValidation.Validate((RecordSystemAdminBacktestingRunStoppedCommand)command, RecordSystemAdminBacktestingRunStoppedCommand.Verb),
        [typeof(CompleteSystemAdminBacktestingRunCommand)] = command => BacktestingRunCommandValidation.Validate((CompleteSystemAdminBacktestingRunCommand)command, CompleteSystemAdminBacktestingRunCommand.Verb),
        [typeof(FailSystemAdminBacktestingRunCommand)] = command => BacktestingRunCommandValidation.Validate((FailSystemAdminBacktestingRunCommand)command, FailSystemAdminBacktestingRunCommand.Verb),
    }.ToFrozenDictionary();
    private static readonly IReadOnlyDictionary<Type, Func<ICommand, ICommandActorContext<SystemAdminBacktestingRunCommandActor>, BacktestingRunCommandState, ServiceResult<GuidResult>>> _receiveMap = new Dictionary<Type, Func<ICommand, ICommandActorContext<SystemAdminBacktestingRunCommandActor>, BacktestingRunCommandState, ServiceResult<GuidResult>>>
    {
        [typeof(StartSystemAdminBacktestingRunCommand)] = (command, owner, state) => ((StartSystemAdminBacktestingRunCommand)command).Execute(owner, state),
        [typeof(RecordSystemAdminBacktestingRunQuiescenceCommand)] = (command, owner, state) => ((RecordSystemAdminBacktestingRunQuiescenceCommand)command).Execute(owner, state),
        [typeof(RecordSystemAdminBacktestingRunResetCommand)] = (command, owner, state) => ((RecordSystemAdminBacktestingRunResetCommand)command).Execute(owner, state),
        [typeof(RecordSystemAdminBacktestingRunPreparationCommand)] = (command, owner, state) => ((RecordSystemAdminBacktestingRunPreparationCommand)command).Execute(owner, state),
        [typeof(BeginSystemAdminBacktestingReplayCommand)] = (command, owner, state) => ((BeginSystemAdminBacktestingReplayCommand)command).Execute(owner, state),
        [typeof(StopSystemAdminBacktestingRunCommand)] = (command, owner, state) => ((StopSystemAdminBacktestingRunCommand)command).Execute(owner, state),
        [typeof(RecordSystemAdminBacktestingRunStoppedCommand)] = (command, owner, state) => ((RecordSystemAdminBacktestingRunStoppedCommand)command).Execute(owner, state),
        [typeof(CompleteSystemAdminBacktestingRunCommand)] = (command, owner, state) => ((CompleteSystemAdminBacktestingRunCommand)command).Execute(owner, state),
        [typeof(FailSystemAdminBacktestingRunCommand)] = (command, owner, state) => ((FailSystemAdminBacktestingRunCommand)command).Execute(owner, state),
    }.ToFrozenDictionary();
    /// <inheritdoc />
    protected override ValueTask OnStartup(ICommandActorContext<SystemAdminBacktestingRunCommandActor> context) => _owner.EventProjector.StartAsync(context);
    /// <inheritdoc />
    protected override ValueTask OnShutdown(ICommandActorContext<SystemAdminBacktestingRunCommandActor> context) => _owner.EventProjector.StopAsync();
    /// <inheritdoc />
    protected override ICommand ParseMessage(ICommandActorContext<SystemAdminBacktestingRunCommandActor> context, IActorMessage message) => ParseMappedCommand(context, message, _parseMap);
    /// <inheritdoc />
    protected override ValueTask OnValidateAsync(ICommandActorContext<SystemAdminBacktestingRunCommandActor> context, ActorThreadId threadId, ICommand command)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(threadId);
        ArgumentNullException.ThrowIfNull(command);
        ValidateMappedCommand(command, _validationMap);
        return ValueTask.CompletedTask;
    }
    /// <inheritdoc />
    protected override async ValueTask<IActorState> OnLoadStateAsync(ICommandActorContext<SystemAdminBacktestingRunCommandActor> context, ActorThreadId threadId, ICommand command) => await _owner.Repository.LoadStateAsync(command).ConfigureAwait(false);
    /// <inheritdoc />
    protected override async ValueTask<IActorState> OnLoadStateAsync(ICommandActorContext<SystemAdminBacktestingRunCommandActor> context, ActorThreadId threadId, ICommand command, CancellationToken cancellationToken) => await _owner.Repository.LoadStateAsync(command, cancellationToken).ConfigureAwait(false);
    /// <inheritdoc />
    protected override ValueTask OnSaveStateAsync(ICommandActorContext<SystemAdminBacktestingRunCommandActor> context, ActorThreadId threadId, IActorState state, ICommand command) => _owner.Repository.SaveStateAsync(context, (BacktestingRunCommandState)state, command);
    /// <inheritdoc />
    protected override ValueTask OnSaveStateAsync(ICommandActorContext<SystemAdminBacktestingRunCommandActor> context, ActorThreadId threadId, IActorState state, ICommand command, CancellationToken cancellationToken) => _owner.Repository.SaveStateAsync(context, (BacktestingRunCommandState)state, command, cancellationToken);
    /// <inheritdoc />
    protected override ValueTask<ServiceResult<GuidResult>> ReceiveAsync(ICommandActorContext<SystemAdminBacktestingRunCommandActor> context, IActorState state, ICommand command)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(command);
        return ValueTask.FromResult(ResolveMappedCommandHandler(command, _receiveMap)(command, context, (BacktestingRunCommandState)state));
    }
    /// <inheritdoc />
    protected override ValueTask<ServiceResult<GuidResult>> OnExceptionAsync(ICommandActorContext<SystemAdminBacktestingRunCommandActor> context, ActorThreadId threadId, ICommand command, Exception ex) 
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(ex);
        return ValueTask.FromResult<ServiceResult<GuidResult>>(new ServiceFailed<GuidResult>(command.ErrorCode, $"BACKTEST.RUN.EXCEPTION;{ex.GetType().Name};{ex.Message}"));
    }
private static readonly System.Lazy<IReadOnlyCollection<Type>> CachedSupportedCommandTypes = new(() => System.Array.AsReadOnly(_receiveMap.Keys.ToArray()), System.Threading.LazyThreadSafetyMode.ExecutionAndPublication);
}
