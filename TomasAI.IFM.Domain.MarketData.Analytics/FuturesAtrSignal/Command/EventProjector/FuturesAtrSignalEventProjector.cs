using TomasAI.IFM.Domain.MarketData.Analytics.Persistence;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.EventProjector;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesAtrSignal.Command.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;

using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Domain.MarketData.Analytics.RegimeDiscovery;

namespace TomasAI.IFM.Domain.MarketData.Analytics.FuturesAtrSignal.Command.EventProjector;

public sealed class FuturesAtrSignalEventProjector(
    IDbContextFactory dbFactory, IDurableReplayQueue durableReplayQueue,
    IEventSourceActorDbContext dbEventSource, ILogger<FuturesAtrSignalEventProjector> logger, EventProjectorReliabilityOptions? reliabilityOptions = null,
    IPostgresEventTransaction? transactions = null, TimeProvider? timeProvider = null,
    IEnumerable<TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common.IFuturesAtrSourceObserver>? sourceObservers=null)
    : ConventionalEventProjector<FuturesAtrSignalCommandActor>(durableReplayQueue, dbEventSource, logger, reliabilityOptions)
{
    readonly ImmutableArray<EventProjectionDescriptor> _descriptors =
    [
        Describe<FuturesAtrSignalGeneratedEvent, FuturesAtrSignalGeneratedCompleteEvent, FuturesAtrSignalGeneratedFailEvent, FuturesAtrSignalEntityId>(
            (Func<FuturesAtrSignalGeneratedEvent, Task>)(async e => { if (!string.Equals(dbFactory.MarketDataDb.ProviderName,"System.Data.Postgres",StringComparison.Ordinal)) {
await dbFactory.MarketDataDb.InsertFuturesAtrSignalAsync(e.FuturesAtrSignal).ConfigureAwait(false);}
RegimeDiscoverySignalCacheAdapter.Publish(e.FuturesAtrSignal, timeProvider);
FuturesAtrSourcePublication.Publish(e,sourceObservers,timeProvider); }))
            .WithReadModelRebuild((source,token) => AcceptedSignalRebuild.MaterializeAsync(dbFactory,transactions,source,token)),
        Describe<FuturesAtrDailySignalGeneratedEvent, FuturesAtrDailySignalGeneratedCompleteEvent, FuturesAtrDailySignalGeneratedFailEvent, FuturesAtrDailySignalEntityId>(
            (Func<FuturesAtrDailySignalGeneratedEvent, Task>)(async e => { if (!string.Equals(dbFactory.MarketDataDb.ProviderName,"System.Data.Postgres",StringComparison.Ordinal)) {
await dbFactory.MarketDataDb.InsertFuturesAtrSignalAsync(e.FuturesAtrSignal).ConfigureAwait(false);}
RegimeDiscoverySignalCacheAdapter.Publish(e.FuturesAtrSignal, timeProvider); }))
            .WithReadModelRebuild((source,token) => AcceptedSignalRebuild.MaterializeAsync(dbFactory,transactions,source,token)),
        DescribeNotification<FuturesAtrSignalStartedEvent, FuturesAtrSignalEntityId>(useDurableReplay: false),
        DescribeNotification<FuturesAtrSignalStoppedEvent, FuturesAtrSignalEntityId>(useDurableReplay: false)
    ];

    public override IReadOnlyCollection<EventProjectionDescriptor> ProjectionDescriptors => _descriptors;
}
