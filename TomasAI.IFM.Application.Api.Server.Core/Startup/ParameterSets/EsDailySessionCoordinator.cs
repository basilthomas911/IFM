using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.ParameterSets.Model;
using TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Resolves explicit assigned publications and activates each new session by its owning actor command.</summary>
public sealed class EsDailySessionCoordinator(IParameterSetsApi parameters, IActorService actors, EsDailySourceReadStore sessions,
    IMarketSessionCalendar calendar, TimeProvider clock, IActorSupervisor supervisor, EsDailyDeploymentStore deployments)
{
    static readonly TimeZoneInfo Eastern = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
    public async Task<EsDailySessionDefinition?> ResolveAsync(string account, int fund, int portfolio, string contract,
        DateOnly date, CancellationToken token)
    {
        if (!ActorSystemBootstrap.For(supervisor).BusinessIsActive)
            throw new InvalidOperationException("ES_DAILY.APPLICATION_NOT_ACTIVE");
        var assigned = await parameters.AssignmentAsync(EsDailyParameterScopeModel.Create(account, fund, portfolio), token).ConfigureAwait(false);
        if (!assigned.Success) throw new InvalidOperationException("ES_DAILY.ASSIGNMENT_OWNER_UNAVAILABLE");
        if (assigned.Value?.Assignment is not { Enabled: true } assignment) return null;
        var root = await VersionAsync(assignment.Reference, token).ConfigureAwait(false);
        if (root.Parameters is not EsDailyPortfolioParameterValue value) return null;
        var p = value.Value;
        if (!p.Enabled) return null;
        if (p.AccountAlias != account || p.FundId != fund || p.PortfolioId != portfolio)
            throw new InvalidOperationException("ES_DAILY.ASSIGNED_OWNERSHIP_MISMATCH");
        var children = new List<ParameterSetVersion>();
        foreach (var reference in p.Strategies.Concat([p.Filter!, p.Guard!]))
            children.Add(await VersionAsync(reference, token).ConfigureAwait(false));
        var guardParameters = ((EsDailyMorningGuardParameterValue)children[^1].Parameters!).Value;
        if (guardParameters.ForecastMonth < new DateOnly(date.Year, date.Month, 1))
        {
            _ = EsDailyPublishedBundle.Validate(root, children, guardParameters.ForecastMonth, clock.GetUtcNow().UtcDateTime);
            await RenewMonthAsync(p, children, guardParameters, assignment.Revision, contract, date, token).ConfigureAwait(false);
            return await ResolveAsync(account, fund, portfolio, contract, date, token).ConfigureAwait(false);
        }
        _ = EsDailyPublishedBundle.Validate(root, children, date, clock.GetUtcNow().UtcDateTime);
        var id = new EsDailySessionEntityId(root.Reference.SetId, date, contract, guardParameters.SourceLineage);
        var existing = await sessions.SessionAsync(id, token).ConfigureAwait(false);
        if (existing is not null)
        {
            // Historical archive capture is completed evidence, never a competing
            // active assignment. A durable old input can be acknowledged without
            // reactivating that date or blocking the next live session.
            if (existing is { ArchiveImport: not null, Completed: true }) return existing;
            if (existing.Activation.AssignmentId != assignment.AssignmentId || existing.Activation.AssignmentRevision != assignment.Revision
                || existing.Activation.Portfolio != Neutral(root.Reference))
                throw new InvalidOperationException("ES_DAILY.ACTIVE_SESSION_ASSIGNMENT_CHANGED");
            return existing;
        }
        var history = await sessions.HistorySnapshotAsync(id.HistoryId, token).ConfigureAwait(false)
            ?? throw new InvalidOperationException("ES_DAILY.ACTIVATION_HISTORY_MISSING");
        var guard = await sessions.GuardSnapshotAsync(id.HistoryId, guardParameters.CalculationEventId, token).ConfigureAwait(false)
            ?? throw new InvalidOperationException("ES_DAILY.GUARD_CALCULATION_RECEIPT_MISSING");
        var prior = new List<DateOnly>();
        var first = history.Definition.Sessions.Where(row => row.SourceResolution == "RawTrades.v1")
            .Select(row => row.Date).DefaultIfEmpty(date).Min();
        for (var day = date.AddDays(-1); day >= first && prior.Count < 5; day = day.AddDays(-1))
        {
            if (!calendar.IsTradingDate(day)) continue;
            var session = history.Definition.Sessions.SingleOrDefault(row => row.Date == day);
            if (session is null || session.Eligible && session.SourceResolution != "RawTrades.v1")
                throw new InvalidOperationException("ES_DAILY.ACTIVATION_HISTORY_INCOMPLETE");
            if (session.Eligible) prior.Add(day);
        }
        var command = new ActivateEsDailySessionCommand
        {
            EntityId = id, CommandId = Identity($"daily-activation|{id.Format()}|{assignment.AssignmentId:N}"),
            Subject = new(ActorType.Command, ActivateEsDailySessionCommand.Actor, ActivateEsDailySessionCommand.Verb, id.Format()),
            Activation = new()
            {
                SourceEpoch = Identity($"session-source|{id.Format()}"),
                Portfolio = Neutral(root.Reference), Guard = guard with { Reference = Neutral(p.Guard!) },
                History = TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History.EsDailyPressureHistoryContext.Select(history.Definition, prior),
                PressureHistoryOnly = true, HistorySnapshotEventLogId = history.EventLogId, HistorySnapshotStreamVersion = history.StreamVersion,
                PriorEligibleSessions = prior.Order().ToArray(), AccountAlias = account, FundId = fund, PortfolioId = portfolio,
                AssignmentId = assignment.AssignmentId, AssignmentRevision = assignment.Revision,
                CalendarVersion = "ES.Daily.ExchangeCalendar.v1", RthOpenUtc = At(date, new(9, 30)), FlattenUtc = FlattenAt(calendar, date)
            }
        };
        var reply = await actors.RequestAsync<ActivateEsDailySessionCommand, EsDailySessionEntityId>(command, token).ConfigureAwait(false);
        if (!reply.Success) throw new InvalidOperationException($"ES_DAILY.DAILY_ACTIVATION_REJECTED: {reply.ErrorMessage}");
        return await sessions.SessionAsync(id, token).ConfigureAwait(false)
            ?? throw new InvalidOperationException("ES_DAILY.DAILY_ACTIVATION_RECEIPT_MISSING");
    }

    async Task RenewMonthAsync(EsDailyPortfolioParameterSet portfolio, IReadOnlyList<ParameterSetVersion> children,
        EsDailyMorningGuardParameterSet oldGuard, long assignmentRevision, string contract, DateOnly date, CancellationToken token)
    {
        var month = new DateOnly(date.Year, date.Month, 1);
        var deployment = new EsDailyDeploymentId(Identity($"month|{portfolio.ParameterSetId:N}|{month:yyyy-MM}"));
        var current = await deployments.ReadAsync(deployment, token).ConfigureAwait(false);
        if (current is null)
        {
            var id = new EsDailySessionEntityId(portfolio.ParameterSetId, date, contract, oldGuard.SourceLineage);
            var history = await sessions.HistoryAsync(id.HistoryId, token).ConfigureAwait(false)
                ?? throw new InvalidOperationException("ES_DAILY.MONTHLY_HISTORY_MISSING");
            var roster = Enumerable.Range(0, month.DayNumber - month.AddMonths(-6).DayNumber)
                .Select(offset => month.AddMonths(-6).AddDays(offset)).Where(calendar.IsTradingDate).ToArray();
            if (roster.Any(day => !history.Sessions.Any(session => session.Date == day)))
                throw new InvalidOperationException("ES_DAILY.MONTHLY_HISTORY_INCOMPLETE");
            var request = new BeginEsDailyDeploymentCommand
            {
                EntityId = deployment, CommandId = Identity($"month-begin|{deployment.Format()}"),
                Subject = new(ActorType.Command, BeginEsDailyDeploymentCommand.Actor, BeginEsDailyDeploymentCommand.Verb, deployment.Format()),
                Request = new()
                {
                    SessionId = id, Portfolio = portfolio with { Version = portfolio.Version + 1 }, ExpectedAssignmentRevision = assignmentRevision,
                    Strategies = children.Take(3).Select(child => ((EsDailyStrategyParameterValue)child.Parameters!).Value).ToArray(),
                    Filter = ((EsDailyFailureFilterParameterValue)children[3].Parameters!).Value,
                    GuardSetId = oldGuard.ParameterSetId, GuardVersion = oldGuard.Version + 1,
                    GuardCalculation = new() { EntityId = id.HistoryId, CommandId = Identity($"month-calibration|{deployment.Format()}"),
                        ExpectedRevision = history.Revision, ForecastMonth = month, ExpectedSessions = roster,
                        Subject = new(ActorType.Command, CalculateEsDailyGuardCommand.Actor, CalculateEsDailyGuardCommand.Verb, id.HistoryId.Format()) },
                    Activation = new() { SourceEpoch = Identity($"session-source|{id.Format()}"), RthOpenUtc = At(date, new(9, 30)),
                        FlattenUtc = FlattenAt(calendar, date), CalendarVersion = "ES.Daily.ExchangeCalendar.v1" }
                }
            };
            var reply = await actors.RequestAsync<BeginEsDailyDeploymentCommand, EsDailyDeploymentId>(request, token).ConfigureAwait(false);
            if (!reply.Success) throw new InvalidOperationException($"ES_DAILY.MONTHLY_DEPLOYMENT_REJECTED: {reply.ErrorMessage}");
        }
        else if (current.Receipt.Phase != EsDailyDeploymentPhase.Activated)
        {
            var resume = new ResumeEsDailyDeploymentCommand { EntityId = deployment, ExpectedRevision = current.Revision,
                CommandId = Identity($"month-resume|{deployment.Format()}|{current.Revision}"),
                Subject = new(ActorType.Command, ResumeEsDailyDeploymentCommand.Actor, ResumeEsDailyDeploymentCommand.Verb, deployment.Format()) };
            var reply = await actors.RequestAsync<ResumeEsDailyDeploymentCommand, EsDailyDeploymentId>(resume, token).ConfigureAwait(false);
            if (!reply.Success) throw new InvalidOperationException($"ES_DAILY.MONTHLY_RESUME_REJECTED: {reply.ErrorMessage}");
        }
        else if (current.Receipt.AssignmentRevision != assignmentRevision)
            throw new InvalidOperationException("ES_DAILY.MONTHLY_ASSIGNMENT_CHANGED");
        var wait = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            if ((await deployments.ReadAsync(deployment, token).ConfigureAwait(false))?.Receipt.Phase == EsDailyDeploymentPhase.Activated) return;
            if (wait.Elapsed >= TimeSpan.FromSeconds(30)) throw new InvalidOperationException("ES_DAILY.MONTHLY_DEPLOYMENT_PENDING");
            await Task.Delay(100, token).ConfigureAwait(false);
        }
    }

    async Task<ParameterSetVersion> VersionAsync(ParameterVersionRef reference, CancellationToken token)
    {
        var result = await parameters.StateAsync(reference.SetId, token).ConfigureAwait(false);
        return result.Success ? result.Value?.Versions.SingleOrDefault(row => row.Reference == reference)
            ?? throw new InvalidOperationException("ES_DAILY.EXACT_PUBLICATION_MISSING")
            : throw new InvalidOperationException("ES_DAILY.PARAMETER_OWNER_UNAVAILABLE");
    }
    static EsDailyParameterReference Neutral(ParameterVersionRef reference) => new(reference.SetId, reference.Version, reference.ComponentCode, reference.PayloadSha256);
    static Guid Identity(string value) => new(System.Security.Cryptography.SHA256.HashData(
        System.Text.Encoding.UTF8.GetBytes("ES.Daily.Coordinator.v1|" + value)).AsSpan(0, 16));
    static DateTime At(DateOnly date, TimeOnly time) => TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(time), Eastern);
    public static DateTime FlattenAt(IMarketSessionCalendar calendar, DateOnly date)
        => At(date, TimeZoneInfo.ConvertTime(calendar.GetSession(date).EndUtc, Eastern).TimeOfDay < new TimeSpan(16, 0, 0) ? new(12, 45) : new(15, 55));
}
