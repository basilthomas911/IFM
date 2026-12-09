using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;

namespace TomasAI.IFM.Application.Backtesting.Worker.Sessions;

/// <summary>One capital allocation for the entire run, never a per-session reset.</summary>
public sealed record ReplayRangeAccount(string Alias, int PortfolioId, int FundId, string Currency,
    decimal InitialCapital, string FuturesCashPolicy);

/// <summary>One prospective dated epoch. The epoch is separate from the immutable
/// worker generation; actual native handoff must be acknowledged before admission.</summary>
public sealed record ReplaySessionSlice(long Sequence, Guid SessionEpoch, MarketSessionBounds ExchangeSession,
    ReplayEsDataset Market);

/// <summary>Frozen research-only ES/Daily source and account plan. Existing
/// single-session public inputs are deliberately unchanged by this new contract.</summary>
public sealed record ReplaySessionPlan(int Version, string Scope, ReplayGeneration Identity,
    DateOnly StartDate, DateOnly EndDateInclusive, string StrategyPresetSha256, ReplayRangeAccount Account,
    IReadOnlyList<EsDailyStrategyKind> Strategies, ReplayLocalFile InitialHistoryManifest,
    IReadOnlyList<ReplaySessionSlice> Sessions);

public sealed record ReplayExecutableQuoteEvidence(long Frames, long ExecutableQuoteFrames,
    DateTimeOffset FirstExecutableAtUtc, DateTimeOffset LastExecutableAtUtc);
public sealed record ReplaySessionPreflightEvidence(long Sequence, Guid SessionEpoch, DateOnly ValueDate,
    string Contract, DateOnly GuardCalibrationStart, DateOnly GuardCalibrationEndExclusive,
    int PriorEligibleSessionCount, ReplayExecutableQuoteEvidence Quotes,
    IReadOnlyList<string> VerifiedSourceSha256);

/// <summary>Read-only source preflight, not indicator readiness, actor preparation,
/// native handoff acceptance, a funding command or a trading-result qualification.
/// Runtime readers must reverify each immutable handle before consumption.</summary>
public sealed class ReplaySessionPlanPreflightReceipt
{
    internal ReplaySessionPlanPreflightReceipt(ReplaySessionPlan frozenPlan, string sha256,
        IReadOnlyList<DateOnly> prior, IReadOnlyList<ReplaySessionPreflightEvidence> sessions)
        => (FrozenPlan, FrozenPlanSha256, InitialHistoryValueDates, Sessions) = (frozenPlan, sha256, prior, sessions);
    public ReplaySessionPlan FrozenPlan { get; }
    public string FrozenPlanSha256 { get; }
    public IReadOnlyList<DateOnly> InitialHistoryValueDates { get; }
    public IReadOnlyList<ReplaySessionPreflightEvidence> Sessions { get; }
    public bool RuntimeHandoffQualified => false;
    public bool IndicatorReadinessQualified => false;
    public bool HistoricalTradeRoundTripsQualified => false;
}
