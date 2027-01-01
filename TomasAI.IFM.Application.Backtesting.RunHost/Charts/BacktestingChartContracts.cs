using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;

namespace TomasAI.IFM.Application.Backtesting.RunHost.Charts;

public sealed record BacktestingChartReadContext(Guid RunId, long Generation, Guid WorkerGeneration,
    Guid SessionEpoch, string Contract, DateOnly ValueDate, DateTimeOffset LogicalUtc);
public sealed record BacktestingChartPoint(string Identity, string Chart, string Series, string Color,
    DateTimeOffset SourceUtc, double Value, string? Label = null);
public sealed record BacktestingChartProjectionBatch(CommittedMarketChartCursor? NextCursor, bool HasMore,
    BacktestingChartPoint[] Points, object? Outlook = null, object[]? Calendar = null, object? Financial = null,
    IReadOnlyDictionary<string, string>? NoCoverage = null, int SourceRows = 0,
    bool AdditionalHistoryHasMore = false, string? AdditionalProgressIdentity = null, object? BollingerHistory = null);
public interface IBacktestingChartProjectionReader
{
    void Reset() { }
    void ConfirmPublished(BacktestingChartProjectionBatch batch) { }
    Task<BacktestingChartProjectionBatch> ReadAsync(BacktestingChartReadContext context,
        CommittedMarketChartCursor? after, int limit, CancellationToken cancellationToken);
}
public sealed record BacktestingChartSeries(string Name, string Color, double[][] Points);
public sealed record BacktestingChartSnapshot(string Status, double Start, double End, double? Minimum,
    double? Maximum, BacktestingChartSeries[] Series);
public sealed record BacktestingChartMetrics(long Attempts, long PublishedRevisions, long ReadFailures,
    long SourceRows, long HistoryPointCount, double ReadDurationMs, long AllocationBytes, bool Reading,
    string? LastFailureCode = null, string AllocationScope = "Process-wide allocation observed during reads, including concurrent business work.");
public sealed record BacktestingChartHistory(string? NextCursor, bool HasMore, DateTimeOffset? CompleteThroughUtc,
    bool Complete, string Consistency);
public sealed record BacktestingChartEnvelope(Guid RunId, long Generation, Guid WorkerGeneration,
    long Revision, DateTimeOffset LogicalUtc, Guid SessionEpoch, DateOnly ValueDate, DateOnly[] AvailableValueDates,
    IReadOnlyDictionary<string, BacktestingChartSnapshot> Charts, object? Financial, object[] Calendar,
    object? Outlook, IReadOnlyDictionary<string, string> NoCoverage, BacktestingChartHistory History,
    BacktestingChartMetrics Metrics, object? BollingerHistory = null);
public sealed record BacktestingChartArchive(string Path, long Bytes, string Sha256, long PointCount, long Revision);
