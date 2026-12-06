using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Framework.Caching;
using TomasAI.IFM.Domain.Strategy.Contracts.Shared.Configuration;

namespace TomasAI.IFM.Domain.Reference.Configuration;
/// <summary>Owns strategy publication qualification and cache notification after the accepted persistence write completes.</summary>
public static class ConfigurationPublication
{
    extension(IConfigurationDbContext database)
    {
        public async Task PublishQualifiedAsync(StrategyParameterSetKind kind, Guid parameterSetId, int version, DateTime effectiveFromUtc, CancellationToken cancellationToken = default)
        {
            if (kind == StrategyParameterSetKind.OrderComposition)
            {
                var row = await database.GetSelectionPipelinePolicyAsync(TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.CatalogPipelineParameterKind.OrderComposition, parameterSetId, version, cancellationToken).ConfigureAwait(false) ?? throw new InvalidOperationException("Exact construction constraints are missing.");
                TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection.TradeSelectionContracts.ValidatePipelinePolicy(row);
            }

            if (kind == StrategyParameterSetKind.TradeSelection)
                _ = await database.GetTradeSelectionVersionAsync(parameterSetId, version, cancellationToken).ConfigureAwait(false) ?? throw new InvalidOperationException("Exact TradeSelection policy is missing.");
            if (kind == StrategyParameterSetKind.IntrinsicTimeStrategyWorkflow)
            {
                var row = await database.GetSelectionPipelinePolicyAsync(TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.CatalogPipelineParameterKind.IntrinsicTimeStrategyWorkflow, parameterSetId, version, cancellationToken).ConfigureAwait(false) ?? throw new InvalidOperationException("Missing workflow activation.");
                var activation = TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.TradeSelection.TradeSelectionActivation.Read(row.PayloadJson);
                if (!string.Equals(activation.Hash(), row.PayloadSha256, StringComparison.Ordinal) || activation.ParameterSetId != parameterSetId || activation.Version != version)
                    throw new InvalidOperationException("Workflow activation hash/identity mismatch.");
                var selector = await database.GetEffectiveTradeSelectionVersionAsync(activation.SelectionPolicyReference.Id, activation.SelectionPolicyReference.Version, activation.SelectionPolicyReference.PayloadSha256, effectiveFromUtc, cancellationToken).ConfigureAwait(false);
                if (selector.ParameterSet.TargetHorizon != activation.TargetHorizon || !string.Equals(selector.ParameterSet.InstrumentRoot, activation.InstrumentRoot, StringComparison.Ordinal))
                    throw new InvalidOperationException("Activation selector scope mismatch.");
            }

            await database.PublishAsync(kind, parameterSetId, version, effectiveFromUtc, cancellationToken).ConfigureAwait(false);
            ReadCacheInvalidation.ConfigurationChanged();
        }

        public async Task RetireQualifiedAsync(StrategyParameterSetKind kind, Guid parameterSetId, int version, DateTime retiredAtUtc, CancellationToken cancellationToken = default)
        {
            await database.RetireAsync(kind, parameterSetId, version, retiredAtUtc, cancellationToken).ConfigureAwait(false);
            ReadCacheInvalidation.ConfigurationChanged();
        }
    }
}
