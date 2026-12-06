using TomasAI.IFM.Framework.MarketData.DataBento.Historical;
using TomasAI.IFM.Shared.MarketData.Contracts.Historical;

namespace TomasAI.IFM.Framework.MarketData.DataBento.UnitTests;

public sealed class HistoricalCostCeilingProviderTests
{
    static HistoricalProviderRequest Request => new()
    {
        Dataset = "GLBX.MDP3", Symbols = ["ES.c.0"], Schema = HistoricalDataSchema.Trades,
        Symbology = HistoricalSymbology.Continuous, StartUtc = DateTimeOffset.UnixEpoch,
        EndUtc = DateTimeOffset.UnixEpoch.AddDays(1), RequestHash = "zero-cost-qualification"
    };

    [Theory]
    [InlineData(true, "0")]
    [InlineData(false, "0")]
    [InlineData(true, "0.000000001")]
    [InlineData(false, "0.000000001")]
    [InlineData(true, "-1")]
    [InlineData(false, "-1")]
    public async Task Zero_ceiling_allows_only_free_acquisition(bool batch, string cost)
    {
        var inner = new Provider { Cost = decimal.Parse(cost, System.Globalization.CultureInfo.InvariantCulture) };
        var provider = new HistoricalCostCeilingProvider(inner, 0);
        async Task Acquire()
        {
            if (batch) await provider.SubmitBatchAsync(Request, default);
            else await provider.OpenRangeAsync(Request, 64, default);
        }
        if (inner.Cost == 0) await Acquire();
        else await Assert.ThrowsAsync<InvalidOperationException>(Acquire);
        Assert.Equal(inner.Cost == 0 ? 1 : 0, inner.Acquisitions);
    }

    [Fact]
    public async Task Prior_free_estimate_does_not_authorize_a_later_paid_acquisition()
    {
        var inner = new Provider();
        var provider = new HistoricalCostCeilingProvider(inner, 0);
        Assert.Equal(0, (await provider.EstimateAsync(Request, default)).EstimatedCostUsd);
        inner.Cost = .01m;
        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.OpenRangeAsync(Request, 64, default).AsTask());
        Assert.Equal(0, inner.Acquisitions);
    }

    [Fact]
    public async Task Cancelled_estimate_never_opens_acquisition()
    {
        var inner = new Provider();
        var provider = new HistoricalCostCeilingProvider(inner, 0);
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.SubmitBatchAsync(Request, cancelled.Token).AsTask());
        Assert.Equal(0, inner.Acquisitions);
    }

    sealed class Provider : IMarketDataHistoricalProvider
    {
        public decimal Cost;
        public int Acquisitions;
        public ValueTask<HistoricalProviderEstimate> EstimateAsync(HistoricalProviderRequest request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return ValueTask.FromResult(new HistoricalProviderEstimate(Cost, 1, 1, DateTimeOffset.UnixEpoch));
        }
        public ValueTask<HistoricalProviderJob> SubmitBatchAsync(HistoricalProviderRequest request, CancellationToken token)
        { Acquisitions++; return ValueTask.FromResult<HistoricalProviderJob>(null!); }
        public ValueTask<IHistoricalRecordReader> OpenRangeAsync(HistoricalProviderRequest request, int count, CancellationToken token)
        { Acquisitions++; return ValueTask.FromResult<IHistoricalRecordReader>(null!); }
        public ValueTask<HistoricalProviderJob> GetBatchJobAsync(string id, CancellationToken token) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<HistoricalProviderFile>> ListBatchFilesAsync(string id, CancellationToken token) => throw new NotSupportedException();
        public ValueTask DownloadBatchFileAsync(string id, HistoricalProviderFile file, string destination, CancellationToken token) => throw new NotSupportedException();
        public ValueTask<IHistoricalRecordReader> OpenFileAsync(string path, HistoricalDataSchema schema, int count, CancellationToken token) => throw new NotSupportedException();
    }
}
