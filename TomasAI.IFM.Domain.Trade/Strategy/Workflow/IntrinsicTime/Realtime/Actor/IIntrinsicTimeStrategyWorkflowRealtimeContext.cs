using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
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
/// <summary>Defines the readonly services owned by the Intrinsic Time Strategy Workflow Realtime actor.</summary>
public interface IIntrinsicTimeStrategyWorkflowRealtimeContext : IRealtimeActorContext<IntrinsicTimeStrategyWorkflowRealtimeActor>
{
    WorkflowPublicationJournal? Publications => null;
    IWorkflowPublicationOwner? PublicationOwner => null;
    WorkflowInitializationTerminals? InitializationTerminals => null;
    WorkflowCompositionFailures? CompositionFailures => null;
    WorkflowMarketConditionFailures? MarketConditionFailures => null;
    WorkflowReservationFailures? ReservationFailures => null;
    WorkflowCompositionFunctionTerminals? CompositionFunctionTerminals => null;
    WorkflowSelectionFunctionFailures? SelectionFunctionFailures => null;
    WorkflowAssessmentFunctionFailures? AssessmentFunctionFailures => null;
    WorkflowRegimeFunctionFailures? RegimeFunctionFailures => null;
    /// <summary>Reads and qualifies published deployment snapshots outside the database transaction.</summary>
    TomasAI.IFM.Application.Strategy.StrategyCatalog.IStrategyDeploymentReader CatalogDeployments =>
        new TomasAI.IFM.Application.Strategy.StrategyCatalog.StrategyCatalogQualification();

    /// <summary>Gets the workflow clock.</summary>
    TimeProvider TimeProvider { get; }

    /// <summary>Gets the actor logger.</summary>
    ILogger<IntrinsicTimeStrategyWorkflowRealtimeActor> Logger { get; }

    /// <summary>Gets the live-trigger feature options.</summary>
    IntrinsicTimeStrategyWorkflowOptions Options { get; }

    /// <summary>Gets the validated Regime Discovery hard-timeout options.</summary>
    RegimeDiscoveryExecutionOptions RegimeDiscoveryExecutionOptions { get; }

    /// <summary>Gets the immutable strategy-configuration store.</summary>
    IConfigurationDbContext ConfigurationDb { get; }

    TomasAI.IFM.Domain.Reference.Shared.ParameterSets.IParameterRuntimeSnapshot? ParameterRuntime => null;
    Runtime.WorkflowPreparedConfigurationCache? PreparedConfiguration => null;
    Runtime.WorkflowCalculationRuntime? DecisionRuntime => null;
    Runtime.WorkflowCompositionInputCache? CompositionInputs => null;
    IPortfolioDecisionStateReader? FinancialDecisionState => null;
    IPortfolioEntryCommitApi? EntryCommits => null;
    MarketCondition.Model.IMarketConditionAssessmentSnapshotProvider? PreparedMarketContext => null;

    /// <summary>Reads the latest committed active-workflow projection for dispatch fencing.</summary>
    Task<IntrinsicTimeStrategyWorkflowView?> ReadActiveWorkflowAsync(IntrinsicTimeStrategyWorkflowEntityId entityId, CancellationToken token = default);

    Domain.Portfolio.Shared.Financial.IPortfolioFinancialApi FinancialApi => throw new InvalidOperationException("Financial API is not configured.");

    IPortfolioQueryApi PortfolioQueries { get; }

    IPortfolioFundCommandApi PortfolioCommands { get; }

    IPortfolioOrderCompositionApi PortfolioOrderComposition { get; }

    global::TomasAI.IFM.Application.MarketData.Pricing.ICompositionPreparationStore CompositionPreparations => throw new InvalidOperationException("Composition preparation storage is not configured.");

    global::TomasAI.IFM.Application.MarketData.Pricing.CompositionMarketPreparation CompositionMarketPreparation => throw new InvalidOperationException("Composition market preparation is not configured.");

    /// <summary>Accepted operational value date advanced only by successful market close.</summary>
    Domain.MarketData.Shared.IValueDateProvider ValueDateProvider => throw new InvalidOperationException("Operational value date is not configured.");

    /// <summary>Single application boundary for immediate prepared market reads.</summary>
    global::TomasAI.IFM.Application.MarketData.Contracts.IMarketDataApi MarketDataApi => throw new InvalidOperationException("Market data API is not configured.");

    /// <summary>Gets the atomic signal snapshot provider used by the live-readiness gate.</summary>
    IRegimeDiscoveryMarketSignalSnapshotProvider RegimeDiscoverySnapshotProvider { get; }

    Task<Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Events.TradeSelectionFunctionCompletedEvent?> ReadCommittedSelectionAsync(
        Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands.ExecuteTradeSelectionPipelineCommand command,
        CancellationToken token) => Task.FromResult<Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Events.TradeSelectionFunctionCompletedEvent?>(null);
}
