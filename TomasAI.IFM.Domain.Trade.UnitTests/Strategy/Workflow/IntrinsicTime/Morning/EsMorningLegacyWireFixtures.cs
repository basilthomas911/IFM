using MessagePack;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.Morning;

/// <summary>Frozen pre-morning contract shapes, independently serialized by the standard generated resolver.</summary>
[MessagePackObject]
public sealed record OriginalDailyEntry
{
    [Key(0)] public string Policy { get; init; } = default!;
    [Key(1)] public Guid DcTriggerId { get; init; } = default!;
    [Key(2)] public string ContractId { get; init; } = default!;
    [Key(3)] public DateOnly ValueDate { get; init; } = default!;
    [Key(4)] public DateTime DcAtUtc { get; init; } = default!;
    [Key(5)] public decimal DcPrice { get; init; } = default!;
    [Key(6)] public decimal Threshold { get; init; } = default!;
    [Key(7)] public DailyItiAtrThreshold? Atr { get; init; } = default!;
    [Key(8)] public bool Consumed { get; init; } = default!;
    [Key(9)] public int LifecycleVersion { get; init; } = default!;
    [Key(10)] public Guid? OpeningWorkflowId { get; init; } = default!;
    [Key(11)] public Guid? OpeningDcTriggerId { get; init; } = default!;
    public static OriginalDailyEntry From(DailyFuturesEntryState value) => new()
    {
        Policy = value.Policy,
        DcTriggerId = value.DcTriggerId,
        ContractId = value.ContractId,
        ValueDate = value.ValueDate,
        DcAtUtc = value.DcAtUtc,
        DcPrice = value.DcPrice,
        Threshold = value.Threshold,
        Atr = value.Atr,
        Consumed = value.Consumed,
        LifecycleVersion = value.LifecycleVersion,
        OpeningWorkflowId = value.OpeningWorkflowId,
        OpeningDcTriggerId = value.OpeningDcTriggerId,
    };
}

[MessagePackObject]
public sealed record OriginalPosition
{
    [Key(0)] public ushort SchemaVersion { get; init; } = default!;
    [Key(1)] public StrategyPositionId Id { get; init; } = default!;
    [Key(2)] public TradeStrategyKind StrategyKind { get; init; } = default!;
    [Key(3)] public StrategyPositionPhase Phase { get; init; } = default!;
    [Key(4)] public long PositionSequence { get; init; } = default!;
    [Key(5)] public long RouteGeneration { get; init; } = default!;
    [Key(6)] public StrategyPositionLeg[] Legs { get; init; } = default!;
    [Key(7)] public decimal MarketValue { get; init; } = default!;
    [Key(8)] public decimal UnrealizedPnl { get; init; } = default!;
    [Key(9)] public decimal RealizedPnl { get; init; } = default!;
    [Key(10)] public DateTime AsOfUtc { get; init; } = default!;
    [Key(11)] public bool IsOpen { get; init; } = default!;
    [Key(12)] public ExecutionFillEvidence[] ClosingFills { get; init; } = default!;
    [Key(13)] public DateOnly ValueDate { get; init; } = default!;
    [Key(14)] public DateOnly LatestSealedValueDate { get; init; } = default!;
    [Key(15)] public DateTime LastMarketObservationUtc { get; init; } = default!;
    [Key(16)] public DateTime? CloseBoundaryUtc { get; init; } = default!;
    [Key(17)] public decimal DailyOpeningPnl { get; init; } = default!;
    [Key(18)] public decimal DailyPnlPoints { get; init; } = default!;
    [Key(19)] public DateTime HistoryAsOfUtc { get; init; } = default!;
    [Key(20)] public long HistoryPositionSequence { get; init; } = default!;
    [Key(21)] public StrategyPositionHistoryValuation? HistoryValuation { get; init; } = default!;
    [Key(22)] public decimal? DailyPnl { get; init; } = default!;
    [Key(23)] public decimal? ContractCashMultiplier { get; init; } = default!;
    [Key(24)] public decimal? OpeningCommission { get; init; } = default!;
    [Key(25)] public DateOnly? OpeningValueDate { get; init; } = default!;
    [Key(26)] public OriginalDailyEntry? DailyFuturesEntry { get; init; } = default!;
    [Key(27)] public StoredPositionClosingQuote[]? EndOfDayClosingQuotes { get; init; } = default!;
    public static OriginalPosition From(StrategyPositionSnapshot value) => new()
    {
        SchemaVersion = value.SchemaVersion,
        Id = value.Id,
        StrategyKind = value.StrategyKind,
        Phase = value.Phase,
        PositionSequence = value.PositionSequence,
        RouteGeneration = value.RouteGeneration,
        Legs = value.Legs,
        MarketValue = value.MarketValue,
        UnrealizedPnl = value.UnrealizedPnl,
        RealizedPnl = value.RealizedPnl,
        AsOfUtc = value.AsOfUtc,
        IsOpen = value.IsOpen,
        ClosingFills = value.ClosingFills,
        ValueDate = value.ValueDate,
        LatestSealedValueDate = value.LatestSealedValueDate,
        LastMarketObservationUtc = value.LastMarketObservationUtc,
        CloseBoundaryUtc = value.CloseBoundaryUtc,
        DailyOpeningPnl = value.DailyOpeningPnl,
        DailyPnlPoints = value.DailyPnlPoints,
        HistoryAsOfUtc = value.HistoryAsOfUtc,
        HistoryPositionSequence = value.HistoryPositionSequence,
        HistoryValuation = value.HistoryValuation,
        DailyPnl = value.DailyPnl,
        ContractCashMultiplier = value.ContractCashMultiplier,
        OpeningCommission = value.OpeningCommission,
        OpeningValueDate = value.OpeningValueDate,
        DailyFuturesEntry = value.DailyFuturesEntry is null ? null : OriginalDailyEntry.From(value.DailyFuturesEntry),
        EndOfDayClosingQuotes = value.EndOfDayClosingQuotes,
    };
}
