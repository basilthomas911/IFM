namespace TomasAI.IFM.Application.Backtesting.Research;

/// <summary>Presentation value computed by the owning Research reducer; null is never silently zero.</summary>
public sealed record ResearchMetric(string? Value, string Unit, string Basis, string? UnavailableReason = null);
public sealed record ResearchRunIdentity(Guid RunId, int Generation, string SourceSha256, string ConfigurationSha256, string EngineSha256);
public sealed record ResearchCommissionRate(DateOnly EffectiveFrom, decimal CommissionPerContractPerSide);

/// <summary>Frozen simulation model, never an Application broker/accepted-fill contract.</summary>
public sealed record ResearchExecutionSnapshot(string Version, decimal Multiplier, decimal TickSize,
    decimal CommissionPerContractPerSide, decimal SlippageTicksPerSide, string SlippageTreatment, string FillRule, string SizingRule)
{
    public const string InFillPrice = "InFillPrice";
    public const string SeparateCost = "SeparateCost";
    public ResearchCommissionRate[] CommissionSchedule { get; init; } = [];
    public decimal? MarginRequirementPerContractUsd { get; init; }
    public double AnnualRiskFreeRate { get; init; }
}

public sealed record ResearchIndicatorContext(long ObservationNs, long BarEndNs, long AvailableNs,
    double? Ema20, double? Ema50, double? Ema200, double? Atr, string SourceIdentity, string? UnavailableReason = null);
public sealed record ResearchTradeContext
{
    public long? DcNs { get; init; }
    public long? SignalNs { get; init; }
    public decimal? DcPrice { get; init; }
    public double? LockedThreshold { get; init; }
    public decimal? InitialStopPrice { get; init; }
    public decimal? TargetPrice { get; init; }
    public ResearchIndicatorContext? AtDc { get; init; }
    public ResearchIndicatorContext? AtEntry { get; init; }
    public string[] ParameterReferences { get; init; } = [];
    public string? ExitReason { get; init; }
    public string[] Coverage { get; init; } = [];
}

/// <summary>Explicitly simulated fill; IDs belong only to this Research run.</summary>
public sealed record ResearchFill(string FillId, string PositionId, string Policy, string Contract, int Direction,
    string Kind, decimal Quantity, long TimeNs, DateOnly ValueDate, decimal Price, decimal CommissionUsd,
    decimal ModeledSlippageUsd = 0, ResearchTradeContext? Context = null);

public sealed record ResearchTrade(string PositionId, string Policy, string Contract, int Direction,
    decimal Quantity, decimal OpenQuantity, long EntryNs, long? ExitNs, decimal EntryPrice, decimal? ExitPrice,
    decimal FeesUsd, decimal ModeledSlippageUsd, decimal GrossUsd, decimal NetUsd, decimal UnrealizedUsd,
    string Status, string? Outcome, ResearchTradeContext? Context)
{
    public ResearchFill[] Fills { get; init; } = [];
}
public sealed record ResearchPricePoint(long TimeNs, decimal Price, string Contract);
public sealed record ResearchEquityPoint(long TimeNs, decimal ClosedEquityUsd, decimal MarkedEquityUsd, decimal DrawdownUsd)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public decimal? ClosedPnlUsd { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public decimal? MarkedPnlUsd { get; init; }
}
public sealed record ResearchMarker(long TimeNs, decimal Price, string Kind, string PositionId, string Policy);
public sealed record ResearchDailyEquity(DateOnly ValueDate, decimal OpeningEquityUsd, decimal ClosingEquityUsd,
    bool Complete, string? UnavailableReason);

/// <summary>Optional bounded display snapshot. The runner owns atomic files and physical 1 Hz pacing.</summary>
public sealed record ResearchSnapshot
{
    public int Version { get; init; } = 1;
    public string Mode { get; init; } = "Research";
    public Guid RunId { get; init; }
    public int Generation { get; init; } = 1;
    public long Sequence { get; init; }
    public string Status { get; init; } = "Running";
    public DateOnly RequestedStart { get; init; }
    public DateOnly RequestedEnd { get; init; }
    public long ThroughNs { get; init; }
    public ResearchRunIdentity Identity { get; init; } = null!;
    public ResearchExecutionSnapshot Execution { get; init; } = null!;
    public IReadOnlyDictionary<string, ResearchMetric> Metrics { get; init; } = new Dictionary<string, ResearchMetric>();
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, ResearchMetric>> PeriodMetrics { get; init; } = new Dictionary<string, IReadOnlyDictionary<string, ResearchMetric>>();
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, ResearchMetric>> StrategyMetrics { get; init; } = new Dictionary<string, IReadOnlyDictionary<string, ResearchMetric>>();
    public ResearchPricePoint[] PricePoints { get; init; } = [];
    public ResearchEquityPoint[] EquityPoints { get; init; } = [];
    public ResearchMarker[] Markers { get; init; } = [];
    public ResearchTrade[] Positions { get; init; } = [];
    public ResearchDailyEquity[] DailyEquity { get; init; } = [];
    public string[] Coverage { get; init; } = [];
    public string? Failure { get; init; }
}
