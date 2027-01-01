using System.Collections.Frozen;
using TomasAI.IFM.Application.CommandPipeline;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.EventProjector;
using TomasAI.IFM.Shared.Validation;

namespace TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;

/// <summary>Owns publication/assignment/activation checkpoints; startup does infrastructure work only.</summary>
public sealed class EsDailyDeploymentCommandActor(ICommandActorContext<EsDailyDeploymentCommandActor> context)
    : BaseEventSourceCommandActor<EsDailyDeploymentCommandActor>(context, Typed(context).Logger)
{
    public const string ActorName = BeginEsDailyDeploymentCommand.Actor;
    readonly IEsDailyDeploymentContext services = Typed(context);
    static readonly IReadOnlyDictionary<string, Func<IActorMessage, ICommand>> _parseMap = new Dictionary<string, Func<IActorMessage, ICommand>>(StringComparer.Ordinal)
    {
        [BeginEsDailyDeploymentCommand.Verb] = message => message.AsCommand<BeginEsDailyDeploymentCommand>()!,
        [ResumeEsDailyDeploymentCommand.Verb] = message => message.AsCommand<ResumeEsDailyDeploymentCommand>()!,
        [AdvanceEsDailyDeploymentCommand.Verb] = message => message.AsCommand<AdvanceEsDailyDeploymentCommand>()!
    }.ToFrozenDictionary(StringComparer.Ordinal);
    static readonly IReadOnlyDictionary<Type, Func<ICommand, List<ValidationError>>> _validationMap = new Dictionary<Type, Func<ICommand, List<ValidationError>>>
    {
        [typeof(BeginEsDailyDeploymentCommand)] = command => new List<ValidationError>().ValidateCommandId(command.CommandId, command.CommandName),
        [typeof(ResumeEsDailyDeploymentCommand)] = command => new List<ValidationError>().ValidateCommandId(command.CommandId, command.CommandName),
        [typeof(AdvanceEsDailyDeploymentCommand)] = command => new List<ValidationError>().ValidateCommandId(command.CommandId, command.CommandName)
    }.ToFrozenDictionary();
    static readonly IReadOnlyDictionary<Type, Func<ICommand, EsDailyDeploymentState, ServiceResult<GuidResult>>> _receiveMap = new Dictionary<Type, Func<ICommand, EsDailyDeploymentState, ServiceResult<GuidResult>>>
    {
        [typeof(BeginEsDailyDeploymentCommand)] = (command, state) => ((BeginEsDailyDeploymentCommand)command).Execute(state),
        [typeof(ResumeEsDailyDeploymentCommand)] = (command, state) => ((ResumeEsDailyDeploymentCommand)command).Execute(state),
        [typeof(AdvanceEsDailyDeploymentCommand)] = (command, state) => ((AdvanceEsDailyDeploymentCommand)command).Execute(state)
    }.ToFrozenDictionary();
    protected override ValueTask OnStartup(ICommandActorContext<EsDailyDeploymentCommandActor> context) => services.EventProjector.StartAsync(context);
    protected override ValueTask OnShutdown(ICommandActorContext<EsDailyDeploymentCommandActor> context) => services.EventProjector.StopAsync();
    protected override ICommand ParseMessage(ICommandActorContext<EsDailyDeploymentCommandActor> context, IActorMessage message) => ParseMappedCommand(context, message, _parseMap);
    protected override ValueTask OnValidateAsync(ICommandActorContext<EsDailyDeploymentCommandActor> context, ActorThreadId threadId, ICommand command)
        => OnValidateAsync(context, threadId, command, default);
    protected override async ValueTask OnValidateAsync(ICommandActorContext<EsDailyDeploymentCommandActor> context, ActorThreadId threadId, ICommand command, CancellationToken token)
    {
        ValidateMappedCommand(command, _validationMap);
        if(command is BeginEsDailyDeploymentCommand begin) services.Effects.DemandPreparedConfiguration(begin.Request);
        if (command is AdvanceEsDailyDeploymentCommand advance)
        {
            var current = await services.Store.ReadAsync(advance.EntityId, token).ConfigureAwait(false)
                ?? throw new InvalidOperationException("ES_DAILY.DEPLOYMENT_NOT_FOUND");
            if (!current.Operations.Any(operation => operation.CommandId == command.CommandId)
                && !(current.Receipt.MarketPermissionPreparationRequested
                    ? await services.Effects.VerifyMarketPermissionPreparationAsync(current, token).ConfigureAwait(false)
                    : await services.Effects.VerifyAsync(current, advance.Receipt, token).ConfigureAwait(false)))
                throw new InvalidOperationException("ES_DAILY.DEPLOYMENT_OWNER_RECEIPT_MISMATCH");
        }
    }
    protected override ValueTask<bool> ShouldProcessDuplicateAsync(ICommandActorContext<EsDailyDeploymentCommandActor> context, ICommand command, CancellationToken token) => ValueTask.FromResult(true);
    protected override async ValueTask<IActorState> OnLoadStateAsync(ICommandActorContext<EsDailyDeploymentCommandActor> context, ActorThreadId threadId, ICommand command)
        => await services.Repository.LoadStateAsync(command).ConfigureAwait(false);
    protected override async ValueTask<IActorState> OnLoadStateAsync(ICommandActorContext<EsDailyDeploymentCommandActor> context, ActorThreadId threadId, ICommand command, CancellationToken token)
        => await services.Repository.LoadStateAsync(command, token).ConfigureAwait(false);
    protected override ValueTask OnSaveStateAsync(ICommandActorContext<EsDailyDeploymentCommandActor> context, ActorThreadId threadId, IActorState state, ICommand command)
        => OnSaveStateAsync(context,threadId,state,command,default);
    protected override async ValueTask OnSaveStateAsync(ICommandActorContext<EsDailyDeploymentCommandActor> context, ActorThreadId threadId, IActorState state, ICommand command, CancellationToken token)
    {
        await services.Repository.SaveStateAsync(context,(EsDailyDeploymentState)state,command,token).ConfigureAwait(false);
        if(command is not ResumeEsDailyDeploymentCommand resume)return;
        // A later resume checkpoint cannot cross an earlier terminal failure in
        // the projector's stream fence. After committing explicit operator intent,
        // retry only failed predecessor events belonging to this same deployment.
        foreach(var status in new[] { EventProjectorOperationalStatus.Failed,EventProjectorOperationalStatus.Blocked,EventProjectorOperationalStatus.Pending })
        {
            long cursor=0;
            while(true)
            {
                var rows=await services.EventProjector.GetOperationalStatesAsync(status,cursor,256,token).ConfigureAwait(false);
                foreach(var row in rows)
                {
                    var source=await services.DbEventSource.GetEventLogByEventIdAsync(row.EventId,token).ConfigureAwait(false);
                    if(source?.ToDomainEvent() is not EsDailyDeploymentStateSnapshottedEvent fact||fact.EntityId!=resume.EntityId
                        ||fact.Definition.Revision>=((EsDailyDeploymentState)state).Definition!.Revision)continue;
                    if(row.Outcome==EventProjectorOutcomeType.Failed)
                    {
                        await services.EventProjector.RetryExactAsync(row.EventId,token).ConfigureAwait(false);
                        // The original transport message may still be inside the
                        // broker deduplication window. Reconcile the predecessor
                        // through the normal fenced processor after the resume
                        // commit; its older revision cannot execute new effects.
                        await services.EventProjector.ProcessDomainEventAsync(fact).ConfigureAwait(false);
                    }
                    else if(status==EventProjectorOperationalStatus.Pending)
                        // Earlier deliveries may have exhausted broker redelivery
                        // while the failed head was blocking the stream.
                        await services.EventProjector.ProcessDomainEventAsync(fact).ConfigureAwait(false);
                }
                if(rows.Count<256)break;
                cursor=rows[^1].EventId;
            }
        }
    }
    protected override ValueTask<ServiceResult<GuidResult>> ReceiveAsync(ICommandActorContext<EsDailyDeploymentCommandActor> context, IActorState state, ICommand command)
        => ValueTask.FromResult(ResolveMappedCommandHandler(command, _receiveMap)(command, (EsDailyDeploymentState)state));
    protected override ValueTask<ServiceResult<GuidResult>> OnExceptionAsync(ICommandActorContext<EsDailyDeploymentCommandActor> context, ActorThreadId threadId, ICommand command, Exception error)
        => ValueTask.FromResult<ServiceResult<GuidResult>>(new ServiceFailed<GuidResult>(command.ErrorCode, error.Message));
    static IEsDailyDeploymentContext Typed(ICommandActorContext<EsDailyDeploymentCommandActor> context)
        => context as IEsDailyDeploymentContext ?? throw new ArgumentException("Typed ES/Daily deployment context required.", nameof(context));
}
