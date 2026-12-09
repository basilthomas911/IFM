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
    IReadOnlyDictionary<string, BacktestingResultMetric> Metrics);

public sealed record BacktestingResultFill(Guid ExecutionFillId, Guid ExecutionAttemptId, Guid ComponentId,
    Guid TradeLegId, string ExternalExecutionId, string ContractId, string Role, int SignedQuantity,
    string Price, string CommissionUsd, DateTimeOffset FilledAtUtc);

public sealed record BacktestingResultsIndexPage(int Version, BacktestingResultsScope Scope,
    string Availability, string? AvailabilityReason, IReadOnlyDictionary<string, BacktestingResultMetric> Metrics,
    BacktestingResultsNode[] Nodes, string? NextCursor);

public sealed record BacktestingResultsPositionPage(int Version, BacktestingResultsScope Scope,
    string Availability, string? AvailabilityReason, string Period, string State,
    IReadOnlyDictionary<string, BacktestingResultMetric> Metrics,
    BacktestingResultPosition[] Positions, string? NextCursor);

public sealed record BacktestingResultsPositionDetail(int Version, BacktestingResultsScope Scope,
    string Availability, string? AvailabilityReason, string Period, BacktestingResultPosition Position,
    Guid DecisionId, Guid OpeningWorkflowId, string DetectorPolicy, DateTimeOffset AsOfUtc,
    string CashMultiplier, BacktestingResultFill[] Fills, IReadOnlyDictionary<string, string> Coverage);
