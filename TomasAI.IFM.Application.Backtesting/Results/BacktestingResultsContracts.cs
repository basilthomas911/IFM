using System.Text.Json.Serialization;

namespace TomasAI.IFM.Application.Backtesting.ResultViews;

/// <summary>Scope pins presentation publication independently of financial revision.</summary>
public sealed record BacktestingResultsScope(Guid RunId, long Generation, string RequestSha256,
    string TargetRegistrySha256, string SourceManifestSha256, string StrategyPresetSha256,
    int PortfolioId, int FundId, string Revision, DateTimeOffset ThroughLogicalUtc,
    DateTimeOffset ObservedAtUtc, long FinancialRevision, string ConsistencyBasis, DateTimeOffset SourceReadStartedUtc,
    DateTimeOffset SourceReadEndedUtc, bool IsTerminal, IReadOnlyDictionary<string, string> Coverage);

public sealed record BacktestingResultMetric(string? Value, string Unit, string Basis, string? UnavailableReason);

public sealed record BacktestingResultsNode(string Key, string Label, string Kind, string Period,
    DateTimeOffset StartUtc, DateTimeOffset EndExclusiveUtc, bool HasChildren, int PositionCount,
    IReadOnlyDictionary<string, BacktestingResultMetric> Metrics);

public sealed record BacktestingResultPosition(string PositionId, string TradeId, Guid ExecutionAttemptId,
    string Policy, string ContractId, string Side, string Status, int Quantity, int OpenQuantity,
    DateTimeOffset OpenedAtUtc, DateTimeOffset? ClosedAtUtc, DateOnly EntryValueDate, DateOnly? CloseValueDate,
    IReadOnlyDictionary<string, BacktestingResultMetric> Metrics)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BacktestingResultExecutionContext? ExecutionContext { get; init; }
}

public sealed record BacktestingResultIndicatorContext(string Availability, string? Ema20, string? Ema50,
    string? Ema200, string? Atr, DateTimeOffset? BarEndUtc, DateTimeOffset? AvailableAtUtc,
    long? EmaEventLogId, long? AtrEventLogId, string? EvidenceIdentity, string? UnavailableReason);

/// <summary>Accepted Application evidence only. Missing entry-time observations stay unavailable.</summary>
public sealed record BacktestingResultExecutionContext
{
    public int Version { get; init; } = 1;
    public string Basis { get; init; } = "VerifiedAcceptedFillAccounting.v1";
    public string Verification { get; init; } = "VerifiedAcceptedFillProvenance";
    public string? EntryPrice { get; init; }
    public string? ExitPrice { get; init; }
    public DateTimeOffset? FirstEntryAtUtc { get; init; }
    public DateTimeOffset? LastEntryAtUtc { get; init; }
    public DateTimeOffset? FirstExitAtUtc { get; init; }
    public DateTimeOffset? FinalExitAtUtc { get; init; }
    public int OpeningQuantity { get; init; }
    public int ClosingQuantity { get; init; }
    public string? GrossUsd { get; init; }
    public string? FeesUsd { get; init; }
    public string? NetUsd { get; init; }
    public string? Outcome { get; init; }
    public DateTimeOffset? DcAtUtc { get; init; }
    public string? DcPrice { get; init; }
    public DateTimeOffset? SignalAtUtc { get; init; }
    public string? SignalPrice { get; init; }
    public string? LockedThreshold { get; init; }
    public string? EntryFraction { get; init; }
    public string? TrailDistance { get; init; }
    public string? SignalTargetPrice { get; init; }
    public BacktestingResultIndicatorContext? AtDc { get; init; }
    public BacktestingResultIndicatorContext? AtEntry { get; init; }
    public string? ExitReason { get; init; }
    public DateTimeOffset? ExitReasonAtUtc { get; init; }
    public string? CurrentStopPrice { get; init; }
    public DateTimeOffset? PositionObservedAtUtc { get; init; }
    public IReadOnlyDictionary<string, string> Coverage { get; init; } = new Dictionary<string, string>();
    public IReadOnlyDictionary<string, string> Evidence { get; init; } = new Dictionary<string, string>();
}

public sealed record BacktestingResultFill(Guid ExecutionFillId, Guid ExecutionAttemptId, Guid ComponentId,
    Guid TradeLegId, string ExternalExecutionId, string ContractId, string Role, int SignedQuantity,
    string Price, string CommissionUsd, DateTimeOffset FilledAtUtc);

public sealed record BacktestingResultsIndexPage(int Version, BacktestingResultsScope Scope,
    string Availability, string? AvailabilityReason, IReadOnlyDictionary<string, BacktestingResultMetric> Metrics,
    BacktestingResultsNode[] Nodes, string? NextCursor);

public sealed record BacktestingResultsDayInterval(DateOnly ValueDate, DateTimeOffset StartUtc,
    DateTimeOffset EndExclusiveUtc);

public sealed record BacktestingResultsPositionPage(int Version, BacktestingResultsScope Scope,
    string Availability, string? AvailabilityReason, string Period, string State,
    IReadOnlyDictionary<string, BacktestingResultMetric> Metrics,
    BacktestingResultPosition[] Positions, string? NextCursor)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BacktestingResultsDayInterval? SelectedDayInterval { get; init; }
}

public sealed record BacktestingResultsPositionDetail(int Version, BacktestingResultsScope Scope,
    string Availability, string? AvailabilityReason, string Period, BacktestingResultPosition Position,
    Guid DecisionId, Guid OpeningWorkflowId, string DetectorPolicy, DateTimeOffset AsOfUtc,
    string CashMultiplier, BacktestingResultFill[] Fills, IReadOnlyDictionary<string, string> Coverage);
