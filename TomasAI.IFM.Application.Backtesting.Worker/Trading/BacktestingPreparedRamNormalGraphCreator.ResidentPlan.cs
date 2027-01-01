using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;
using TomasAI.IFM.Domain.Reference.ParameterSets.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;

namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

public sealed partial class BacktestingPreparedRamNormalGraphCreator
{
    /// <summary>Actual published metadata loaded once from the selected clean financial snapshot.
    /// This template grants no execution ownership; each Run obtains fresh ownership identifiers.</summary>
    sealed record ResidentPlanTemplate(AssignedEsDailyPublicationBundle AssignedBundle, EsDailyExecutionPlan Prototype)
    {
        public EsDailyExecutionPlan CreatePlan() => Prototype with
        {
            Policies = [.. Prototype.Policies], GrantId = Guid.NewGuid(), OwnerGeneration = Guid.NewGuid()
        };
    }

    async Task<ResidentPlanTemplate> LoadResidentPlanTemplateAsync(Allocation state,
        BacktestingPreparedResidentContext prepared, ReplayPortfolioFinancialBaselineRecipe recipe,
        EsDailyDeploymentId deployment, CancellationToken token)
    {
        var db = state.Get<IDbContextFactory>(); var parameters = state.Get<IParameterSetsApi>();
        var scope = EsDailyParameterScopeModel.Create(state.Replay!.Account, recipe.FundId, recipe.PortfolioId);
        var owning = await parameters.AssignedEsDailyBundleAsync(scope, token).ConfigureAwait(false);
        if (!owning.Success || owning.Value is not
            { Failure: AssignedEsDailyBundleFailure.None, Assignment: { Enabled: true } assignment,
                Root: { Status: ParameterVersionStatus.Published, Parameters: EsDailyPortfolioParameterValue } root } bundle ||
            root.Reference != assignment.Reference || root.Reference.SetId != state.Replay.ConfigurationId)
            throw new InvalidDataException("BACKTEST.FINANCIAL.ACTUAL_ASSIGNED_ROOT_REQUIRED");

        var command = EsDailyDeploymentCommands.Operation(deployment, $"publish/{root.Reference.SetId:N}/{root.Reference.Version}");
        var stream = $"Command.ParameterSetCommand.{root.Reference.SetId:N}";
        var found = await db.ActorEventSourceDb.FindAggregateEventsAsync(stream, command, token).ConfigureAwait(false);
        long publication = 0;
        foreach (var row in found)
        {
            var pairs = await db.ActorEventSourceDb.ReadEventLogOwnershipPairAsync(row.EventVersion, row.EventVersion, token).ConfigureAwait(false);
            foreach (var pair in pairs)
                if (pair.OwnerStream == stream && pair.Event.ToDomainEvent() is ParameterSetVersionPublishedEvent fact &&
                    fact.CommandId == command && fact.Version?.Reference == root.Reference)
                {
                    if (publication != 0 && publication != row.EventVersion) throw new InvalidDataException("Ambiguous actual publication.");
                    publication = row.EventVersion;
                }
        }
        if (publication <= 0) throw new InvalidOperationException("BACKTEST.FINANCIAL.ORIGINAL_PUBLICATION_REQUIRED");

        var portfolio = ((EsDailyPortfolioParameterValue)root.Parameters).Value;
        if (!EsDailyExecutionProfileModel.SupportedContractCap(portfolio) ||
            portfolio.ContractCapitalPolicyVersion != input.FinancialSettings.CapitalPolicyVersion ||
            portfolio.MaximumContracts != input.Deployment.Request.Portfolio.MaximumContracts)
            throw new InvalidDataException("BACKTEST.FINANCIAL.ACTUAL_PUBLISHED_CAPITAL_POLICY_MISMATCH");
        var capital = portfolio.ContractCapitalPolicyVersion is null ? null : new EsDailyCapitalPolicy();
        var pins = new List<EsDailyRiskPin>();
        foreach (var strategy in state.Request!.Strategies)
        {
            var key = strategy.Workflow!.Deployment;
            var actual = await db.ConfigurationDb.GetStrategyCatalogAsync(key, token).ConfigureAwait(false);
            if (actual?.Status != CatalogLifecycleStatus.Published) throw new InvalidOperationException("Actual published catalog required.");
            var risk = actual.Definition.PipelineParameters.Single(parameter => parameter.Kind == CatalogPipelineParameterKind.RiskManagement);
            pins.Add(new(strategy.Kind, key.Id, key.Version, risk.Id, risk.Version, risk.Hash));
        }
        var book = await db.PortfolioDb.ReadBookAsync(recipe.PortfolioId, token).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Actual qualified book required.");
        var prototype = new EsDailyExecutionPlan(state.Replay.Account, recipe.PortfolioId, recipe.FundId,
            state.Replay.ConfigurationId, root.Reference.Version, root.Reference.PayloadSha256, publication,
            prepared.SessionDate, input.Instrument.ContractId, pins.ToArray(), Guid.Empty, Guid.Empty,
            book.BookId, book.ExecutionAccountReference)
        {
            Automatic = true, ExpectedAssignmentRevision = assignment.Revision,
            MaximumContracts = capital is null ? null : portfolio.MaximumContracts, CapitalPolicy = capital
        };
        return new(bundle with { Children = [.. bundle.Children] }, prototype);
    }
}
