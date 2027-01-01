using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Framework.Serialization;
using TomasAI.IFM.Domain.Portfolio.Shared.ServiceApi;
using TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Extensions;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.RegimeDiscovery;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RegimeDiscovery.Options;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;
/// <summary>Provides the closed-generic context for one-way workflow realtime orchestration.</summary>
public sealed class IntrinsicTimeStrategyWorkflowRealtimeContext : EventActorContext, IIntrinsicTimeStrategyWorkflowRealtimeContext
{
    /// <inheritdoc/>
    public async Task<IntrinsicTimeStrategyWorkflowView?> ReadActiveWorkflowAsync(IntrinsicTimeStrategyWorkflowEntityId entityId, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var resident = Container.Resolve<Runtime.WorkflowResidentStateRegistry>().ReadCurrent(entityId.Format());
        if (resident is not null || Options.LocalDecisionRuntimeEnabled) return resident;
        // Historical transport remains compatible while the local runtime is being qualified.
        // The local decision path never enters this branch.
        var saved = await Container.Resolve<global::TomasAI.IFM.Application.Storage.IDbContextFactory>().TradeDb
            .GetActiveIntrinsicTimeStrategyWorkflowAsync(entityId.Format(), token).ConfigureAwait(false);
        return saved is null ? null : MessagePackBinarySerializer.Shared.Deserialize<IntrinsicTimeStrategyWorkflowView>(saved.StatePayload);
    }
    public Domain.Portfolio.Shared.Financial.IPortfolioFinancialApi FinancialApi => Container.Resolve<Domain.Portfolio.Shared.Financial.IPortfolioFinancialApi>();
    public IPortfolioQueryApi PortfolioQueries => Container.Resolve<IPortfolioQueryApi>();
    public IPortfolioFundCommandApi PortfolioCommands => Container.Resolve<IPortfolioFundCommandApi>();
    public IPortfolioOrderCompositionApi PortfolioOrderComposition => Container.Resolve<IPortfolioOrderCompositionApi>();
    public global::TomasAI.IFM.Application.MarketData.Pricing.ICompositionPreparationStore CompositionPreparations => Container.Resolve<global::TomasAI.IFM.Application.MarketData.Pricing.ICompositionPreparationStore>();
    public Domain.MarketData.Shared.IValueDateProvider ValueDateProvider => Container.Resolve<Domain.MarketData.Shared.IValueDateProvider>();
    public global::TomasAI.IFM.Application.MarketData.Contracts.IMarketDataApi MarketDataApi => Container.Resolve<global::TomasAI.IFM.Application.MarketData.Contracts.IMarketDataApi>();

    readonly Lazy<IConfigurationDbContext> _configurationDb;
    readonly Lazy<IRegimeDiscoveryMarketSignalSnapshotProvider> _regimeDiscoverySnapshotProvider;
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "S6672", Justification = "This typed context adapts services for its actor and intentionally retains the actor logger category.")]
    /// <summary>Initializes the realtime context.</summary>
    public IntrinsicTimeStrategyWorkflowRealtimeContext(IActorSupervisor supervisor, ILogger<IntrinsicTimeStrategyWorkflowRealtimeActor> logger, IntrinsicTimeStrategyWorkflowOptions options, RegimeDiscoveryExecutionOptions regimeDiscoveryExecutionOptions, TimeProvider? timeProvider = null) : base(supervisor, new ActorMailboxId(ActorType.Realtime, IntrinsicTimeStrategyWorkflowRealtimeActor.ActorName))
    {
        TimeProvider = timeProvider ?? TimeProvider.System;
        Logger = IsArgumentNull.Set(logger);
        Options = IsArgumentNull.Set(options);
        RegimeDiscoveryExecutionOptions = IsArgumentNull.Set(regimeDiscoveryExecutionOptions);
        _configurationDb = new(() => IsArgumentNull.Set(Container.Resolve<IConfigurationDbContext>())!);
        _regimeDiscoverySnapshotProvider = new(() => IsArgumentNull.Set(Container.Resolve<IRegimeDiscoveryMarketSignalSnapshotProvider>())!);
    }

    /// <inheritdoc/>
    public TimeProvider TimeProvider { get; }
    /// <inheritdoc/>
    public ILogger<IntrinsicTimeStrategyWorkflowRealtimeActor> Logger { get; }
    /// <inheritdoc/>
    public IntrinsicTimeStrategyWorkflowOptions Options { get; }
    /// <inheritdoc/>
    public RegimeDiscoveryExecutionOptions RegimeDiscoveryExecutionOptions { get; }
    /// <inheritdoc/>
    public TomasAI.IFM.Domain.Reference.Shared.ParameterSets.IParameterRuntimeSnapshot ParameterRuntime => Container.Resolve<TomasAI.IFM.Domain.Reference.Shared.ParameterSets.IParameterRuntimeSnapshot>();
    public Runtime.WorkflowPreparedConfigurationCache PreparedConfiguration => Container.Resolve<Runtime.WorkflowPreparedConfigurationCache>();
    public Runtime.WorkflowCalculationRuntime DecisionRuntime => Container.Resolve<Runtime.WorkflowCalculationRuntime>();
    public Runtime.WorkflowCompositionInputCache CompositionInputs => Container.Resolve<Runtime.WorkflowCompositionInputCache>();
    public WorkflowPublicationJournal Publications => Container.Resolve<WorkflowPublicationJournal>();
    public IWorkflowPublicationOwner PublicationOwner => Container.Resolve<IWorkflowPublicationOwner>();
    public WorkflowInitializationTerminals InitializationTerminals => Container.Resolve<WorkflowInitializationTerminals>();
    public WorkflowCompositionFailures CompositionFailures => Container.Resolve<WorkflowCompositionFailures>();
    public WorkflowMarketConditionFailures MarketConditionFailures => Container.Resolve<WorkflowMarketConditionFailures>();
    public WorkflowReservationFailures ReservationFailures => Container.Resolve<WorkflowReservationFailures>();
    public WorkflowCompositionFunctionTerminals CompositionFunctionTerminals => Container.Resolve<WorkflowCompositionFunctionTerminals>();
    public WorkflowSelectionFunctionFailures SelectionFunctionFailures => Container.Resolve<WorkflowSelectionFunctionFailures>();
    public WorkflowAssessmentFunctionFailures AssessmentFunctionFailures => Container.Resolve<WorkflowAssessmentFunctionFailures>();
    public WorkflowRegimeFunctionFailures RegimeFunctionFailures => Container.Resolve<WorkflowRegimeFunctionFailures>();
    public IPortfolioDecisionStateReader FinancialDecisionState => Container.Resolve<IPortfolioDecisionStateReader>();
    public IPortfolioEntryCommitApi EntryCommits => Container.Resolve<IPortfolioEntryCommitApi>();
    public MarketCondition.Model.IMarketConditionAssessmentSnapshotProvider PreparedMarketContext => Container.Resolve<MarketCondition.Model.IMarketConditionAssessmentSnapshotProvider>();
    /// <inheritdoc/>
    public TomasAI.IFM.Application.Strategy.StrategyCatalog.IStrategyDeploymentReader CatalogDeployments =>
        Container.Resolve<TomasAI.IFM.Application.Strategy.StrategyCatalog.IStrategyDeploymentReader>();
    public IConfigurationDbContext ConfigurationDb => _configurationDb.Value;
    /// <inheritdoc/>
    public IRegimeDiscoveryMarketSignalSnapshotProvider RegimeDiscoverySnapshotProvider => _regimeDiscoverySnapshotProvider.Value;

    public Task<Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Events.TradeSelectionFunctionCompletedEvent?> ReadCommittedSelectionAsync(
        Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands.ExecuteTradeSelectionPipelineCommand command,
        CancellationToken token) => Container.Resolve<global::TomasAI.IFM.Application.Storage.IDbContextFactory>().TradeDb
            .GetTradeSelectionInvocationAsync(command.WorkflowId, command.CommandId, token);
}
