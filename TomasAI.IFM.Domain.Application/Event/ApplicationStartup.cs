using Microsoft.Extensions.Logging;
using TomasAI.IFM.Domain.Application.Event.Actor;
using TomasAI.IFM.Domain.Application.Shared;
using TomasAI.IFM.Domain.Application.Shared.Events;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Shared.StatusConsole;
using TomasAI.IFM.Shared.StatusConsole.ServiceApi;

namespace TomasAI.IFM.Domain.Application.Event;

/// <summary>Application-startup event-family behavior.</summary>
public static class ApplicationStartup
{
    /// <summary>Gets the shared log source for this lifecycle family.</summary>
    public static string ServiceId { get; } = nameof(TomasAI.IFM.Shared.StatusConsole.LogSourceType.ApplicationStartup);
    static readonly Guid ProcessBootId = Guid.NewGuid();
    static readonly TimeSpan StatusConsoleWriteTimeout = TimeSpan.FromMilliseconds(250);

    extension(ApplicationStartupEvent @event)
    {
        /// <summary>Processes startup activity and publishes the corresponding lifecycle result.</summary>
        public async ValueTask ExecuteAsync(
            IApplicationEventContext context,
            ILogger<ApplicationEventActor> logger, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(@event);
            ArgumentNullException.ThrowIfNull(context);

            var existing = context.StartupStatusStore.Current;
            // A delivery retry of a completed command is an observation, not a
            // fresh startup attempt. In particular, a failed command must not
            // replay preparation or create new effects under a settled delivery.
            if (@event.CommandId != Guid.Empty && existing.CommandId == @event.CommandId
                && existing.ValueDate == @event.EntityId.ValueDate
                && existing.State is ApplicationLifecycleState.Running or ApplicationLifecycleState.Degraded
                    or ApplicationLifecycleState.Failed or ApplicationLifecycleState.ScheduledStopped)
                return;
            if (existing.ValueDate == @event.EntityId.ValueDate
                && (existing.State is ApplicationLifecycleState.Running or ApplicationLifecycleState.Degraded
                    || existing.State == ApplicationLifecycleState.ScheduledStopped && existing.CommandId == @event.CommandId))
            {
                await ReportAsync(
                    context.StatusConsoleWriter,
                    logger,
                    $"Application startup already reconciled for {@event.EntityId.ValueDate:yyyy-MM-dd}; no duplicate side effects were executed.")
                    .ConfigureAwait(false);
                await SendTerminalAsync(@event, context, existing.State, existing.Summary)
                    .ConfigureAwait(false);
                return;
            }

            var correlationId = @event.Id == Guid.Empty ? Guid.NewGuid() : @event.Id;
            var workflow = new ApplicationStartupContext(
                @event.EntityId.ValueDate,
                ProcessBootId,
                @event.CommandId,
                correlationId);
            var workflowStarted = context.TimeProvider.GetUtcNow().UtcDateTime;
            var results = new List<ApplicationStartupActivityResult>(ApplicationStartupPlan.Activities.Count);
            var starting = new ApplicationStartupStatus
            {
                State = ApplicationLifecycleState.Starting,
                ValueDate = workflow.ValueDate,
                ProcessBootId = workflow.ProcessBootId,
                CommandId = workflow.CommandId,
                CorrelationId = workflow.CorrelationId,
                StartedAtUtc = workflowStarted,
                Summary = "Application startup activities are executing by dependency layer."
            };
            context.StartupStatusStore.Set(starting);
            await ReportAsync(
                context.StatusConsoleWriter,
                logger,
                $"Application startup began. ValueDate={workflow.ValueDate:yyyy-MM-dd}; CommandId={workflow.CommandId}; CorrelationId={workflow.CorrelationId}.")
                .ConfigureAwait(false);

            results.AddRange(await ExecutePlanAsync(workflow, starting, context, cancellationToken).ConfigureAwait(false));

            await CompleteStartupAsync(@event, workflow, workflowStarted, results, context, logger).ConfigureAwait(false);
        }
    }

    /// <summary>Records the final startup snapshot and publishes its terminal result after every activity completes.</summary>
    static async ValueTask CompleteStartupAsync(ApplicationStartupEvent @event, ApplicationStartupContext workflow,
        DateTime workflowStarted, List<ApplicationStartupActivityResult> results,
        IApplicationEventContext context, ILogger<ApplicationEventActor> logger)
    {
        var state = ApplicationStartupPlan.Aggregate(results);
        var summary = CreateSummary(state, results);
        var completed = context.TimeProvider.GetUtcNow().UtcDateTime;
        context.StartupStatusStore.Set(new()
        {
            State = state,
            ValueDate = workflow.ValueDate,
            ProcessBootId = workflow.ProcessBootId,
            CommandId = workflow.CommandId,
            CorrelationId = workflow.CorrelationId,
            StartedAtUtc = workflowStarted,
            CompletedAtUtc = completed,
            Activities = [.. results],
            Summary = summary
        });
        await ReportAsync(context.StatusConsoleWriter, logger, summary).ConfigureAwait(false);
        await SendTerminalAsync(@event, context, state, summary).ConfigureAwait(false);
    }
    /// <summary>Starts activities in dependency order and returns results in the plan's stable order.</summary>
    static async Task<List<ApplicationStartupActivityResult>> ExecutePlanAsync(ApplicationStartupContext workflow, ApplicationStartupStatus starting,
        IApplicationEventContext context, CancellationToken cancellationToken)
    {
        var scheduled = new Dictionary<ApplicationStartupActivity, Task<ApplicationStartupActivityResult>>();
        foreach (var definition in ApplicationStartupPlan.Activities)
        {
            if (definition.Dependencies.Any(dependency => !scheduled.ContainsKey(dependency)))
                throw new InvalidOperationException(
                    $"Application startup activity {definition.Activity} has a cyclic or forward dependency.");
            var dependencyTasks = definition.Dependencies
                .Select(dependency => scheduled[dependency])
                .ToArray();
            scheduled.Add(definition.Activity, ExecuteAfterDependenciesAsync(
                definition,
                dependencyTasks));
        }

        var required = await Task.WhenAll(ApplicationStartupPlan.Activities
            .Where(definition => definition.Required)
            .Select(definition => scheduled[definition.Activity])).ConfigureAwait(false);
        if (scheduled.Values.Any(task => !task.IsCompleted))
            context.StartupStatusStore.Set(starting with { Activities = required });

        await Task.WhenAll(scheduled.Values).ConfigureAwait(false);
        return ApplicationStartupPlan.Activities
            .Select(definition => scheduled[definition.Activity].Result).ToList();

        async Task<ApplicationStartupActivityResult> ExecuteAfterDependenciesAsync(
            ApplicationStartupActivityDefinition definition,
            Task<ApplicationStartupActivityResult>[] dependencyTasks)
        {
            var dependencies = dependencyTasks.Length == 0
                ? []
                : await Task.WhenAll(dependencyTasks).ConfigureAwait(false);
            return await ExecuteActivityAsync(
                    definition.Activity,
                    definition.Required,
                    definition.Dependencies,
                    workflow,
                    context,
                    ResolveActivity(context.StartupActivities, definition.Activity),
                    dependencies,
                    cancellationToken).ConfigureAwait(false);
        }

    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "This actor/service boundary records the exception and contains the failure according to its existing lifecycle or message contract.")]
    /// <summary>Runs one startup activity after dependencies pass and records a classified result.</summary>
    static async ValueTask<ApplicationStartupActivityResult> ExecuteActivityAsync(
            ApplicationStartupActivity activity,
            bool required,
            IReadOnlyCollection<ApplicationStartupActivity> dependencies,
            ApplicationStartupContext workflow,
            IApplicationEventContext context,
            Func<ApplicationStartupContext, CancellationToken, ValueTask<ApplicationStartupActivityOutcome>> execute,
            IReadOnlyCollection<ApplicationStartupActivityResult> previous,
            CancellationToken cancellationToken)
    {
        var started = context.TimeProvider.GetUtcNow().UtcDateTime;
        var blockedBy = dependencies.FirstOrDefault(dependency => previous.Any(result =>
            result.Activity == dependency && !result.IsSatisfied));
        if (blockedBy != default)
        {
            var skipped = Result(
                activity,
                ApplicationStartupActivityOutcome.SkippedDependency,
                required,
                started,
                context.TimeProvider.GetUtcNow().UtcDateTime,
                0,
                $"Dependency {blockedBy} was not satisfied.");
            await ReportResultAsync(context, workflow, skipped).ConfigureAwait(false);
            return skipped;
        }

        try
        {
            var outcome = await execute(workflow, cancellationToken).ConfigureAwait(false);
            var result = Result(
                activity,
                outcome,
                required,
                started,
                context.TimeProvider.GetUtcNow().UtcDateTime,
                0,
                outcome.ToString());
            await ReportResultAsync(context, workflow, result).ConfigureAwait(false);
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            const int activityFailureCode = 10011;
            global::TomasAI.IFM.Domain.Application.ActorLifecycleDiagnosticLog.Write2(context.Logger, exception, activity, workflow.ValueDate, workflow.CommandId, workflow.CorrelationId);
            var failure = Result(
                activity,
                ApplicationStartupActivityOutcome.Failed,
                required,
                started,
                context.TimeProvider.GetUtcNow().UtcDateTime,
                activityFailureCode,
                Bound(exception.Message));
            await ReportErrorAsync(context.StatusConsoleWriter, context.Logger, failure)
                .ConfigureAwait(false);
            return failure;
        }
    }

    /// <summary>Constructs a bounded startup activity result without publishing it.</summary>
    static ApplicationStartupActivityResult Result(
        ApplicationStartupActivity activity,
        ApplicationStartupActivityOutcome outcome,
        bool required,
        DateTime started,
        DateTime completed,
        int errorCode,
        string reason) => new()
        {
            Activity = activity,
            Outcome = outcome,
            Required = required,
            StartedAtUtc = started,
            CompletedAtUtc = completed,
            ErrorCode = errorCode,
            Reason = Bound(reason)
        };

    /// <summary>Resolves the implementation for one declared startup activity.</summary>
    static Func<ApplicationStartupContext, CancellationToken, ValueTask<ApplicationStartupActivityOutcome>>
        ResolveActivity(IApplicationStartupActivities activities, ApplicationStartupActivity activity) => activity switch
        {
            ApplicationStartupActivity.ApplyParameterSets => activities.ApplyParameterSetsAsync,
            ApplicationStartupActivity.ResolveAuthority => activities.ResolveAuthorityAsync,
            ApplicationStartupActivity.ReconcileReferenceData => activities.ReconcileReferenceDataAsync,
            ApplicationStartupActivity.ReconcileCurrentContracts => activities.ReconcileCurrentContractsAsync,
            ApplicationStartupActivity.StartMarketData => activities.StartMarketDataAsync,
            ApplicationStartupActivity.WarmHistoricalAnalytics => activities.WarmHistoricalAnalyticsAsync,
            ApplicationStartupActivity.StartRealtimeAnalytics => activities.StartRealtimeAnalyticsAsync,
            ApplicationStartupActivity.QualifyOperationalState => activities.QualifyOperationalStateAsync,
            _ => throw new ArgumentOutOfRangeException(nameof(activity), activity, "Unknown startup activity.")
        };

    /// <summary>Summarizes aggregate activity outcomes for the terminal lifecycle result.</summary>
    static string CreateSummary(
        ApplicationLifecycleState state,
        List<ApplicationStartupActivityResult> results) =>
        $"Application startup {state}. Activities={results.Count}; "
        + $"Satisfied={results.Count(result => result.IsSatisfied)}; "
        + $"Failed={results.Count(result => result.Outcome == ApplicationStartupActivityOutcome.Failed)}; "
        + $"Skipped={results.Count(result => result.Outcome == ApplicationStartupActivityOutcome.SkippedDependency)}.";

    /// <summary>Logs an activity result and writes best-effort status-console detail.</summary>
    static async ValueTask ReportResultAsync(
        IApplicationEventContext context,
        ApplicationStartupContext workflow,
        ApplicationStartupActivityResult result)
    {

        var diagnosticLogger = context.Logger;
        if (diagnosticLogger.IsEnabled(global::Microsoft.Extensions.Logging.LogLevel.Information))
        {
            global::TomasAI.IFM.Domain.Application.StorageMigrationDiagnosticLog.Write3(diagnosticLogger, null, result.Activity, result.Outcome, result.Required, workflow.ValueDate, workflow.CommandId, workflow.CorrelationId, result.Reason);
        }

        await ReportAsync(
            context.StatusConsoleWriter,
            context.Logger,
            $"Application startup: {result.Activity} => {result.Outcome}. {result.Reason}")
            .ConfigureAwait(false);
    }
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "This actor/service boundary records the exception and contains the failure according to its existing lifecycle or message contract.")]
    /// <summary>Writes a bounded best-effort informational status-console message.</summary>
    static async ValueTask ReportAsync(
            IStatusConsoleWriter writer,
            ILogger logger,
            string message)
    {
        Task? write = null;
        try
        {
            write = writer.WriteConsoleAsync(LogSourceType.System, message);
            await write.WaitAsync(StatusConsoleWriteTimeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            global::TomasAI.IFM.Domain.Application.ActorLifecycleDiagnosticLog.Write3(logger, null, StatusConsoleWriteTimeout);
            _ = ObserveLateConsoleWriteAsync(write!, logger);
        }
        catch (Exception exception)
        {
            global::TomasAI.IFM.Domain.Application.ActorLifecycleDiagnosticLog.Write4(logger, exception);
        }
    }
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "This actor/service boundary records the exception and contains the failure according to its existing lifecycle or message contract.")]
    /// <summary>Writes bounded best-effort failure detail to the status console.</summary>
    static async ValueTask ReportErrorAsync(
            IStatusConsoleWriter writer,
            ILogger logger,
            ApplicationStartupActivityResult result)
    {
        Task? write = null;
        try
        {
            write = writer.WriteConsoleAsync(
                LogSourceType.System,
                result.ErrorCode,
                $"Application startup: {result.Activity} => {result.Outcome}. {result.Reason}",
                nameof(ApplicationStartupActivity),
                result.Activity.ToString());
            await write.WaitAsync(StatusConsoleWriteTimeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            global::TomasAI.IFM.Domain.Application.ActorLifecycleDiagnosticLog.Write5(logger, null, StatusConsoleWriteTimeout);
            _ = ObserveLateConsoleWriteAsync(write!, logger);
        }
        catch (Exception exception)
        {
            global::TomasAI.IFM.Domain.Application.ActorLifecycleDiagnosticLog.Write6(logger, exception);
        }
    }
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "This actor/service boundary records the exception and contains the failure according to its existing lifecycle or message contract.")]
    /// <summary>Observes and logs a status-console write that outlived its wait timeout.</summary>
    static async Task ObserveLateConsoleWriteAsync(Task write, ILogger logger)
    {
        try
        {
            await write.ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            global::TomasAI.IFM.Domain.Application.ActorLifecycleDiagnosticLog.Write7(logger, exception);
        }
    }

    /// <summary>Publishes exactly one completed, degraded, or failed startup lifecycle event.</summary>
    static async ValueTask SendTerminalAsync(
        ApplicationStartupEvent @event,
        IApplicationEventContext context,
        ApplicationLifecycleState state,
        string summary)
    {
        if (state is ApplicationLifecycleState.Running or ApplicationLifecycleState.ScheduledStopped)
        {
            var completed = (ApplicationStartupCompleteEvent)@event
                .ToCompleteEvent<ApplicationStartupCompleteEvent, ApplicationEntityId>();
            await context.SendAsync<ApplicationStartupCompleteEvent, ApplicationEntityId>(completed)
                .ConfigureAwait(false);
            return;
        }

        if (state == ApplicationLifecycleState.Degraded)
        {
            var degraded = new ApplicationStartupDegradedEvent
            {
                Subject = new ActorSubject(
                    ActorType.Event,
                    ApplicationStartupDegradedEvent.Actor,
                    ApplicationStartupDegradedEvent.Verb,
                    @event.EntityId.Format()),
                EntityId = @event.EntityId,
                Id = @event.Id,
                EventId = @event.EventId,
                CommandId = @event.CommandId,
                AggregateId = @event.AggregateId,
                EventSource = nameof(ApplicationEventActor),
                ReceivedOn = @event.ReceivedOn,
                CreatedOn = context.TimeProvider.GetUtcNow().UtcDateTime,
                CreatedBy = @event.CreatedBy,
                Reason = summary
            };
            await context.SendAsync<ApplicationStartupDegradedEvent, ApplicationEntityId>(degraded)
                .ConfigureAwait(false);
            return;
        }

        var failed = new ApplicationStartupFailEvent
        {
            Subject = new ActorSubject(
                ActorType.Event,
                ApplicationStartupFailEvent.Actor,
                ApplicationStartupFailEvent.Verb,
                @event.EntityId.Format()),
            EntityId = @event.EntityId,
            Id = @event.Id,
            ErrorDate = context.TimeProvider.GetUtcNow().UtcDateTime,
            EventId = @event.EventId,
            CommandId = @event.CommandId,
            EventSource = nameof(ApplicationEventActor),
            ErrorMessage = summary,
            ErrorType = ErrorType.System,
            ErrorCode = ApplicationStartupEvent.ErrorCode,
            ReceivedOn = @event.ReceivedOn,
            AggregateId = @event.AggregateId
        };
        await context.SendAsync<ApplicationStartupFailEvent, ApplicationEntityId>(failed)
            .ConfigureAwait(false);
    }

    /// <summary>Limits untrusted status text to the configured maximum length.</summary>
    static string Bound(string? value)
    {
        const int maximumLength = 512;
        var text = string.IsNullOrWhiteSpace(value) ? "No detail supplied." : value.Trim();
        return text.Length <= maximumLength ? text : text[..maximumLength];
    }
}
