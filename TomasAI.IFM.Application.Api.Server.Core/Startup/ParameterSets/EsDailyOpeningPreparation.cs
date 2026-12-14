using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Strategy.StrategyCatalog;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.Portfolio.Shared.ServiceApi;
using TomasAI.IFM.Domain.Reference.ParameterSets.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Identity;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.TradeSelection;
using TomasAI.IFM.Shared.EventModelActor;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Freezes published catalog and fund authority for a committed opportunity; it never creates an order.</summary>
public sealed class EsDailyOpeningPreparation(IParameterSetsApi parameters, IDbContextFactory databases,
    IStrategyDeploymentReader deployments, IPortfolioQueryApi portfolio, ITradeBroker broker,
    IntrinsicTimeStrategyWorkflowOptions options, EsDailyDecisionSourceVerifier verifier, TimeProvider clock,
    TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.MarketCondition.Model.MarketConditionEventRiskAdapter eventRisk,
    TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Runtime.WorkflowCompositionInputCache compositionInputs)
    : IEsDailyOpeningPreparation
{
    public async Task<ExecuteIntrinsicTimeStrategyWorkflowCommand> PrepareAsync(EsDailySessionStateSnapshottedEvent source,
        EsDailyEntryEvidence evidence, CancellationToken token)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var a = source.Definition.Activation;
        if (!options.Enabled || !options.OpeningExecutionsEnabled || options.LocalDecisionRuntimeEnabled
            || broker.Environment != TomasAI.IFM.Application.TradeBroker.Contracts.BrokerEnvironment.Emulator || broker.AccountAlias != a.AccountAlias)
            throw new InvalidOperationException("ES_DAILY.OPENING_EMULATOR_ROUTE_NOT_READY");
        if (!await verifier.VerifyAsync(evidence, token).ConfigureAwait(false))
            throw new InvalidOperationException("ES_DAILY.OPENING_COMMITTED_SOURCE_REQUIRED");
        var account = await broker.GetAccountSnapshotAsync(token).ConfigureAwait(false);
        if (!account.Complete || !account.NewRiskAllowed || account.AccountAlias != a.AccountAlias || account.Currency != "USD"
            || account.Positions.Any(position => position.SignedQuantity != 0
                && System.Text.RegularExpressions.Regex.IsMatch(position.ContractId, "^ES(?:[0-9]{8}|[FGHJKMNQUVXZ][0-9]{1,4})$")))
            throw new InvalidOperationException("ES_DAILY.ACCOUNT_CAPACITY_NOT_FLAT");
        var scope = Domain.Reference.ParameterSets.Assignment.Command.Model.EsDailyParameterScopeModel.Create(a.AccountAlias, a.FundId, a.PortfolioId);
        var assigned = await parameters.AssignmentAsync(scope, token).ConfigureAwait(false);
        if (!assigned.Success || assigned.Value?.Assignment is not { Enabled: true } assignment
            || assignment.AssignmentId != a.AssignmentId || assignment.Revision != a.AssignmentRevision
            || Neutral(assignment.Reference) != a.Portfolio)
            throw new InvalidOperationException("ES_DAILY.OPENING_ASSIGNMENT_CHANGED");
        var root = await VersionAsync(a.Portfolio, token).ConfigureAwait(false);
        if (root.Parameters is not EsDailyPortfolioParameterValue rootValue)
            throw new InvalidOperationException("ES_DAILY.OPENING_PORTFOLIO_MISSING");
        var grant = Guid.Empty;
        if (rootValue.Value.SingleActorExecution is { Enabled: true } profile)
        {
            if (options.SubmissionRoute?.Owns(profile.GrantId,evidence) != true)
                throw new InvalidOperationException("ES_DAILY.SINGLE_ACTOR_UNAVAILABLE");
            grant = profile.GrantId;
        }
        else DependencyInjection.EsDailyExecutionProfileBoundary.DemandLegacySubmissionRoute(rootValue.Value);
        var children = new List<ParameterSetVersion>();
        foreach (var reference in rootValue.Value.Strategies.Concat([rootValue.Value.Filter!, rootValue.Value.Guard!]))
            children.Add(await VersionAsync(Neutral(reference), token).ConfigureAwait(false));
        _ = EsDailyPublishedBundle.Validate(root, children, evidence.SessionId.Date, now);
        var strategy = children.Select(value => value.Parameters).OfType<EsDailyStrategyParameterValue>()
            .Single(value => EsDailyPolicyIds.For(value.Value.Kind) == evidence.Decision.Policy).Value;
        var configuration = strategy.Workflow ?? throw new InvalidOperationException("ES_DAILY.WORKFLOW_PARAMETER_REFERENCE_REQUIRED");
        var activation = await databases.ConfigurationDb.GetEffectiveTradeSelectionActivationAsync(configuration.ActivationId,
            configuration.ActivationVersion, configuration.ActivationSha256, now, token).ConfigureAwait(false);
        if (activation.SchemaVersion != 2 || activation.TargetHorizon != TimeFrameType.Daily
            || !activation.DeploymentKeys.Contains(configuration.Deployment))
            throw new InvalidOperationException("ES_DAILY.EXACT_WORKFLOW_ACTIVATION_REQUIRED");
        activation = activation with { DeploymentKeys = [configuration.Deployment] };
        var fund = await portfolio.GetFundAsync(a.PortfolioId, a.FundId, cancellationToken: token).ConfigureAwait(false);
        if (!fund.Success || fund.Value is null) throw new InvalidOperationException("ES_DAILY.FUND_AUTHORITY_MISSING");
        var fundAssignment = new IntrinsicTimeFundAssignment(a.PortfolioId, a.FundId, fund.Value.Name, "Future", "ES",
            TimeFrameType.Daily, configuration.Deployment, fund.Value.FundMandateVersion, now, evidence.EntryWindowEndUtc);
        var signalId = new FuturesItiSignalEntityId(evidence.SessionId.Contract, evidence.SessionId.Date, TimeFrameType.Daily);
        var entity = IntrinsicTimeStrategyWorkflowEntityId.Create(signalId) with { Assignment = fundAssignment };
        var signalAt = DateTime.UnixEpoch.AddTicks(evidence.Decision.SignalNs / 100);
        if (now < signalAt || now >= evidence.EntryWindowEndUtc || now >= evidence.FlattenAtUtc)
            throw new InvalidOperationException("ES_DAILY.OPPORTUNITY_EXPIRED");
        var workflow = StrategyWorkflowId.ForTrigger(evidence.Decision.Id, entity, signalAt);
        var binding = await new StrategySelectionUniverseResolver(databases.ConfigurationDb, deployments).ResolveAsync(
            activation, workflow.Value, 1, evidence.Decision.Id, now,
            new[] { now.AddSeconds(10), evidence.EntryWindowEndUtc, evidence.FlattenAtUtc }.Min(), evidence.SessionId.Date, token).ConfigureAwait(false);
        var policy = TradeSelectionContracts.CommonPolicy(binding);
        if (policy.DirectionMappingVersion != "ts-direction-es-daily-v1" || binding.Candidates.Length != 1
            || policy.VariantRules.Count(rule => rule.EsDailyPolicy == evidence.Decision.Policy) != 1)
            throw new InvalidOperationException("ES_DAILY.EXPLICIT_SELECTION_POLICY_REQUIRED");
        var assessment = await EsDailyMarketPermission.ResolveAsync(databases.ConfigurationDb, a.Portfolio,
            evidence.Decision.Policy, now, token).ConfigureAwait(false);
        await EsDailyMarketPermission.PrepareInputsAsync(eventRisk, assessment, now, token).ConfigureAwait(false);
        await compositionInputs.PrepareAsync(binding, token).ConfigureAwait(false);
        var trigger = new FuturesItiSignalGeneratedEvent
        {
            Id = evidence.Decision.Id, EntityId = signalId, EventId = evidence.DecisionEventLogId,
            CommandId = source.CommandId, CreatedOn = signalAt, ReceivedOn = signalAt,
            EventSource = "EsDailyStrategySessionCommand", AggregateId = source.EntityId.Format(),
            Subject = new(ActorType.Event, FuturesItiSignalGeneratedEvent.Actor, FuturesItiSignalGeneratedEvent.Verb, signalId.Format()),
            FuturesItiSignal = new FuturesItiSignalV2ReadModel
            {
                ContractId = signalId.ContractId, ValueDate = signalId.ValueDate, TimePeriod = TimeFrameType.Daily,
                IntrinsicTime = signalAt, IntrinsicPrice = (double)evidence.Decision.SignalPrice, SequenceId = evidence.Decision.SignalOrdinal,
                Threshold = evidence.Decision.Threshold,
                IntrinsicTimeTrend = evidence.Decision.WaveDirection == 1 ? IntrinsicTimeTrendType.UpTrend : IntrinsicTimeTrendType.DownTrend,
                IntrinsicTimeMode = evidence.Decision.Policy is EsDailyPolicyIds.Morning or EsDailyPolicyIds.MorningBear ? IntrinsicTimeModeType.Trending : IntrinsicTimeModeType.TrendOvershootExtended
            }
        };
        return new()
        {
            CommandId = EsDailyWorkflowEntry.OpeningCommandId(evidence.Decision.Id),
            EntityId = entity, Subject = new(ActorType.Command, ExecuteIntrinsicTimeStrategyWorkflowCommand.Actor, ExecuteIntrinsicTimeStrategyWorkflowCommand.Verb, entity.Format()),
            ProposedWorkflowId = workflow, TriggerEventId = evidence.Decision.Id, TriggerEvent = trigger,
            CorrelationId = evidence.Decision.Id, CausationId = source.Id, RequestedAtUtc = now, WorkflowDefinitionVersion = 1,
            FundId = a.FundId, SelectionBinding = binding, AssessmentBinding = assessment, EsDailyEntry = evidence, ExecutionGrantId = grant
        };
    }

    async Task<ParameterSetVersion> VersionAsync(EsDailyParameterReference reference, CancellationToken token)
    {
        var state = await parameters.StateAsync(reference.SetId, token).ConfigureAwait(false);
        return state.Value?.Versions.SingleOrDefault(value => Neutral(value.Reference) == reference)
            ?? throw new InvalidOperationException("ES_DAILY.EXACT_PARAMETER_VERSION_MISSING");
    }
    static EsDailyParameterReference Neutral(ParameterVersionRef value) => new(value.SetId, value.Version, value.ComponentCode, value.PayloadSha256);
}
