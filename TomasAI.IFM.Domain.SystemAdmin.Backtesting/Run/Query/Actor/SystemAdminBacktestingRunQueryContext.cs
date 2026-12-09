using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Storage.BacktestingDb;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Query.Actor;

/// <summary>Read-only operational projections; construction performs no reads or business processing.</summary>
public sealed class SystemAdminBacktestingRunQueryContext(IActorSupervisor supervisor, IBacktestingDbReadContext readStore,
    ILogger<SystemAdminBacktestingRunQueryActor> logger)
    : QueryActorContext(supervisor, new(ActorType.Query, SystemAdminBacktestingRunQueryActor.Actor)),
      IQueryActorContext<SystemAdminBacktestingRunQueryActor>
{
    public IBacktestingDbReadContext ReadStore { get; } = readStore;
    public ILogger<SystemAdminBacktestingRunQueryActor> Logger { get; } = logger;
}
