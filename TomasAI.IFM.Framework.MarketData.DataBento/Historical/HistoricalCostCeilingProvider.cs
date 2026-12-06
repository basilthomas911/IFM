using TomasAI.IFM.Shared.MarketData.Contracts.Historical;

namespace TomasAI.IFM.Framework.MarketData.DataBento.Historical;

/// <summary>Enforces an operator cost ceiling at both historical acquisition entry points.</summary>
public sealed class HistoricalCostCeilingProvider : IMarketDataHistoricalProvider
{
    readonly IMarketDataHistoricalProvider inner;
    readonly decimal ceiling;
    public HistoricalCostCeilingProvider(IMarketDataHistoricalProvider inner, decimal ceiling)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentOutOfRangeException.ThrowIfNegative(ceiling);
        this.inner = inner;
        this.ceiling = ceiling;
    }

    public ValueTask<HistoricalProviderEstimate> EstimateAsync(HistoricalProviderRequest request, CancellationToken token)
        => inner.EstimateAsync(request, token);

    async ValueTask ApproveAsync(HistoricalProviderRequest request, CancellationToken token)
    {
        var estimate = await inner.EstimateAsync(request, token).ConfigureAwait(false);
        if (estimate.EstimatedCostUsd < 0 || estimate.EstimatedCostUsd > ceiling)
            throw new InvalidOperationException($"Historical acquisition blocked: estimate ${estimate.EstimatedCostUsd} exceeds operator ceiling ${ceiling}; no data was purchased.");
    }

    public async ValueTask<HistoricalProviderJob> SubmitBatchAsync(HistoricalProviderRequest request, CancellationToken token)
    {
        await ApproveAsync(request, token).ConfigureAwait(false);
        return await inner.SubmitBatchAsync(request, token).ConfigureAwait(false);
    }

    public async ValueTask<IHistoricalRecordReader> OpenRangeAsync(HistoricalProviderRequest request, int maximumBatchRecords, CancellationToken token)
    {
        await ApproveAsync(request, token).ConfigureAwait(false);
        return await inner.OpenRangeAsync(request, maximumBatchRecords, token).ConfigureAwait(false);
    }

    public ValueTask<HistoricalProviderJob> GetBatchJobAsync(string id, CancellationToken token) => inner.GetBatchJobAsync(id, token);
    public ValueTask<IReadOnlyList<HistoricalProviderFile>> ListBatchFilesAsync(string id, CancellationToken token) => inner.ListBatchFilesAsync(id, token);
    public ValueTask DownloadBatchFileAsync(string id, HistoricalProviderFile file, string destination, CancellationToken token)
        => inner.DownloadBatchFileAsync(id, file, destination, token);
    public ValueTask<IHistoricalRecordReader> OpenFileAsync(string path, HistoricalDataSchema schema, int maximumBatchRecords, CancellationToken token)
        => inner.OpenFileAsync(path, schema, maximumBatchRecords, token);
}
