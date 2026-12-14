using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Portfolio.Shared.ViewModels;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Development;

/// <summary>Allows exact assigned ES/Daily version upgrades; never authorizes unrelated permissions or larger limits.</summary>
public static class EsDailyPermissionUpgrade
{
    static EsDailyStrategyKind? Kind(CatalogKey key) => Enum.GetValues<EsDailyStrategyKind>()
        .Where(kind=>EsDailyPolicyIds.IsExecutionDeployment(kind,key)).Select(kind=>(EsDailyStrategyKind?)kind).SingleOrDefault();
    public static bool IsAllowed(CatalogKey[] existing,CatalogKey[] baseline,CatalogKey[] requested)
    {
        if(existing.Select(x=>(x.Kind,x.Id)).Distinct().Count()!=existing.Length||requested.Distinct().Count()!=requested.Length
            || requested.Any(x=>Kind(x) is null)||!EsDailyPolicyIds.SupportedKinds(requested.Select(x=>Kind(x)!.Value)))return false;
        if(!baseline.ToHashSet().SetEquals(existing.Where(x=>Kind(x) is null)))return false;
        return existing.Where(x=>Kind(x) is not null).All(old=>requested.Any(next=>next.Kind==old.Kind&&next.Id==old.Id&&next.Version>=old.Version));
    }
    public static TradeFamilyRiskLimitReadModel PreserveLimit(TradeFamilyRiskLimitReadModel source,CatalogKey target)
        => source with {CatalogDeployment=target};
}
