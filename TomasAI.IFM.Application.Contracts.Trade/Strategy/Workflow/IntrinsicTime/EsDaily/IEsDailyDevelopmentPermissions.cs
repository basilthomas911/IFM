using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;

namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

/// <summary>Explicitly assigned ES/Daily deployment permissions, independent of capital or monetary limits.</summary>
public interface IEsDailyDevelopmentPermissions
{
    Task<CatalogKey[]> GetAsync(int portfolioId, CancellationToken token);
}
