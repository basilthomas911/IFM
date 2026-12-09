using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Domain.Application.Event;
using TomasAI.IFM.Domain.Application.Event.Actor;
using TomasAI.IFM.Domain.Application.Shared;
using TomasAI.IFM.Domain.Application.Shared.Events;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.StatusConsole;
using TomasAI.IFM.Shared.StatusConsole.ServiceApi;

namespace TomasAI.IFM.Domain.Application.Actor.UnitTests;

public sealed class ApplicationStartupWorkflowTests
{
    static readonly DateOnly ValueDate = new(2026, 9, 2);

    [Theory]
    [InlineData(ApplicationLifecycleState.Running)]
    [InlineData(ApplicationLifecycleState.Degraded)]
    [InlineData(ApplicationLifecycleState.Failed)]
    [InlineData(ApplicationLifecycleState.ScheduledStopped)]
    public async Task Completed_command_redelivery_preserves_its_terminal_snapshot_without_new_effects(ApplicationLifecycleState state)
    {
        var activities = new RecordingActivities(); var context = new TestContext(activities); var original = Event();
        var terminal = new ApplicationStartupStatus { State = state, ValueDate = ValueDate, CommandId = original.CommandId,
            Summary = "Original terminal result" };
        context.StartupStatusStore.Set(terminal);
        await original.ExecuteAsync(context, context.Logger, default);
        Assert.Same(terminal, context.StartupStatusStore.Current);
        Assert.Empty(activities.Executed); Assert.Empty(context.SentEvents);
    }

    [Fact]
    public async Task Fresh_command_after_failure_can_retry_the_normal_startup_plan()
    {
        var activities = new RecordingActivities(); var context = new TestContext(activities); var original = Event();
        context.StartupStatusStore.Set(new() { State = ApplicationLifecycleState.Failed, ValueDate = ValueDate, CommandId = original.CommandId });
        await (original with { CommandId = Guid.NewGuid(), Id = Guid.NewGuid() }).ExecuteAsync(context, context.Logger, default);
        Assert.Equal(ApplicationStartupPlan.Activities.Count, activities.Executed.Count);
        Assert.Equal(ApplicationLifecycleState.Running, context.StartupStatusStore.Current.State);
    }

    [Fact]
    public async Task Reopening_a_scheduled_stopped_date_requires_a_fresh_command_and_requalifies_all_activities()
    {
        var activities = new RecordingActivities();
        var context = new TestContext(activities);
        var original = Event();
        context.StartupStatusStore.Set(new() { State = ApplicationLifecycleState.ScheduledStopped,
            ValueDate = ValueDate, CommandId = original.CommandId });
        await original.ExecuteAsync(context, context.Logger, default);
        Assert.Empty(activities.Executed);
        await (original with { CommandId = Guid.NewGuid(), Id = Guid.NewGuid() }).ExecuteAsync(context, context.Logger, default);
        Assert.Equal(ApplicationStartupPlan.Activities.Count, activities.Executed.Count);
        Assert.Equal(ApplicationLifecycleState.Running, context.StartupStatusStore.Current.State);
    }

    [Fact]
    public async Task Unsupported_shutdown_publishes_a_correlated_failure()
    {
        var context = new TestContext(new RecordingActivities());
        var entityId = new ApplicationEntityId(ValueDate);
        var request = new ApplicationShutdownEvent
        {
            Subject = new(ActorType.Event, ApplicationShutdownEvent.Actor, ApplicationShutdownEvent.Verb, entityId.Format()),
            EntityId = entityId,
            CommandId = Guid.NewGuid(),
            EventId = 42
        };

        await request.ExecuteAsync(context, context.Logger, CancellationToken.None);

        var failure = Assert.IsType<ApplicationShutdownFailEvent>(Assert.Single(context.SentEvents));
        Assert.Equal(request.CommandId, failure.CommandId);
        Assert.Equal(request.EventId, failure.EventId);
        Assert.Equal(entityId, failure.EntityId);
        Assert.Equal(ApplicationShutdownEvent.ErrorCode, failure.ErrorCode);
    }

    [Fact]
    public async Task Startup_executes_every_activity_by_dependency_and_completes()
    {
        var activities = new RecordingActivities();
        var context = new TestContext(activities);

        await Event().ExecuteAsync(context, context.Logger, CancellationToken.None);

        Assert.Equal(ApplicationStartupPlan.Activities.Count, activities.Executed.Count);
        Assert.All(ApplicationStartupPlan.Activities,
            definition => Assert.Contains(definition.Activity, activities.Executed));
        Assert.Equal(ApplicationLifecycleState.Running, context.StartupStatusStore.Current.State);
        Assert.Equal(ApplicationStartupPlan.Activities.Count, context.StartupStatusStore.Current.Activities.Length);
        Assert.Single(context.SentEvents, value => value is ApplicationStartupCompleteEvent);
    }

    [Fact]
    public async Task Required_failure_skips_all_dependent_startup_work()
    {
        var activities = new RecordingActivities
        {
            Failure = ApplicationStartupActivity.ReconcileCurrentContracts
        };
        var context = new TestContext(activities);

        await Event().ExecuteAsync(context, context.Logger, CancellationToken.None);

        Assert.Equal(
            [
                ApplicationStartupActivity.ResolveAuthority,
                ApplicationStartupActivity.ApplyParameterSets,
                ApplicationStartupActivity.ReconcileReferenceData,
                ApplicationStartupActivity.ReconcileCurrentContracts
            ],
            activities.Executed);
        var status = context.StartupStatusStore.Current;
        Assert.Equal(ApplicationLifecycleState.Failed, status.State);
        Assert.Equal(
            ApplicationStartupActivityOutcome.SkippedDependency,
            status.Activities.Single(value => value.Activity == ApplicationStartupActivity.StartMarketData).Outcome);
        Assert.Equal(
            ApplicationStartupActivityOutcome.SkippedDependency,
            status.Activities.Single(value => value.Activity == ApplicationStartupActivity.QualifyOperationalState).Outcome);
        Assert.Single(context.SentEvents, value => value is ApplicationStartupFailEvent);
    }

    [Fact]
    public async Task Optional_failure_degrades_and_does_not_stop_required_work()
    {
        var activities = new RecordingActivities
        {
            Failure = ApplicationStartupActivity.ReconcileReferenceData
        };
        var context = new TestContext(activities);

        await Event().ExecuteAsync(context, context.Logger, CancellationToken.None);

        Assert.Equal(
            ApplicationStartupPlan.Activities.Select(value => value.Activity),
            activities.Executed);
        Assert.Equal(ApplicationLifecycleState.Degraded, context.StartupStatusStore.Current.State);
        Assert.Single(context.SentEvents, value => value is ApplicationStartupDegradedEvent);
    }

    [Fact]
    public async Task Slow_warmup_allows_ingestion_but_holds_operational_qualification()
    {
        var activities = new RecordingActivities
        {
            Block = ApplicationStartupActivity.WarmHistoricalAnalytics
        };
        var context = new TestContext(activities);
        var startup = Event().ExecuteAsync(context, context.Logger, CancellationToken.None).AsTask();

        await activities.BlockStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(startup.IsCompleted);
        Assert.Equal(ApplicationLifecycleState.Starting, context.StartupStatusStore.Current.State);
        Assert.Contains(ApplicationStartupActivity.StartMarketData, activities.Executed);
        Assert.DoesNotContain(ApplicationStartupActivity.QualifyOperationalState, activities.Executed);
        activities.BlockRelease.TrySetResult();
        await startup;
        Assert.Equal(ApplicationLifecycleState.Running, context.StartupStatusStore.Current.State);
    }

    [Fact]
    public async Task Historical_seed_failure_prevents_business_qualification_even_when_ingestion_started()
    {
        var activities = new RecordingActivities
        {
            Block = ApplicationStartupActivity.WarmHistoricalAnalytics,
            Failure = ApplicationStartupActivity.WarmHistoricalAnalytics
        };
        var context = new TestContext(activities);
        var startup = Event().ExecuteAsync(context, context.Logger, CancellationToken.None).AsTask();
        await activities.BlockStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Contains(ApplicationStartupActivity.StartMarketData, activities.Executed);
        Assert.DoesNotContain(ApplicationStartupActivity.QualifyOperationalState, activities.Executed);
        Assert.False(startup.IsCompleted);
        activities.BlockRelease.TrySetResult();
        await startup;

        Assert.Equal(ApplicationLifecycleState.Failed, context.StartupStatusStore.Current.State);
        Assert.Contains(context.StartupStatusStore.Current.Activities,
            x => x.Activity == ApplicationStartupActivity.WarmHistoricalAnalytics && !x.IsSatisfied);
        Assert.Single(context.SentEvents, x => x is ApplicationStartupFailEvent);
        Assert.DoesNotContain(ApplicationStartupActivity.QualifyOperationalState, activities.Executed);
    }

    [Fact]
    public async Task Realtime_analytics_failure_keeps_ingestion_running_but_prevents_operational_readiness()
    {
        var activities = new RecordingActivities
        {
            Failure = ApplicationStartupActivity.StartRealtimeAnalytics
        };
        var context = new TestContext(activities);

        await Event().ExecuteAsync(context, context.Logger, CancellationToken.None);

        Assert.Contains(ApplicationStartupActivity.StartMarketData, activities.Executed);
        Assert.DoesNotContain(ApplicationStartupActivity.QualifyOperationalState, activities.Executed);
        Assert.Equal(
            ApplicationStartupActivityOutcome.AlreadySatisfied,
            context.StartupStatusStore.Current.Activities
                .Single(value => value.Activity == ApplicationStartupActivity.StartMarketData)
                .Outcome);
        Assert.Equal(ApplicationLifecycleState.Failed, context.StartupStatusStore.Current.State);
    }

    [Fact]
    public async Task Indicator_warmup_can_wait_for_observations_without_blocking_feed_start()
    {
        var activities = new RecordingActivities { Block = ApplicationStartupActivity.StartRealtimeAnalytics };
        var context = new TestContext(activities);
        var startup = Event().ExecuteAsync(context, context.Logger, CancellationToken.None).AsTask();
        await activities.BlockStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Contains(ApplicationStartupActivity.StartMarketData, activities.Executed);
        Assert.DoesNotContain(ApplicationStartupActivity.QualifyOperationalState, activities.Executed);
        Assert.False(startup.IsCompleted);
        activities.BlockRelease.TrySetResult();
        await startup;
        Assert.Equal(ApplicationLifecycleState.Running, context.StartupStatusStore.Current.State);
    }

    [Theory]
    [InlineData(ApplicationStartupActivity.ApplyParameterSets)]
    public async Task Parameter_failure_allows_ingestion_but_prevents_business_qualification(ApplicationStartupActivity failure)
    {
        var activities = new RecordingActivities { Failure = failure }; var context = new TestContext(activities);
        await Event().ExecuteAsync(context, context.Logger, CancellationToken.None);
        Assert.Contains(ApplicationStartupActivity.StartMarketData, activities.Executed);
        Assert.Equal(ApplicationLifecycleState.Failed, context.StartupStatusStore.Current.State);
        Assert.DoesNotContain(ApplicationStartupActivity.QualifyOperationalState, activities.Executed);
        Assert.Single(activities.Executed, x => x == failure);
    }
    [Fact]
    public async Task Repeated_same_date_command_does_not_repeat_side_effects()
    {
        var activities = new RecordingActivities();
        var context = new TestContext(activities);

        await Event().ExecuteAsync(context, context.Logger, CancellationToken.None);
        await Event().ExecuteAsync(context, context.Logger, CancellationToken.None);

        Assert.Equal(ApplicationStartupPlan.Activities.Count, activities.Executed.Count);
        Assert.Equal(2, context.SentEvents.Count(value => value is ApplicationStartupCompleteEvent));
    }

    [Fact]
    public async Task Non_responsive_status_console_does_not_block_startup()
    {
        var activities = new RecordingActivities();
        var context = new TestContext(activities, new NonResponsiveConsole());

        await Event().ExecuteAsync(context, context.Logger, CancellationToken.None)
            .AsTask()
            .WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(ApplicationLifecycleState.Running, context.StartupStatusStore.Current.State);
        Assert.Equal(ApplicationStartupPlan.Activities.Count, activities.Executed.Count);
        Assert.Single(context.SentEvents, value => value is ApplicationStartupCompleteEvent);
    }

    static ApplicationStartupEvent Event() => new()
    {
        Subject = new ActorSubject(
            ActorType.Event,
            ApplicationStartupEvent.Actor,
            ApplicationStartupEvent.Verb,
            ValueDate.ToString("yyyy-MM-dd")),
        EntityId = new(ValueDate),
        Id = Guid.NewGuid(),
        CommandId = Guid.NewGuid(),
        EventId = 1,
        AggregateId = "application-test",
        ReceivedOn = DateTime.UtcNow,
        CreatedOn = DateTime.UtcNow,
        CreatedBy = "test"
    };

    sealed class RecordingActivities : IApplicationStartupActivities
    {
        readonly object gate = new();
        public List<ApplicationStartupActivity> Executed { get; } = [];
        public ApplicationStartupActivity? Failure { get; init; }
        public ApplicationStartupActivity? Block { get; init; }
        public TaskCompletionSource BlockStarted { get; } = new(
            TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource BlockRelease { get; } = new(
            TaskCreationOptions.RunContinuationsAsynchronously);

        async ValueTask<ApplicationStartupActivityOutcome> Execute(
            ApplicationStartupActivity activity,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (gate) Executed.Add(activity);
            if (Block == activity)
            {
                BlockStarted.TrySetResult();
                await BlockRelease.Task.WaitAsync(cancellationToken);
            }
            if (Failure == activity)
                throw new TestActivityException(activity.ToString());
            return ApplicationStartupActivityOutcome.AlreadySatisfied;
        }

        public ValueTask<ApplicationStartupActivityOutcome> ApplyParameterSetsAsync(ApplicationStartupContext context, CancellationToken cancellationToken) => Execute(ApplicationStartupActivity.ApplyParameterSets, cancellationToken);
        public ValueTask<ApplicationStartupActivityOutcome> ResolveAuthorityAsync(ApplicationStartupContext context, CancellationToken cancellationToken) => Execute(ApplicationStartupActivity.ResolveAuthority, cancellationToken);
        public ValueTask<ApplicationStartupActivityOutcome> ReconcileReferenceDataAsync(ApplicationStartupContext context, CancellationToken cancellationToken) => Execute(ApplicationStartupActivity.ReconcileReferenceData, cancellationToken);
        public ValueTask<ApplicationStartupActivityOutcome> ReconcileCurrentContractsAsync(ApplicationStartupContext context, CancellationToken cancellationToken) => Execute(ApplicationStartupActivity.ReconcileCurrentContracts, cancellationToken);
        public ValueTask<ApplicationStartupActivityOutcome> StartMarketDataAsync(ApplicationStartupContext context, CancellationToken cancellationToken) => Execute(ApplicationStartupActivity.StartMarketData, cancellationToken);
        public ValueTask<ApplicationStartupActivityOutcome> WarmHistoricalAnalyticsAsync(ApplicationStartupContext context, CancellationToken cancellationToken) => Execute(ApplicationStartupActivity.WarmHistoricalAnalytics, cancellationToken);
        public ValueTask<ApplicationStartupActivityOutcome> StartRealtimeAnalyticsAsync(ApplicationStartupContext context, CancellationToken cancellationToken) => Execute(ApplicationStartupActivity.StartRealtimeAnalytics, cancellationToken);
        public ValueTask<ApplicationStartupActivityOutcome> QualifyOperationalStateAsync(ApplicationStartupContext context, CancellationToken cancellationToken) => Execute(ApplicationStartupActivity.QualifyOperationalState, cancellationToken);
    }

    sealed class TestActivityException(string message) : Exception(message);

    sealed class RecordingConsole : IStatusConsoleWriter
    {
        public List<string> Messages { get; } = [];
        public Task WriteConsoleAsync(LogSourceType logSourceType, string statusMsg)
        {
            Messages.Add(statusMsg);
            return Task.CompletedTask;
        }

        public Task WriteConsoleAsync(LogSourceType logSourceType, int errorCode, string errorMsg, string dataType = "", string data = "")
        {
            Messages.Add(errorMsg);
            return Task.CompletedTask;
        }
    }

    sealed class NonResponsiveConsole : IStatusConsoleWriter
    {
        static readonly Task Never = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously).Task;

        public Task WriteConsoleAsync(LogSourceType logSourceType, string statusMsg) => Never;

        public Task WriteConsoleAsync(
            LogSourceType logSourceType,
            int errorCode,
            string errorMsg,
            string dataType = "",
            string data = "") => Never;
    }

    sealed class TestContext(
        IApplicationStartupActivities activities,
        IStatusConsoleWriter? statusConsoleWriter = null) : IApplicationEventContext
    {
        readonly Dictionary<ActorThreadId, ActorMessageInfo> messageInfo = [];
        public List<object> SentEvents { get; } = [];
        public ActorMailboxId ActorId { get; } = new(ActorType.Event, ApplicationEventActor.Actor);
        public IContainerInstance Container => null!;
        public bool IsReady => true;
        public IActorSupervisor Supervisor => null!;
        public ILogger<ApplicationEventActor> Logger { get; } = NullLogger<ApplicationEventActor>.Instance;
        public IApplicationStartupActivities StartupActivities { get; } = activities;
        public IApplicationStartupStatusStore StartupStatusStore { get; } = new ApplicationStartupStatusStore();
        public IStatusConsoleWriter StatusConsoleWriter { get; } =
            statusConsoleWriter ?? new RecordingConsole();
        public TimeProvider TimeProvider { get; } = TimeProvider.System;

        public bool SetMessageInfo(ActorThreadId threadId, ActorMessageInfo info)
        {
            messageInfo[threadId] = info;
            return true;
        }

        public ActorMessageInfo? GetMessageInfo(ActorThreadId threadId) =>
            messageInfo.TryGetValue(threadId, out var value) ? value : null;

        public ValueTask SendAsync<TEvent, TEntityId>(TEvent @event)
            where TEvent : class, IEvent<TEntityId>
            where TEntityId : IActorEntityId
        {
            SentEvents.Add(@event);
            return ValueTask.CompletedTask;
        }

        public ValueTask SendAsync<TCommand, TEntityId>(TCommand command, TEntityId entityId)
            where TCommand : class, ICommand<TEntityId>
            where TEntityId : IActorEntityId => throw new NotSupportedException();

        public ValueTask<ServiceResult<TResult>> RequestAsync<TResult, TQuery>(TQuery query)
            where TQuery : class, IQuery<TResult>
            where TResult : class => throw new NotSupportedException();

        public ValueTask<ServiceResult<GuidResult>> RequestAsync<TCommand, TEntityId>(TCommand command)
            where TCommand : class, ICommand<TEntityId>
            where TEntityId : IActorEntityId => throw new NotSupportedException();

        public ValueTask<ServiceResult<TResult>> RequestFunctionAsync<TCommand, TEntityId, TResult>(TCommand command, CancellationToken cancellationToken = default)
            where TCommand : class, ICommand<TEntityId>
            where TEntityId : IActorEntityId
            where TResult : class => throw new NotSupportedException();

        public void AddEventRouter(ActorTypeId fromActorTypeId, ActorMailboxId toMailboxId) { }
        public void RemoveEventRouter(ActorTypeId fromActorTypeId, ActorMailboxId toMailboxId) { }
        public void AddRealtimeRouter(ActorTypeId fromActorTypeId, ActorMailboxId toMailboxId) { }
        public void AddRealtimeRouter(
            ActorTypeId fromActorTypeId,
            ActorMailboxId toMailboxId,
            Func<ActorSubject, string> entityIdProjection)
        { }
        public void RemoveRealtimeRouter(ActorTypeId fromActorTypeId, ActorMailboxId toMailboxId) { }
    }
}
