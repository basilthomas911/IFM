using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.EventProjector;
using TomasAI.IFM.Application.EventProjector.Contracts;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Command.Actor;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Events.Domain;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Command.EventProjector;

/// <summary>Publishes committed control receipts durably. Destructive work belongs to the control coordinator.</summary>
public sealed class SystemAdminBacktestingRunEventProjector(
    IDurableReplayQueue queue, IEventSourceActorDbContext eventSource,
    ILogger<SystemAdminBacktestingRunEventProjector> logger, EventProjectorReliabilityOptions? options = null)
    : ConventionalEventProjector<SystemAdminBacktestingRunCommandActor>(queue, eventSource, logger, options)
{
    readonly ImmutableArray<EventProjectionDescriptor> descriptors =
    [
        DescribeNotification<SystemAdminBacktestingRunAcceptedEvent, BacktestingRunId>(useDurableReplay: true),
        DescribeNotification<SystemAdminBacktestingRunQuiescenceRecordedEvent, BacktestingRunId>(useDurableReplay: true),
        DescribeNotification<SystemAdminBacktestingRunResetRecordedEvent, BacktestingRunId>(useDurableReplay: true),
        DescribeNotification<SystemAdminBacktestingRunPreparationRecordedEvent, BacktestingRunId>(useDurableReplay: true),
        DescribeNotification<SystemAdminBacktestingRunReplayStartedEvent, BacktestingRunId>(useDurableReplay: true),
        DescribeNotification<SystemAdminBacktestingRunStopRequestedEvent, BacktestingRunId>(useDurableReplay: true),
        DescribeNotification<SystemAdminBacktestingRunStoppedEvent, BacktestingRunId>(useDurableReplay: true),
        DescribeNotification<SystemAdminBacktestingRunCompletedEvent, BacktestingRunId>(useDurableReplay: true),
        DescribeNotification<SystemAdminBacktestingRunFailedEvent, BacktestingRunId>(useDurableReplay: true)
    ];
    public override IReadOnlyCollection<EventProjectionDescriptor> ProjectionDescriptors => descriptors;
}
