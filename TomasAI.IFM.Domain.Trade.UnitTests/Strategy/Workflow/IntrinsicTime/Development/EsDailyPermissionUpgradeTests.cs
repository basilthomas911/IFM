using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Portfolio.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Development;
namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.Development;
public sealed class EsDailyPermissionUpgradeTests
{
    [Fact]
    public void Exact_three_to_four_upgrade_preserves_each_existing_limit_and_rejects_unrelated_or_downgraded_permissions()
    {
        CatalogKey[] baseline=[new(StrategyCatalogKind.Deployment,Guid.NewGuid(),2)];
        var old=baseline.Concat(EsDailyPolicyIds.LegacyKinds.Select(EsDailyPolicyIds.ExecutionDeployment)).ToArray();
        var next=Enum.GetValues<EsDailyStrategyKind>().Select(k=>EsDailyPolicyIds.ExecutionDeployment(k) with {Version=2}).ToArray();
        Assert.True(EsDailyPermissionUpgrade.IsAllowed(old,baseline,next));
        Assert.True(EsDailyPermissionUpgrade.IsAllowed(baseline.Concat(next).ToArray(),baseline,next));
        Assert.False(EsDailyPermissionUpgrade.IsAllowed(old.Append(new(StrategyCatalogKind.Deployment,Guid.NewGuid(),1)).ToArray(),baseline,next));
        Assert.False(EsDailyPermissionUpgrade.IsAllowed(baseline.Concat(next).ToArray(),baseline,next.Select(x=>x with {Version=1}).ToArray()));
        Assert.False(EsDailyPermissionUpgrade.IsAllowed(old,baseline,next.Append(next[0]).ToArray()));
        Assert.False(EsDailyPermissionUpgrade.IsAllowed(old,baseline,next.Select(x=>x with {Version=3}).ToArray()));
        var limit=new TradeFamilyRiskLimitReadModel {CatalogDeployment=EsDailyPolicyIds.ExecutionDeployment(EsDailyStrategyKind.MorningBull),MaximumRiskPerTrade=1234,MaximumAggregateRisk=5678,MaximumMargin=9876,MaximumGrossNotional=54321,MaximumOpenPositions=1,Enabled=true};
        var upgraded=EsDailyPermissionUpgrade.PreserveLimit(limit,next.Single(x=>x.Id==limit.CatalogDeployment!.Id));
        Assert.Equal(limit,upgraded with {CatalogDeployment=limit.CatalogDeployment});Assert.Equal(2,upgraded.CatalogDeployment!.Version);
    }
}
