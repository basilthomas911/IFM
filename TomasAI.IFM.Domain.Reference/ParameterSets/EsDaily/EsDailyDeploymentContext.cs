using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;

public interface IEsDailyDeploymentContext : ICommandActorContext<EsDailyDeploymentCommandActor>
{
    ILogger<EsDailyDeploymentCommandActor> Logger { get; }
    IEventSourceActorDbContext DbEventSource { get; }
    IDurableReplayQueue DurableReplayQueue { get; }
    IEventProjector<EsDailyDeploymentCommandActor> EventProjector { get; }
    IEventSourceActorStateRepository<EsDailyDeploymentState> Repository { get; }
    EsDailyDeploymentStore Store { get; }
    IEsDailyDeploymentEffects Effects { get; }
}
public sealed class EsDailyDeploymentContext(IActorSupervisor supervisor, ILogger<EsDailyDeploymentCommandActor> logger)
    : CommandActorContext(supervisor, new(ActorType.Command, EsDailyDeploymentCommandActor.ActorName)), IEsDailyDeploymentContext
{
    public ILogger<EsDailyDeploymentCommandActor> Logger { get; } = logger;
    public IEventSourceActorDbContext DbEventSource => Container.Resolve<IEventSourceActorDbContext>();
    public IDurableReplayQueue DurableReplayQueue => Container.Resolve<IDurableReplayQueue>();
    public IEventProjector<EsDailyDeploymentCommandActor> EventProjector => Container.Resolve<IEventProjector<EsDailyDeploymentCommandActor>>();
    public IEventSourceActorStateRepository<EsDailyDeploymentState> Repository => Container.Resolve<IEventSourceActorStateRepository<EsDailyDeploymentState>>();
    public EsDailyDeploymentStore Store => Container.Resolve<EsDailyDeploymentStore>();
    public IEsDailyDeploymentEffects Effects => Container.Resolve<IEsDailyDeploymentEffects>();
}
