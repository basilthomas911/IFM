namespace TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;

/// <summary>One original committed projection row and its stable paging key.
/// The payload retains persisted values; it is not a recalculated indicator.</summary>
public sealed record CommittedMarketChartObservation(DateTimeOffset SourceUtc, string Kind,
    string Identity, string PayloadJson);

/// <summary>Exclusive stable key within an exact contract/value-date scope.</summary>
public sealed record CommittedMarketChartCursor(DateTimeOffset SourceUtc, string Kind, string Identity);
