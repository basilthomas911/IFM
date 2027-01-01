using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session.Actor;

public interface IEsDailyStrategySessionCommandContext : ICommandActorContext<EsDailyStrategySessionCommandActor>
{
    ILogger<EsDailyStrategySessionCommandActor> Logger { get; }
    IEventSourceActorDbContext DbEventSource { get; }
    IDurableReplayQueue DurableReplayQueue { get; }
    IEventProjector<EsDailyStrategySessionCommandActor> EventProjector { get; }
    IEventSourceActorStateRepository<EsDailySessionCommandState> StateRepository { get; }
    IEsDailyNativeDetector Detector { get; }
    EsDailySourceFactStore? SourceFacts => null;
    IEsDailySessionAdmission Admission { get; }
}

public sealed class EsDailyStrategySessionCommandContext(IActorSupervisor supervisor, ILogger<EsDailyStrategySessionCommandActor> logger)
    : CommandActorContext(supervisor, new(ActorType.Command, EsDailyStrategySessionCommandActor.ActorName)), IEsDailyStrategySessionCommandContext
{
    public ILogger<EsDailyStrategySessionCommandActor> Logger { get; } = logger;
    public IEventSourceActorDbContext DbEventSource => Container.Resolve<IEventSourceActorDbContext>();
    public IDurableReplayQueue DurableReplayQueue => Container.Resolve<IDurableReplayQueue>();
    public IEventProjector<EsDailyStrategySessionCommandActor> EventProjector => Container.Resolve<IEventProjector<EsDailyStrategySessionCommandActor>>();
    public IEventSourceActorStateRepository<EsDailySessionCommandState> StateRepository => Container.Resolve<IEventSourceActorStateRepository<EsDailySessionCommandState>>();
    public EsDailySourceFactStore SourceFacts => Container.Resolve<EsDailySourceFactStore>();
    public IEsDailyNativeDetector Detector => Container.Resolve<IEsDailyNativeDetector>();
    public IEsDailySessionAdmission Admission => Container.Resolve<IEsDailySessionAdmission>();
}
