namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing;

public enum EsDailyRouteKind { None, Selected, Error, BlockedNoTrade }
public enum EsDailyRoutePurpose { Entry, ManageExisting }
public enum EsDailyRouterFinancialState { Flat, EntryPending, Open, ExitPending, RecoveryPending, Unavailable }
public enum EsDailyRouterFactState { Missing, Available, KnownAbsent, Faulted }
[Flags]
public enum EsDailyEnabledStrategies { None = 0, MorningBull = 1, MorningBear = 2, AfternoonBullFade = 4, AfternoonBearExtension = 8, All = 15 }

/// <summary>One resident Run and explicitly bound financial owner generation.</summary>
public sealed record EsDailyRouterFinancialBinding(string RuntimeId, string Broker, string Account, Guid OwnerGeneration);

/// <summary>Atomic immutable routing publication; counts include all exact ES contracts in the account.</summary>
public sealed record EsDailyRouterFinancialPublication
{
 public required EsDailyRouterFinancialBinding Binding { get; init; }
 public long Revision { get; init; }
 public DateOnly? TradingValueDate { get; init; }
 public EsDailyRouterFinancialState State { get; init; } = EsDailyRouterFinancialState.Unavailable;
 public string? PositionContract { get; init; }
 public decimal SignedQuantity { get; init; }
 public EsDailyStrategyCode? PositionOwner { get; init; }
 public string? PositionClockId { get; init; }
 public string? PositionWaveId { get; init; }
 public string? PositionPolicyVersion { get; init; }
 public int EsOpenPositionCount { get; init; }
 public int EsPendingOperationCount { get; init; }
 public Guid? PendingOperationId { get; init; }
 public string? BrokerTicket { get; init; }
 public string? Reason { get; init; }
 public bool AuthorityRefreshPending { get; init; }
}

/// <summary>Routing facts only: entry crossing, ATR, calibration and pressure remain workflow-owned.</summary>
public sealed record EsDailyRouterWave
{
 public EsDailyRouterFactState State { get; init; }
 public bool? EventMatchesLineage { get; init; }
 public string? ClockId { get; init; }
 public string? WaveId { get; init; }
 public int? Direction { get; init; }
 public bool? DcInRegularSession { get; init; }
 public decimal? DcEma20 { get; init; }
 public decimal? DcEma50 { get; init; }
 public decimal? DcEma200 { get; init; }
 public double? DcEma20Binary64 { get; init; }
 public double? DcEma50Binary64 { get; init; }
 public double? DcEma200Binary64 { get; init; }
}

public sealed record EsDailyStrategyRouterInput
{
 public Guid SourceEventId { get; init; }
 public DateTimeOffset GeneratedAt { get; init; }
 public DateOnly TradingValueDate { get; init; }
 public bool SessionKnown { get; init; }
 public bool IsTradingSession { get; init; } = true;
 public DateTimeOffset SessionOpen { get; init; }
 public DateTimeOffset EffectiveFlatten { get; init; }
 public string? Contract { get; init; }
 public string? SourceScopeConflict { get; init; }
 public EsDailyRouterFinancialBinding? FinancialBinding { get; init; }
 public EsDailyRouterFinancialPublication? Financial { get; init; }
 public EsDailyEnabledStrategies Enabled { get; init; } = EsDailyEnabledStrategies.All;
 public EsDailyEnabledStrategies UnknownEnabledStrategies { get; init; }
 public EsDailyRouterWave Bull { get; init; } = new();
 public EsDailyRouterWave Bear { get; init; } = new();
}

public sealed record EsDailyStrategyRoutingResult(EsDailyRouteKind Kind, string Code, string Description,
 EsDailyStrategyCode? Strategy = null, EsDailyRoutePurpose? Purpose = null, long? FinancialRevision = null)
{
 public bool IsSelected => Kind == EsDailyRouteKind.Selected;
}

