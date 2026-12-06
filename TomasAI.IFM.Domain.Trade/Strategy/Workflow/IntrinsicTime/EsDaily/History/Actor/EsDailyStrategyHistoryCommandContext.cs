using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History.Actor;

public interface IEsDailyStrategyHistoryCommandContext : ICommandActorContext<EsDailyStrategyHistoryCommandActor>
{
    ILogger<EsDailyStrategyHistoryCommandActor> Logger { get; }
    IEventSourceActorDbContext DbEventSource { get; }
    IDurableReplayQueue DurableReplayQueue { get; }
    IEventProjector<EsDailyStrategyHistoryCommandActor> EventProjector { get; }
    IEventSourceActorStateRepository<EsDailyHistoryCommandState> StateRepository { get; }
    EsDailyHistoryReceiptVerifier ReceiptVerifier { get; }
}

public sealed class EsDailyStrategyHistoryCommandContext(IActorSupervisor supervisor, ILogger<EsDailyStrategyHistoryCommandActor> logger)
    : CommandActorContext(supervisor, new(ActorType.Command, EsDailyStrategyHistoryCommandActor.ActorName)), IEsDailyStrategyHistoryCommandContext
{
    public ILogger<EsDailyStrategyHistoryCommandActor> Logger { get; } = logger;
    public IEventSourceActorDbContext DbEventSource => Container.Resolve<IEventSourceActorDbContext>();
    public IDurableReplayQueue DurableReplayQueue => Container.Resolve<IDurableReplayQueue>();
    public IEventProjector<EsDailyStrategyHistoryCommandActor> EventProjector => Container.Resolve<IEventProjector<EsDailyStrategyHistoryCommandActor>>();
    public IEventSourceActorStateRepository<EsDailyHistoryCommandState> StateRepository => Container.Resolve<IEventSourceActorStateRepository<EsDailyHistoryCommandState>>();
    public EsDailyHistoryReceiptVerifier ReceiptVerifier => Container.Resolve<EsDailyHistoryReceiptVerifier>();
}
