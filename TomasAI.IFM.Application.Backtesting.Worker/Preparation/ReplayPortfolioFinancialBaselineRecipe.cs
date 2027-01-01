using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;

namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;

/// <summary>Frozen financial authoring settings, independent of the user's explicit
/// run capital. Produces ordinary models only; it never posts money or grants spending.</summary>
public sealed record ReplayPortfolioFinancialBaselineRecipe(int Version, Guid BaselineIdentity,
    int PortfolioId, int FundId, int PolicyId, int BookId, string AccountAlias,
    ReplayFinancialRiskLimits Limits, ReplayFinancialChartIds ChartIds, DateOnly PeriodStart,
    DateOnly PeriodEnd, DateTime EffectiveFromUtc, DateTime ExpiresAtUtc, string FuturesCashPolicy)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? CapitalPolicyVersion { get; init; }

    public void Validate()
    {
        if (Version != 1 || BaselineIdentity == Guid.Empty || PortfolioId <= 0 || FundId <= 0 || PolicyId <= 0 || BookId <= 0
            || string.IsNullOrWhiteSpace(AccountAlias) || Limits is null || ChartIds is null
            || PeriodStart == default || PeriodEnd < PeriodStart || PeriodEnd.Year != PeriodStart.Year
            || EffectiveFromUtc.Kind != DateTimeKind.Utc || ExpiresAtUtc.Kind != DateTimeKind.Utc || ExpiresAtUtc <= EffectiveFromUtc
            || FuturesCashPolicy is not (FuturesCashAccountingPolicy.LegacyPrincipal or FuturesCashAccountingPolicy.IntradayEsVariationMargin)
            || (CapitalPolicyVersion is null ? Limits.MaximumContracts != 1
                : CapitalPolicyVersion != EsDailyCapitalPolicy.StoneXVersion || Limits.MaximumContracts is < 1 or > 15
                    || FuturesCashPolicy != FuturesCashAccountingPolicy.IntradayEsVariationMargin)
            || Limits.MaximumOpenPositions != 1
            || Limits.ProtectedReserveUsd < 0 || Limits.MaximumRiskPerTradeUsd <= 0 || Limits.MaximumAggregateRiskUsd <= 0
            || Limits.MaximumMarginUsd <= 0 || Limits.MaximumGrossNotionalUsd <= 0 || Limits.MaximumDrawdownUsd <= 0)
            throw new InvalidDataException("BACKTEST.FINANCIAL.EXPLICIT_RECIPE_REQUIRED");
        int[] chart = [ChartIds.Cash, ChartIds.Equity, ChartIds.Expense, ChartIds.Asset, ChartIds.UnrealizedPnl, ChartIds.RealizedPnl];
        if (chart.Any(id => id <= 0) || chart.Distinct().Count() != chart.Length)
            throw new InvalidDataException("BACKTEST.FINANCIAL.EXPLICIT_CHART_REQUIRED");
    }

    public ReplayPortfolioFinancialBaseline Author(decimal initialCapitalUsd,
        IReadOnlyList<StoredStrategyCatalogDefinition> publishedDeployments, bool includeMorningBear = false)
    {
        Validate(); ValidateCapital(initialCapitalUsd);
        return ReplayPortfolioFinancialBaselineBuilder.Create(BaselineIdentity, PortfolioId, FundId, PolicyId, BookId,
            AccountAlias, initialCapitalUsd, Limits, ChartIds, PeriodStart, PeriodEnd, EffectiveFromUtc, ExpiresAtUtc,
            publishedDeployments, FuturesCashPolicy, includeMorningBear, CapitalPolicyVersion);
    }

    /// <summary>Creates the exact capability descriptor before host composition.
    /// The authority still requires the admitted run frame and normal source fences.</summary>
    public ReplayOpeningCapitalGrant CreateOpeningGrant(decimal initialCapitalUsd, DateOnly valueDate,
        string frozenInputSha256, Guid openingOperationId, Guid openingSourceEventId, Guid qualificationOperationId)
    {
        Validate(); ValidateCapital(initialCapitalUsd);
        if (valueDate < PeriodStart || valueDate > PeriodEnd || frozenInputSha256 is not { Length: 64 }
            || !frozenInputSha256.All(char.IsAsciiHexDigitLower)
            || openingOperationId == Guid.Empty || openingSourceEventId == Guid.Empty || qualificationOperationId == Guid.Empty
            || new[] { openingOperationId, openingSourceEventId, qualificationOperationId }.Distinct().Count() != 3)
            throw new InvalidDataException("BACKTEST.FINANCIAL.EXACT_OPENING_IDENTITY_REQUIRED");
        return new(PortfolioId, BookId, FundId, AccountAlias, "USD", initialCapitalUsd, valueDate,
            openingOperationId, openingSourceEventId, frozenInputSha256, qualificationOperationId);
    }

    void ValidateCapital(decimal initialCapitalUsd)
    {
        if (initialCapitalUsd <= 0 || initialCapitalUsd <= Limits.ProtectedReserveUsd)
            throw new InvalidDataException("BACKTEST.FINANCIAL.EXPLICIT_CAPITAL_REQUIRED");
    }
}
