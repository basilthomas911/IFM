using System.Collections.Frozen;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.CommandPipeline;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Command;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.Validation;

namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Grant.Command.Actor;

/// <summary>Portfolio-owned grant commands retain the ordinary durable financial actor pipeline.</summary>
public sealed class EsDailyStandingGrantCommandActor(ICommandActorContext<EsDailyStandingGrantCommandActor> context,
    EsDailyStandingGrantCommandServices services, ILogger<EsDailyStandingGrantCommandActor> logger)
    : BaseEventSourceCommandActor<EsDailyStandingGrantCommandActor>(context, logger)
{
    public const string ActorName = IssueEsDailyStandingGrantCommand.Actor;
    static readonly IReadOnlyDictionary<string, Func<IActorMessage, ICommand>> _parseMap =
        new Dictionary<string, Func<IActorMessage, ICommand>>(StringComparer.Ordinal)
        { [IssueEsDailyStandingGrantCommand.Verb] = static message => message.AsCommand<IssueEsDailyStandingGrantCommand>()!,
          [RetireEsDailyStandingGrantCommand.Verb] = static message => message.AsCommand<RetireEsDailyStandingGrantCommand>()! }.ToFrozenDictionary(StringComparer.Ordinal);
    static readonly IReadOnlyDictionary<Type, Func<ICommand, List<ValidationError>>> _validationMap =
        new Dictionary<Type, Func<ICommand, List<ValidationError>>>
        {
            [typeof(IssueEsDailyStandingGrantCommand)] = static command => new List<ValidationError>()
                .ValidateCommandId(command.CommandId, command.CommandName)
                .ValidateFinancialEntityId(((IssueEsDailyStandingGrantCommand)command).EntityId, command.CommandName)
                .ValidateFinancialRequest<IssueEsDailyStandingGrantCommand, EsDailyStandingGrantRequest, List<ValidationError>>(
                    (IssueEsDailyStandingGrantCommand)command, ActorType.Command, ActorName, IssueEsDailyStandingGrantCommand.Verb),
            [typeof(RetireEsDailyStandingGrantCommand)] = static command => new List<ValidationError>()
                .ValidateCommandId(command.CommandId, command.CommandName)
                .ValidateFinancialEntityId(((RetireEsDailyStandingGrantCommand)command).EntityId, command.CommandName)
                .ValidateFinancialRequest<RetireEsDailyStandingGrantCommand, EsDailyStandingGrantRetirementRequest, List<ValidationError>>(
                    (RetireEsDailyStandingGrantCommand)command, ActorType.Command, ActorName, RetireEsDailyStandingGrantCommand.Verb)
        }.ToFrozenDictionary();
    static readonly IReadOnlyDictionary<Type, Func<ICommand, EsDailyStandingGrantCommandServices, CancellationToken, ValueTask<ServiceResult<GuidResult>>>> _receiveMap =
        new Dictionary<Type, Func<ICommand, EsDailyStandingGrantCommandServices, CancellationToken, ValueTask<ServiceResult<GuidResult>>>>
        { [typeof(IssueEsDailyStandingGrantCommand)] = static (command, owner, token) => ((IssueEsDailyStandingGrantCommand)command).ExecuteAsync(owner, token),
          [typeof(RetireEsDailyStandingGrantCommand)] = static (command, owner, token) => ((RetireEsDailyStandingGrantCommand)command).ExecuteAsync(owner, token) }.ToFrozenDictionary();

    protected override ICommand ParseMessage(ICommandActorContext<EsDailyStandingGrantCommandActor> context, IActorMessage message)
        => ParseMappedCommand(context, message, _parseMap);
    protected override ValueTask OnValidateAsync(ICommandActorContext<EsDailyStandingGrantCommandActor> context, ActorThreadId threadId, ICommand command)
    { ValidateMappedCommand(command, _validationMap); return ValueTask.CompletedTask; }
    protected override ValueTask<IActorState> OnLoadStateAsync(ICommandActorContext<EsDailyStandingGrantCommandActor> context, ActorThreadId threadId, ICommand command)
        => command.LoadFinancialStateAsync();
    protected override ValueTask<bool> ShouldProcessDuplicateAsync(ICommandActorContext<EsDailyStandingGrantCommandActor> context, ICommand command, CancellationToken token)
        => command.ReconcileFinancialDuplicateAsync(token);
    protected override ValueTask<ServiceResult<GuidResult>> ReceiveAsync(ICommandActorContext<EsDailyStandingGrantCommandActor> context, IActorState state, ICommand command)
        => ResolveMappedCommandHandler(command, _receiveMap)(command, services, CancellationToken.None);
    protected override ValueTask<ServiceResult<GuidResult>> ReceiveAsync(ICommandActorContext<EsDailyStandingGrantCommandActor> context, IActorState state, ICommand command, CancellationToken token)
        => ResolveMappedCommandHandler(command, _receiveMap)(command, services, token);
    protected override ValueTask OnStartup(ICommandActorContext<EsDailyStandingGrantCommandActor> context, CancellationToken token)
        => services.Projector.StartAsync(context, token);
    protected override ValueTask OnShutdown(ICommandActorContext<EsDailyStandingGrantCommandActor> context) => services.Projector.StopAsync();
    protected override ValueTask<ServiceResult<GuidResult>> OnExceptionAsync(ICommandActorContext<EsDailyStandingGrantCommandActor> context,
        ActorThreadId threadId, ICommand command, Exception exception) => exception.FinancialCommandFailure(services.Logger);
}
