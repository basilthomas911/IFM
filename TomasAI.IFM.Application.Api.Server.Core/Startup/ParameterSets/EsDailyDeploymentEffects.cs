using MessagePack;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Idempotent owner operations for the committed deployment saga. No constructor/startup side effects.</summary>
public sealed class EsDailyDeploymentEffects(IParameterSetsApi parameters, IActorService actors,
    IEventSourceActorDbContext source, EsDailySourceReadStore sessions, IMarketSessionCalendar calendar, IEsDailySessionAdmission admission,
    EsDailyExecutionCatalogPublisher? executionCatalog = null, ILogger<EsDailyDeploymentEffects>? logger = null,
    IEsDailyDeploymentActivationGate? activationGate = null, IHostEnvironment? environment = null, IEsDailyPreparedDeploymentScope? preparedScope = null)
    : IEsDailyDeploymentEffects
{
    // Retain the exact published constructor for already compiled replay/operator consumers.
    public EsDailyDeploymentEffects(IParameterSetsApi parameters, IActorService actors,
        IEventSourceActorDbContext source, EsDailySourceReadStore sessions, IMarketSessionCalendar calendar, IEsDailySessionAdmission admission,
        EsDailyExecutionCatalogPublisher? executionCatalog, ILogger<EsDailyDeploymentEffects>? logger,
        IEsDailyDeploymentActivationGate? activationGate)
        : this(parameters, actors, source, sessions, calendar, admission, executionCatalog, logger, activationGate, null) { }

    // Preserve the existing ten-argument binary constructor.
    public EsDailyDeploymentEffects(IParameterSetsApi parameters,IActorService actors,IEventSourceActorDbContext source,EsDailySourceReadStore sessions,IMarketSessionCalendar calendar,IEsDailySessionAdmission admission,EsDailyExecutionCatalogPublisher? executionCatalog,ILogger<EsDailyDeploymentEffects>? logger,IEsDailyDeploymentActivationGate? activationGate,IHostEnvironment? environment)
        :this(parameters,actors,source,sessions,calendar,admission,executionCatalog,logger,activationGate,environment,null){}
    public void DemandPreparedConfiguration(EsDailyDeploymentRequest request)
    {
        if(request.PreparedConfiguration is null)return;
        EsDailyDeploymentCommands.ValidatePrepared(request);
        if(environment?.IsEnvironment("Backtesting")!=true||preparedScope is null)throw new InvalidOperationException("ES_DAILY.PREPARED_DEPLOYMENT.NOT_ADMITTED");
        preparedScope.RequireCurrent(request);
    }
    public bool DeferActivation(EsDailyDeploymentDefinition current) => current.Request.PreparedConfiguration is not null || activationGate?.DeferActivation(current) == true
        || EsDailyDevelopmentPreparationGate.ReadAndShouldDefer(environment, current);
    public async Task<EsDailyDeploymentReceipt> StepAsync(EsDailyDeploymentDefinition current, CancellationToken token)
    {
        var r = current.Request; var receipt = current.Receipt;
        DemandPreparedConfiguration(r);
        if (receipt.MarketPermissionPreparationRequested)
        {
            if (receipt.Phase < EsDailyDeploymentPhase.PortfolioPublished || receipt.Portfolio is null
                || !await PublishedAsync(receipt.Portfolio, ParameterSetValue.From(Root(r, receipt.Children)), token).ConfigureAwait(false))
                throw new InvalidOperationException("ES_DAILY.MARKET_PERMISSION_PREPARATION_ROOT_MISMATCH");
            await (executionCatalog ?? throw new InvalidOperationException("ES_DAILY.EXECUTION_PUBLISHER_REQUIRED"))
                .PublishMarketPermissionsAsync(current, receipt.Portfolio, token).ConfigureAwait(false);
            if (!await VerifyMarketPermissionPreparationAsync(current, token).ConfigureAwait(false))
                throw new InvalidOperationException("ES_DAILY.MARKET_PERMISSION_PREPARATION_NOT_VERIFIED");
            return receipt with { MarketPermissionPreparationRequested = false, MarketPermissionVersion = 1 };
        }
        switch (receipt.Phase)
        {
            case EsDailyDeploymentPhase.Requested:
                if(r.PreparedConfiguration is {} prepared)return await PublishChildrenAsync(current,await PreparedGuardAsync(current,token).ConfigureAwait(false),token).ConfigureAwait(false);
                var calculation = r.GuardCalculation;
                var expected = Enumerable.Range(0, calculation.ForecastMonth.DayNumber - calculation.ForecastMonth.AddMonths(-6).DayNumber)
                    .Select(offset => calculation.ForecastMonth.AddMonths(-6).AddDays(offset)).Where(calendar.IsTradingDate).ToArray();
                if (!expected.SequenceEqual(calculation.ExpectedSessions)) throw new InvalidOperationException("ES_DAILY.DEPLOYMENT_CALENDAR_ROSTER_REQUIRED");
                Require(await actors.RequestAsync<CalculateEsDailyGuardCommand, EsDailyHistoryEntityId>(calculation, token).ConfigureAwait(false));
                return receipt with { Phase = EsDailyDeploymentPhase.GuardCalculated, Guard = await GuardAsync(r, token).ConfigureAwait(false) };
            case EsDailyDeploymentPhase.GuardCalculated:
                return await PublishChildrenAsync(current,GuardParameters(r,receipt.Guard!),token).ConfigureAwait(false);
            case EsDailyDeploymentPhase.ChildrenPublished:
                var portfolio = Root(r, receipt.Children);
                var publishedPortfolio = await PublishAsync(current.Id, ParameterSetValue.From(portfolio), token).ConfigureAwait(false);
                if (r.Strategies.Any(strategy => strategy.Workflow is not null))
                    await (executionCatalog ?? throw new InvalidOperationException("ES_DAILY.EXECUTION_PUBLISHER_REQUIRED"))
                        .PublishMarketPermissionsAsync(current, publishedPortfolio, token).ConfigureAwait(false);
                return receipt with { Phase = EsDailyDeploymentPhase.PortfolioPublished,
                    Portfolio = publishedPortfolio, MarketPermissionVersion = 1 };
            case EsDailyDeploymentPhase.PortfolioPublished:
                var scope = Scope(r);
                var assignment = await parameters.AssignmentAsync(scope, token).ConfigureAwait(false);
                if (!assignment.Success || assignment.Value is null) throw new InvalidOperationException("ES_DAILY.ASSIGNMENT_OWNER_UNAVAILABLE");
                if (assignment.Value.Assignment?.Reference != receipt.Portfolio || assignment.Value.Assignment.Enabled != true)
                {
                    if (assignment.Value.Revision != r.ExpectedAssignmentRevision) throw new InvalidOperationException("ES_DAILY.DEPLOYMENT_ASSIGNMENT_CONFLICT");
                    Require(await parameters.AssignAsync(new()
                    {
                        CommandId = EsDailyDeploymentCommands.Operation(current.Id, "assign"), EntityId = new(EsDailyParameterScopeModel.AssignmentId(scope)),
                        Scope = scope, Reference = receipt.Portfolio!, ExpectedRevision = r.ExpectedAssignmentRevision
                    }, token).ConfigureAwait(false));
                    var assignmentWait = System.Diagnostics.Stopwatch.StartNew();
                    do
                    {
                        assignment = await parameters.AssignmentAsync(scope, token).ConfigureAwait(false);
                        if (assignment.Success && assignment.Value?.Assignment is { Enabled: true } observed && observed.Reference == receipt.Portfolio) break;
                        if (assignmentWait.Elapsed >= TimeSpan.FromSeconds(20)) throw new InvalidOperationException("ES_DAILY.ASSIGNMENT_PROJECTION_PENDING");
                        await Task.Delay(50, token).ConfigureAwait(false);
                    } while (true);
                }
                var applied = assignment.Value!.Assignment!;
                var assignedReceipt = receipt with { Phase = EsDailyDeploymentPhase.Assigned, AssignmentId = applied.AssignmentId, AssignmentRevision = applied.Revision };
                if(r.PreparedConfiguration is not null)return assignedReceipt;
                var preparedActivation = await ActivationAsync(current with { Receipt = assignedReceipt }, token).ConfigureAwait(false);
                return assignedReceipt with { Activation = preparedActivation.Activation };
            case EsDailyDeploymentPhase.Assigned:
                if(r.PreparedConfiguration is not null)throw new InvalidOperationException("ES_DAILY.PREPARED_DEPLOYMENT.NO_ACTIVATION");
                var command = await ActivationAsync(current, token).ConfigureAwait(false);
                Require(await actors.RequestAsync<ActivateEsDailySessionCommand, EsDailySessionEntityId>(command, token).ConfigureAwait(false));
                var active = await sessions.SessionAsync(r.SessionId, token).ConfigureAwait(false)
                    ?? throw new InvalidOperationException("ES_DAILY.ACTIVATION_RECEIPT_MISSING");
                return receipt with { Phase = EsDailyDeploymentPhase.Activated, SessionRevision = active.Revision };
            default: throw new InvalidOperationException("ES_DAILY.DEPLOYMENT_ALREADY_COMPLETE");
        }
    }

    /// <summary>Read-only check of exact root/profile publication; historical activation freshness is deliberately not reinterpreted.</summary>
    public async Task<bool> VerifyMarketPermissionPreparationAsync(EsDailyDeploymentDefinition current, CancellationToken token)
    {
        var receipt = current.Receipt;
        DemandPreparedConfiguration(current.Request);
        return receipt.Phase >= EsDailyDeploymentPhase.PortfolioPublished && receipt.Portfolio is not null
            && receipt.Children.Length == current.Request.Strategies.Length + 2
            && await PublishedAsync(receipt.Portfolio, ParameterSetValue.From(Root(current.Request, receipt.Children)), token).ConfigureAwait(false)
            && executionCatalog is not null
            && await executionCatalog.VerifyMarketPermissionsAsync(current, receipt.Portfolio, token).ConfigureAwait(false);
    }

    public async Task<bool> VerifyAsync(EsDailyDeploymentDefinition current, EsDailyDeploymentReceipt receipt, CancellationToken token)
    {
        DemandPreparedConfiguration(current.Request);
        var prepared=current.Request.PreparedConfiguration;
        if(prepared is null){if(receipt.Guard is null||!Equal(receipt.Guard,await GuardAsync(current.Request,token).ConfigureAwait(false)))return false;}
        else if(receipt.Guard is not null||receipt.Activation is not null||receipt.Phase is not (EsDailyDeploymentPhase.ChildrenPublished or EsDailyDeploymentPhase.PortfolioPublished or EsDailyDeploymentPhase.Assigned))return false;
        if (receipt.Phase >= EsDailyDeploymentPhase.ChildrenPublished)
        {
            if (receipt.Children.Length != current.Request.Strategies.Length + 2) return false;
            ParameterSetValue[] values = [.. current.Request.Strategies.OrderBy(value => value.Kind).Select(ParameterSetValue.From),
                ParameterSetValue.From(current.Request.Filter), ParameterSetValue.From(prepared is not null ? await PreparedGuardAsync(current,token).ConfigureAwait(false) : GuardParameters(current.Request, receipt.Guard!))];
            for (var index = 0; index < values.Length; index++)
                if (!await PublishedAsync(receipt.Children[index], values[index], token).ConfigureAwait(false)) return false;
        }
        if (receipt.Phase >= EsDailyDeploymentPhase.PortfolioPublished
            && (receipt.Portfolio is null || !await PublishedAsync(receipt.Portfolio, ParameterSetValue.From(Root(current.Request, receipt.Children)), token).ConfigureAwait(false))) return false;
        if (receipt.Phase >= EsDailyDeploymentPhase.PortfolioPublished && current.Request.Strategies.Any(strategy => strategy.Workflow is not null)
            && (executionCatalog is null || !await executionCatalog.VerifyMarketPermissionsAsync(current, receipt.Portfolio!, token).ConfigureAwait(false))) return false;
        if (receipt.Phase >= EsDailyDeploymentPhase.Assigned)
        {
            var assigned = await parameters.AssignmentAsync(Scope(current.Request), token).ConfigureAwait(false);
            if (assigned.Value?.Assignment is not { Enabled: true } value || value.AssignmentId != receipt.AssignmentId
                || value.Revision != receipt.AssignmentRevision || value.Reference != receipt.Portfolio) return false;
            if(prepared is not null)return true;
            if (receipt.Activation is null) return false;
            var rejection = await admission.ActivationRejectionAsync(
                await ActivationAsync(current with { Receipt = receipt }, token).ConfigureAwait(false), token).ConfigureAwait(false);
            if (rejection is not null)
            {
                logger?.LogWarning("ES/Daily deployment {Deployment} owner receipt rejected at {Phase}: {Reason}", current.Id, receipt.Phase, rejection);
                return false;
            }
        }
        if (receipt.Phase == EsDailyDeploymentPhase.Activated)
        {
            var expected = await ActivationAsync(current with { Receipt = receipt }, token).ConfigureAwait(false);
            var actual = await sessions.SessionAsync(current.Request.SessionId, token).ConfigureAwait(false);
            if (actual is null || actual.Revision < receipt.SessionRevision || !Equal(actual.Activation, expected.Activation)) return false;
        }
        return true;
    }

    // The legacy field name identifies the actual prepared Begin checkpoint in this
    // explicitly tagged mode; it never claims an EsDailyGuardCalibratedEvent.
    async Task<EsDailyMorningGuardParameterSet> PreparedGuardAsync(EsDailyDeploymentDefinition current,CancellationToken token)
    {
        var begin=current.Operations.First();
        var rows=await source.FindAggregateEventsAsync($"Command.{BeginEsDailyDeploymentCommand.Actor}.{current.Id.Format()}",begin.CommandId,token).ConfigureAwait(false);
        var facts=rows.Select(r=>r.ToDomainEvent()).OfType<EsDailyDeploymentStateSnapshottedEvent>().Where(f=>f.CommandId==begin.CommandId&&f.EntityId==current.Id&&f.Definition.Revision==1).ToArray();
        if(facts.Length!=1||facts[0].Id!=EsDailyDeploymentCommands.Operation(current.Id,$"checkpoint/{begin.CommandId:N}")||EsDailyDeploymentCommands.RequestHash(facts[0].Definition.Request)!=EsDailyDeploymentCommands.RequestHash(current.Request))
            throw new InvalidOperationException("ES_DAILY.PREPARED_DEPLOYMENT.ORIGINAL_BEGIN_REQUIRED");
        return current.Request.PreparedConfiguration!.Guard with{CalculationEventId=facts[0].Id};
    }
    async Task<EsDailyDeploymentReceipt> PublishChildrenAsync(EsDailyDeploymentDefinition current,EsDailyMorningGuardParameterSet guard,CancellationToken token)
    {
        var r=current.Request;
        if(r.PublishExecutionCatalog)await (executionCatalog??throw new InvalidOperationException("ES_DAILY.EXECUTION_PUBLISHER_REQUIRED")).PublishAsync(current,token).ConfigureAwait(false);
        var children=new List<ParameterVersionRef>();
        foreach(var strategy in r.Strategies.OrderBy(value=>value.Kind))children.Add(await PublishAsync(current.Id,ParameterSetValue.From(strategy),token).ConfigureAwait(false));
        children.Add(await PublishAsync(current.Id,ParameterSetValue.From(r.Filter),token).ConfigureAwait(false));
        children.Add(await PublishAsync(current.Id,ParameterSetValue.From(guard),token).ConfigureAwait(false));
        return current.Receipt with{Phase=EsDailyDeploymentPhase.ChildrenPublished,Children=children.ToArray()};
    }
    async Task<EsDailyGuardSnapshot> GuardAsync(EsDailyDeploymentRequest request, CancellationToken token)
    {
        var rows = await source.FindAggregateEventsAsync(request.GuardCalculation.StreamId, request.GuardCalculation.CommandId, token).ConfigureAwait(false);
        var row = rows.SingleOrDefault(value => value.ToDomainEvent() is EsDailyGuardCalibratedEvent)
            ?? throw new InvalidOperationException("ES_DAILY.GUARD_CALCULATION_RECEIPT_MISSING");
        var fact = (EsDailyGuardCalibratedEvent)row.ToDomainEvent()!;
        if (fact.EntityId != request.SessionId.HistoryId || fact.Calibration.Guard.ForecastMonth != request.GuardCalculation.ForecastMonth
            || !fact.Calibration.ExpectedSessions.SequenceEqual(request.GuardCalculation.ExpectedSessions))
            throw new InvalidOperationException("ES_DAILY.GUARD_CALCULATION_RECEIPT_CONFLICT");
        return fact.Calibration.Guard with { CalculationEventLogId = row.EventVersion };
    }

    async Task<ActivateEsDailySessionCommand> ActivationAsync(EsDailyDeploymentDefinition current, CancellationToken token)
    {
        var r = current.Request; var receipt = current.Receipt;
        if (receipt.Activation is { } pinned)
            return new() { CommandId = EsDailyDeploymentCommands.Operation(current.Id, "activate"), EntityId = r.SessionId, Activation = pinned,
                Subject = new(ActorType.Command, ActivateEsDailySessionCommand.Actor, ActivateEsDailySessionCommand.Verb, r.SessionId.Format()) };
        var history = await sessions.HistorySnapshotAsync(r.SessionId.HistoryId, token).ConfigureAwait(false)
            ?? throw new InvalidOperationException("ES_DAILY.ACTIVATION_HISTORY_MISSING");
        var resolution = r.Activation.SourceResolution;
        var first = history.Definition.Sessions.Where(value => value.SourceResolution == resolution).Select(value => value.Date).DefaultIfEmpty(r.SessionId.Date).Min();
        var roster = new List<DateOnly>();
        for (var day = r.SessionId.Date.AddDays(-1); day >= first && roster.Count < 5; day = day.AddDays(-1))
        {
            if (!calendar.IsTradingDate(day)) continue;
            var session = history.Definition.Sessions.SingleOrDefault(value => value.Date == day);
            if (session is null || session.Eligible && session.SourceResolution != resolution) throw new InvalidOperationException("ES_DAILY.ACTIVATION_HISTORY_INCOMPLETE");
            if (session.Eligible) roster.Add(day);
        }
        var activation = r.Activation with
        {
            Portfolio = Neutral(receipt.Portfolio!), Guard = receipt.Guard! with { Reference = Neutral(receipt.Children[^1]) },
            History = TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.History.EsDailyPressureHistoryContext.Select(history.Definition, roster),
            PressureHistoryOnly = true, HistorySnapshotEventLogId = history.EventLogId, HistorySnapshotStreamVersion = history.StreamVersion,
            PriorEligibleSessions = roster.Order().ToArray(), AssignmentId = receipt.AssignmentId, AssignmentRevision = receipt.AssignmentRevision,
            MorningBear = r.Strategies.SingleOrDefault(v => v.Kind == EsDailyStrategyKind.MorningBear)?.MorningBear,
            AccountAlias = r.Portfolio.AccountAlias, FundId = r.Portfolio.FundId, PortfolioId = r.Portfolio.PortfolioId
        };
        return new() { CommandId = EsDailyDeploymentCommands.Operation(current.Id, "activate"), EntityId = r.SessionId, Activation = activation,
            Subject = new(ActorType.Command, ActivateEsDailySessionCommand.Actor, ActivateEsDailySessionCommand.Verb, r.SessionId.Format()) };
    }

    internal async Task<ParameterVersionRef> PublishExecutionAsync(EsDailyDeploymentDefinition deployment,
        EsDailyPortfolioParameterSet profile, DateTime open, CancellationToken token)
    {
        if(preparedScope is IEsDailyPreparedExecutionPublicationScope cleanSeed)
        {
            if(environment?.IsEnvironment("Backtesting")!=true)throw new InvalidOperationException("ES_DAILY.PREPARED_DEPLOYMENT.NOT_ADMITTED");
            cleanSeed.RequireExecutionPublication(deployment,profile);
        }
        else DemandPreparedConfiguration(deployment.Request);
        var result = await PublishAsync(deployment.Id,ParameterSetValue.From(profile),token);
        var qualified = deployment with { Request = deployment.Request with {
            Activation = deployment.Request.Activation with { RthOpenUtc = open } } };
        if (executionCatalog == null) throw new InvalidOperationException("ES_DAILY.CATALOG_REQUIRED");
        await executionCatalog.PublishMarketPermissionsAsync(qualified,result,token);
        if (!await executionCatalog.VerifyMarketPermissionsAsync(qualified,result,token))
            throw new InvalidOperationException("ES_DAILY.INVALID_PERMISSIONS");
        return result;
    }

    async Task<ParameterVersionRef> PublishAsync(EsDailyDeploymentId deployment, ParameterSetValue value, CancellationToken token)
    {
        var state = await StateAsync(value.SetId, token).ConfigureAwait(false);
        var version = state.Versions.SingleOrDefault(candidate => candidate.Reference.Version == value.Version);
        if (version is null)
        {
            if (state.Versions.Select(candidate => candidate.Reference.Version).DefaultIfEmpty(0).Max() + 1 != value.Version)
                throw new InvalidOperationException("ES_DAILY.PUBLICATION_VERSION_CONFLICT");
            var id = EsDailyDeploymentCommands.Operation(deployment, $"draft/{value.SetId:N}/{value.Version}");
            if (state.Versions.Length == 0)
                Require(await parameters.CreateAsync(new() { CommandId = id, EntityId = new(value.SetId), ExpectedRevision = state.Revision,
                    ComponentCode = value.ComponentCode, SchemaVersion = value.SchemaVersion, Name = value.ComponentCode, Parameters = value }, token).ConfigureAwait(false));
            else
                Require(await parameters.SaveAsync(new() { CommandId = id, EntityId = new(value.SetId), ExpectedRevision = state.Revision,
                    ComponentCode = value.ComponentCode, SchemaVersion = value.SchemaVersion, Name = value.ComponentCode, Parameters = value }, token).ConfigureAwait(false));
            state = await WaitForVersionAsync(value, ParameterVersionStatus.Draft, token).ConfigureAwait(false);
            version = state.Versions.Single(candidate => candidate.Reference.Version == value.Version);
        }
        if (version.Reference.PayloadSha256 != ParameterValueCodec.Hash(value) || version.Status == ParameterVersionStatus.Retired)
            throw new InvalidOperationException("ES_DAILY.PUBLICATION_IMMUTABLE_VALUE_CONFLICT");
        if (version.Status != ParameterVersionStatus.Published)
            Require(await parameters.PublishAsync(new() { CommandId = EsDailyDeploymentCommands.Operation(deployment, $"publish/{value.SetId:N}/{value.Version}"),
                EntityId = new(value.SetId), ExpectedRevision = state.Revision, Version = value.Version,
                ComponentCode = value.ComponentCode, SchemaVersion = value.SchemaVersion }, token).ConfigureAwait(false));
        _ = await WaitForVersionAsync(value, ParameterVersionStatus.Published, token).ConfigureAwait(false);
        if (!await PublishedAsync(version.Reference, value, token).ConfigureAwait(false)) throw new InvalidOperationException("ES_DAILY.PUBLICATION_RECEIPT_MISSING");
        return version.Reference;
    }
    async Task<ParameterSetSnapshot> StateAsync(Guid id, CancellationToken token)
    {
        var state = await parameters.StateAsync(id, token).ConfigureAwait(false);
        return state.Success && state.Value is not null ? state.Value : throw new InvalidOperationException(
            $"ES_DAILY.PARAMETER_OWNER_UNAVAILABLE: {state.ErrorCode}: {state.ErrorMessage}");
    }
    async Task<ParameterSetSnapshot> WaitForVersionAsync(ParameterSetValue value, ParameterVersionStatus status, CancellationToken token)
    {
        var wait = System.Diagnostics.Stopwatch.StartNew();
        var hash = ParameterValueCodec.Hash(value);
        do
        {
            var state = await StateAsync(value.SetId, token).ConfigureAwait(false);
            var version = state.Versions.SingleOrDefault(candidate => candidate.Reference.Version == value.Version);
            if (version is not null)
            {
                if (version.Reference.PayloadSha256 != hash || version.Status == ParameterVersionStatus.Retired)
                    throw new InvalidOperationException("ES_DAILY.PUBLICATION_IMMUTABLE_VALUE_CONFLICT");
                if (version.Status == status || status == ParameterVersionStatus.Draft && version.Status == ParameterVersionStatus.Published) return state;
            }
            if (wait.Elapsed >= TimeSpan.FromSeconds(20)) throw new InvalidOperationException("ES_DAILY.PARAMETER_PROJECTION_PENDING");
            await Task.Delay(50, token).ConfigureAwait(false);
        } while (true);
    }
    async Task<bool> PublishedAsync(ParameterVersionRef reference, ParameterSetValue value, CancellationToken token)
    {
        var state = await StateAsync(reference.SetId, token).ConfigureAwait(false);
        return state.Versions.Any(candidate => candidate.Reference == reference && candidate.Status == ParameterVersionStatus.Published
            && candidate.Parameters is not null && ParameterValueCodec.Hash(candidate.Parameters) == ParameterValueCodec.Hash(value)
            && candidate.Reference.PayloadSha256 == ParameterValueCodec.Hash(value));
    }
    static EsDailyPortfolioParameterSet Root(EsDailyDeploymentRequest request, ParameterVersionRef[] children) => request.Portfolio with
    { Strategies = children[..request.Strategies.Length], Filter = children[request.Strategies.Length], Guard = children[request.Strategies.Length + 1] };
    static EsDailyMorningGuardParameterSet GuardParameters(EsDailyDeploymentRequest request, EsDailyGuardSnapshot guard) => new()
    {
        ParameterSetId = request.GuardSetId, Version = request.GuardVersion, ForecastMonth = guard.ForecastMonth,
        HistoryStart = guard.HistoryStart, HistoryEndExclusive = guard.ForecastMonth, HistoryFenceHash = guard.HistoryFenceHash,
        CalculationEventId = guard.CalculationEventId, SourceLineage = request.SessionId.SourceLineage, HistoryWaves = guard.HistoryWaves,
        Signal15Samples = guard.Signal15Samples, MaximumEvidenceNs = guard.MaximumEvidenceNs, AtrQ40 = guard.AtrQ40,
        EfficiencyQ40 = guard.EfficiencyQ40, VwapQ80 = guard.VwapQ80, RthReturnQ80 = guard.RthReturnQ80, DownsideQ60 = guard.DownsideQ60
    };
    static ParameterAssignmentScope Scope(EsDailyDeploymentRequest request) => EsDailyParameterScopeModel.Create(request.Portfolio.AccountAlias, request.Portfolio.FundId, request.Portfolio.PortfolioId);
    static EsDailyParameterReference Neutral(ParameterVersionRef value) => new(value.SetId, value.Version, value.ComponentCode, value.PayloadSha256);
    static bool Equal<T>(T left, T right) => MessagePackSerializer.Serialize(left).SequenceEqual(MessagePackSerializer.Serialize(right));
    static void Require(ServiceResult<GuidResult> result) { if (!result.Success) throw new InvalidOperationException(result.ErrorMessage ?? "ES_DAILY.OWNER_OPERATION_PENDING"); }
    static void Require(ServiceResult<Guid> result) { if (!result.Success) throw new InvalidOperationException(result.ErrorMessage ?? "ES_DAILY.OWNER_OPERATION_PENDING"); }
}
