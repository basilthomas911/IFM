using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;

namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;

/// <summary>Checks the frozen broker schedule against actual published risk
/// policy before capital or source admission. It never publishes or changes policy.</summary>
public static class ReplayEsFundingPolicyPreflight
{
    public static async Task ValidateAsync(IConfigurationDbContext catalog,
        IReadOnlyList<StoredStrategyCatalogDefinition> publishedDeployments,decimal expectedMarginPerContractUsd,
        decimal expectedCommissionPerSideUsd,DateTime nowUtc,CancellationToken token,bool includeMorningBear = false)
    {
        ArgumentNullException.ThrowIfNull(catalog);ArgumentNullException.ThrowIfNull(publishedDeployments);
        var kinds=includeMorningBear ? Enum.GetValues<EsDailyStrategyKind>() : EsDailyPolicyIds.LegacyKinds.ToArray();
        if(nowUtc.Kind!=DateTimeKind.Utc||expectedMarginPerContractUsd<=0||expectedCommissionPerSideUsd<0
            ||publishedDeployments.Count!=kinds.Length||!publishedDeployments.Select(value=>value.Definition.Key).OrderBy(value=>value.Id)
                .SequenceEqual(kinds.Select(EsDailyPolicyIds.ExecutionDeployment).OrderBy(value=>value.Id)))
            throw new InvalidDataException("BACKTEST.FINANCIAL.PUBLISHED_FUNDING_SCOPE_INVALID");
        foreach(var deployment in publishedDeployments)
        {
            token.ThrowIfCancellationRequested();
            if(deployment.Status!=CatalogLifecycleStatus.Published||deployment.EffectiveFromUtc is not{} effective||effective>nowUtc||deployment.RetiredAtUtc is not null)
                throw new InvalidDataException("BACKTEST.FINANCIAL.PUBLISHED_FUNDING_NOT_EFFECTIVE");
            var reference=deployment.Definition.PipelineParameters.Single(value=>value.Kind==CatalogPipelineParameterKind.RiskManagement);
            var snapshot=await catalog.GetSelectionPipelinePolicyAsync(reference.Kind,reference.Id,reference.Version,token).ConfigureAwait(false);
            if(snapshot is null||snapshot.Kind!=reference.Kind||snapshot.Id!=reference.Id||snapshot.Version!=reference.Version
                ||snapshot.PayloadSha256!=reference.Hash||snapshot.Status!=CatalogLifecycleStatus.Published
                ||snapshot.EffectiveFromUtc is not{} from||from>nowUtc||snapshot.RetiredAtUtc is not null)
                throw new InvalidDataException("BACKTEST.FINANCIAL.PUBLISHED_FUNDING_POLICY_INVALID");
            var policy=RiskParameterSet.Read(snapshot.PayloadJson);
            if(policy.ParameterSetId!=snapshot.Id||policy.Version!=snapshot.Version||policy.SchemaVersion!=snapshot.SchemaVersion
                ||policy.Hash()!=snapshot.PayloadSha256||policy.FuturesLossBasis!=EsDailyStopRiskPolicy.Basis
                ||policy.MaximumUnits!=1||policy.MarginPerGrossContract!=expectedMarginPerContractUsd
                ||policy.FeePerGrossContract!=expectedCommissionPerSideUsd||policy.FuturesRoundTripCommissionUsd!=2*expectedCommissionPerSideUsd)
                throw new InvalidDataException("BACKTEST.FINANCIAL.PRESET_PUBLISHED_FUNDING_MISMATCH");
        }
    }
}
