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
    IMarketSessionCalendar calendar, TimeProvider clock, IActorSupervisor supervisor, EsDailyDeploymentStore deployments, EsDailyPaperOwner? paper = null,
    IEsDailyDeploymentActivationGate? preparationGate = null)
{
    readonly System.Collections.Concurrent.ConcurrentDictionary<ParameterVersionRef, byte> preparedPermissions = new();
    static readonly TimeZoneInfo Eastern = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
    public async Task<EsDailySessionDefinition?> ResolveAsync(string account, int fund, int portfolio, string contract,
        DateOnly date, CancellationToken token, bool currentInput = false)
    {
        if (!ActorSystemBootstrap.For(supervisor).BusinessIsActive)
            throw new InvalidOperationException("ES_DAILY.APPLICATION_NOT_ACTIVE");
        var bundle=await ReadAssignedBundleAsync(EsDailyParameterScopeModel.Create(account,fund,portfolio),token).ConfigureAwait(false);
        if (bundle.Assignment is not { Enabled: true } assignment) return null;
        var root = bundle.Root;
        if(root is null||root.Reference!=assignment.Reference)throw new InvalidOperationException("ES_DAILY.EXACT_PUBLICATION_MISSING");
        if (root.Parameters is not EsDailyPortfolioParameterValue value) return null;
        var p = value.Value;
        if (!p.Enabled) return null;
        if (preparationGate is not null && await deployments.FindByPortfolioAsync(root.Reference,token) is {} preparing &&
            preparationGate.DeferActivation(preparing)) return null;
        if (p.AccountAlias != account || p.FundId != fund || p.PortfolioId != portfolio)
            throw new InvalidOperationException("ES_DAILY.ASSIGNED_OWNERSHIP_MISMATCH");
        var children = bundle.Children.ToList();
        var guardParameters = ((EsDailyMorningGuardParameterValue)children[^1].Parameters!).Value;
        if (guardParameters.ForecastMonth < new DateOnly(date.Year, date.Month, 1))
        {
            _ = EsDailyPublishedBundle.Validate(root, children, guardParameters.ForecastMonth, clock.GetUtcNow().UtcDateTime);
            await RenewMonthAsync(p, children, guardParameters, assignment.Revision, contract, date, token).ConfigureAwait(false);
            return await ResolveAsync(account, fund, portfolio, contract, date, token,currentInput).ConfigureAwait(false);
        }
        _ = EsDailyPublishedBundle.Validate(root, children, date, clock.GetUtcNow().UtcDateTime);
        var flatten=FlattenAt(calendar,date,children.Select(x=>x.Parameters).OfType<EsDailyStrategyParameterValue>().Select(x=>x.Value));
        var id = new EsDailySessionEntityId(root.Reference.SetId, date, contract, guardParameters.SourceLineage);
        var existing = await sessions.SessionAsync(id, token).ConfigureAwait(false);
        if (p.SingleActorExecution is { Enabled: true })
        {
            if (paper == null) throw new InvalidOperationException("ES_DAILY.PAPER_OWNER_REQUIRED");
            if (!currentInput || !EsDailyNativeRecovery.IsCurrentSession(date,clock,calendar))
            {
                if (existing is not null && existing.Activation.Portfolio == Neutral(root.Reference)) return existing;
                throw new InvalidOperationException("ES_DAILY.HISTORICAL_ACTIVATION_DENIED");
            }
            if (existing != null && existing.Activation.Portfolio != Neutral(root.Reference))
                throw new InvalidOperationException("ES_DAILY.ACTIVE_SESSION_ASSIGNMENT_CHANGED");
            if (existing == null || clock.GetUtcNow().UtcDateTime < existing.Activation.FlattenUtc || paper.SessionDate != null)
                await paper.EnsureAsync(bundle,id,At(date,new(9,30)),flatten,token);
            preparedPermissions.TryAdd(root.Reference,0);
        }
        if (existing is not null)
            return await ResolveExistingSessionAsync(existing, assignment, root.Reference, token).ConfigureAwait(false);
        await PrepareCurrentMarketPermissionsAsync(root.Reference, token).ConfigureAwait(false);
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
                throw new InvalidOperationException($"ES_DAILY.ACTIVATION_HISTORY_INCOMPLETE: missing qualified source evidence for {day:yyyy-MM-dd}");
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
                MorningBear = children.Select(v => v.Parameters).OfType<EsDailyStrategyParameterValue>().SingleOrDefault(v => v.Value.Kind == EsDailyStrategyKind.MorningBear)?.Value.MorningBear,
                CalendarVersion = "ES.Daily.ExchangeCalendar.v1", RthOpenUtc = At(date, new(9, 30)), FlattenUtc = flatten
            }
        };
        if (paper != null && currentInput && EsDailyNativeRecovery.IsCurrentSession(date,clock,calendar) && calendar.IsTradingDate(date) && p.SingleActorExecution is not { Enabled: true } &&
            await paper.EnsureAsync(bundle,id,command.Activation.RthOpenUtc,command.Activation.FlattenUtc,token,command))
            return await ResolveAsync(account,fund,portfolio,contract,date,token,currentInput);
        var reply = await actors.RequestAsync<ActivateEsDailySessionCommand, EsDailySessionEntityId>(command, token).ConfigureAwait(false);
        if (!reply.Success) throw new InvalidOperationException($"ES_DAILY.DAILY_ACTIVATION_REJECTED: {reply.ErrorMessage}");
        return await sessions.SessionAsync(id, token).ConfigureAwait(false)
            ?? throw new InvalidOperationException("ES_DAILY.DAILY_ACTIVATION_RECEIPT_MISSING");
    }

    async Task<EsDailySessionDefinition> ResolveExistingSessionAsync(EsDailySessionDefinition existing,
        ParameterAssignmentRevision assignment, ParameterVersionRef portfolio, CancellationToken token)
    {
        // Historical archive capture is completed evidence, never a competing
        // active assignment. A durable old input cannot publish profiles or reactivate.
        if (existing is { ArchiveImport: not null, Completed: true }) return existing;
        if (existing.Activation.AssignmentId != assignment.AssignmentId || existing.Activation.AssignmentRevision != assignment.Revision
            || existing.Activation.Portfolio != Neutral(portfolio))
            throw new InvalidOperationException("ES_DAILY.ACTIVE_SESSION_ASSIGNMENT_CHANGED");
        await PrepareCurrentMarketPermissionsAsync(portfolio, token).ConfigureAwait(false);
        return existing;
    }

    // This is business admission, after StartApplication: an explicit actor command
    // commits compatibility intent. Read-only verification and construction never publish.
    async Task PrepareCurrentMarketPermissionsAsync(ParameterVersionRef portfolio, CancellationToken token)
    {
        if (preparedPermissions.ContainsKey(portfolio)) return;
        var current = await deployments.FindByPortfolioAsync(portfolio, token).ConfigureAwait(false)
            ?? throw new InvalidOperationException("ES_DAILY.ASSIGNED_DEPLOYMENT_MISSING");
        if (current.Receipt.MarketPermissionVersion == 1 && !current.Receipt.MarketPermissionPreparationRequested)
        { preparedPermissions.TryAdd(portfolio, 0); return; }
        var command = new ResumeEsDailyDeploymentCommand
        {
            EntityId = current.Id, ExpectedRevision = current.Revision, PrepareMarketPermissions = true,
            CommandId = Identity($"market-permission-prepare-v1|{current.Id.Format()}|{current.Revision}"),
            Subject = new(ActorType.Command, ResumeEsDailyDeploymentCommand.Actor, ResumeEsDailyDeploymentCommand.Verb, current.Id.Format())
        };
        var reply = await actors.RequestAsync<ResumeEsDailyDeploymentCommand, EsDailyDeploymentId>(command, token).ConfigureAwait(false);
        if (!reply.Success) throw new InvalidOperationException($"ES_DAILY.MARKET_PERMISSION_PREPARATION_REJECTED: {reply.ErrorMessage}");
        var wait = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            var observed = await deployments.ReadAsync(current.Id, token).ConfigureAwait(false);
            if (observed?.Receipt.Portfolio != portfolio) throw new InvalidOperationException("ES_DAILY.MARKET_PERMISSION_PREPARATION_OWNER_CHANGED");
            if (observed.Receipt.MarketPermissionVersion == 1 && !observed.Receipt.MarketPermissionPreparationRequested)
            { preparedPermissions.TryAdd(portfolio, 0); return; }
            if (wait.Elapsed >= TimeSpan.FromSeconds(30)) throw new InvalidOperationException("ES_DAILY.MARKET_PERMISSION_PREPARATION_PENDING");
            await Task.Delay(100, token).ConfigureAwait(false);
        }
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
                    Strategies = children.Take(portfolio.Strategies.Length).Select(child => ((EsDailyStrategyParameterValue)child.Parameters!).Value).ToArray(),
                    Filter = ((EsDailyFailureFilterParameterValue)children[portfolio.Strategies.Length].Parameters!).Value,
                    GuardSetId = oldGuard.ParameterSetId, GuardVersion = oldGuard.Version + 1,
                    GuardCalculation = new() { EntityId = id.HistoryId, CommandId = Identity($"month-calibration|{deployment.Format()}"),
                        ExpectedRevision = history.Revision, ForecastMonth = month, ExpectedSessions = roster,
                        Subject = new(ActorType.Command, CalculateEsDailyGuardCommand.Actor, CalculateEsDailyGuardCommand.Verb, id.HistoryId.Format()) },
                    Activation = new() { SourceEpoch = Identity($"session-source|{id.Format()}"), RthOpenUtc = At(date, new(9, 30)),
                        FlattenUtc = FlattenAt(calendar,date,children.Select(x=>x.Parameters).OfType<EsDailyStrategyParameterValue>().Select(x=>x.Value)), CalendarVersion = "ES.Daily.ExchangeCalendar.v1" }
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

    /// <summary>Fresh owning query on every input; the existing business bundle validator retains lifecycle/month decisions.</summary>
    public async Task<AssignedEsDailyPublicationBundle> ReadAssignedBundleAsync(ParameterAssignmentScope scope,CancellationToken token)
    {
        var resolved = await parameters.AssignedEsDailyBundleAsync(scope, token).ConfigureAwait(false);
        if (!resolved.Success || resolved.Value is not { } bundle) throw new InvalidOperationException("ES_DAILY.ASSIGNMENT_OWNER_UNAVAILABLE");
        if(bundle.Failure!=AssignedEsDailyBundleFailure.None)
            throw new InvalidOperationException(bundle.Failure switch
            {
                AssignedEsDailyBundleFailure.AssignmentOwnerUnavailable=>"ES_DAILY.ASSIGNMENT_OWNER_UNAVAILABLE",
                AssignedEsDailyBundleFailure.ExactPublicationMissing=>"ES_DAILY.EXACT_PUBLICATION_MISSING",
                AssignedEsDailyBundleFailure.AssignedOwnershipMismatch=>"ES_DAILY.ASSIGNED_OWNERSHIP_MISMATCH",
                _=>"ES_DAILY.PARAMETER_OWNER_UNAVAILABLE"
            });
        if(bundle.Assignment is { } assigned&&assigned.Scope!=scope)throw new InvalidOperationException("ES_DAILY.ASSIGNED_OWNERSHIP_MISMATCH");
        if(bundle.Assignment is {Enabled:true} assignment&&(bundle.Root is null||bundle.Root.Reference!=assignment.Reference))
            throw new InvalidOperationException("ES_DAILY.EXACT_PUBLICATION_MISSING");
        return bundle;
    }
    static EsDailyParameterReference Neutral(ParameterVersionRef reference) => new(reference.SetId, reference.Version, reference.ComponentCode, reference.PayloadSha256);
    static Guid Identity(string value) => new(System.Security.Cryptography.SHA256.HashData(
        System.Text.Encoding.UTF8.GetBytes("ES.Daily.Coordinator.v1|" + value)).AsSpan(0, 16));
    static DateTime At(DateOnly date, TimeOnly time) => TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(time), Eastern);
    public static DateTime FlattenAt(IMarketSessionCalendar calendar, DateOnly date)
        => FlattenAt(calendar,date,EsDailyFlattenPolicy.CurrentRegularMinute);
    public static DateTime FlattenAt(IMarketSessionCalendar calendar,DateOnly date,IEnumerable<EsDailyStrategyParameterSet> strategies)
        =>FlattenAt(calendar,date,EsDailyFlattenPolicy.RequireRegularMinute(strategies));
    public static DateTime FlattenAt(IMarketSessionCalendar calendar,DateOnly date,int regularMinute)
    {
        var shortened=TimeZoneInfo.ConvertTime(calendar.GetSession(date).EndUtc,Eastern).TimeOfDay<new TimeSpan(16,0,0);
        var minute=EsDailyFlattenPolicy.Minute(shortened,regularMinute);
        return At(date,TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(minute)));
    }
}
