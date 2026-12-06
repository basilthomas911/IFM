using Microsoft.Extensions.Logging;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Query;

public interface IEsDailyStrategyQueryContext : IQueryActorContext<EsDailyStrategyQueryActor>
{
    ILogger<EsDailyStrategyQueryActor> Logger { get; }
    EsDailySourceReadStore Source { get; }
}

public sealed class EsDailyStrategyQueryContext(IActorSupervisor supervisor, ILogger<EsDailyStrategyQueryActor> logger)
    : QueryActorContext(supervisor, new(ActorType.Query, EsDailyStrategyQueryActor.ActorName)), IEsDailyStrategyQueryContext
{
    public ILogger<EsDailyStrategyQueryActor> Logger { get; } = logger;
    public EsDailySourceReadStore Source => Container.Resolve<EsDailySourceReadStore>();
}
