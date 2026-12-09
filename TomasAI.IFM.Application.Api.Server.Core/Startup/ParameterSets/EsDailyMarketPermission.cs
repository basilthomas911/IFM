using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Strategy.Contracts.Shared.Configuration;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.MarketCondition.Assessment;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Explicit market-permission authoring for a published ES/Daily portfolio.
/// Keeps the existing quote, feed, calendar and freshness gates; it supplies no entry signal.
/// Publication is a committed deployment effect, never a workflow cache fallback.</summary>
public static class EsDailyMarketPermission
{
    public const string Policy = "ES.Daily.MarketPermission.v1";

    /// <summary>Prepares only the resolved profile's existing recorded calendar
    /// authorities before handing its frozen command to the workflow. This reads
    /// owning projections; unavailable coverage remains unavailable to the gate.</summary>
    public static async Task PrepareInputsAsync(
        TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.MarketCondition.Model.MarketConditionEventRiskAdapter events,
        MarketConditionAssessmentBinding binding, DateTime atUtc, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(binding);
        binding.Validate();
        if (atUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("UTC permission preparation time is required.", nameof(atUtc));
        var p = binding.Parameters;
        _ = await events.WarmAsync(new()
        {
            HighImpactBeforeMinutes = p.HighImpactBeforeMinutes, HighImpactAfterMinutes = p.HighImpactAfterMinutes,
            RateDecisionBeforeMinutes = p.RateDecisionBeforeMinutes, RateDecisionAfterMinutes = p.RateDecisionAfterMinutes,
            RequiredEventCategories = ["HighImpact", "RateDecision"]
        }, atUtc, token).ConfigureAwait(false);
    }

    public static MarketConditionAssessmentParameterSet Create(EsDailyParameterReference portfolio, string strategyPolicy)
    {
        var stage = EsDailyFrozenRegime.Configuration(portfolio, strategyPolicy);
        var profile = new MarketConditionAssessmentParameterSet
        {
            SchemaVersion = 1,
            ParameterSetId = EsDailyExecutionCatalog.Id($"{Policy}/{stage.ParameterSetId:N}"),
            Version = 1,
            MarketProfileId = $"{Policy}/{stage.ParameterSetId:N}",
            InstrumentRoot = "ES", TargetHorizon = TimeFrameType.Daily,
            ReferencePolicy = "OnTheRun", CalendarBinding = "CME",
            HorizonProfile = new()
            {
                Horizon = TimeFrameType.Daily, RegimeProfileId = stage.ParameterSetId,
                RegimeProfileVersion = stage.Version, RegimeMaximumAgeSeconds = 120,
                ResultLifetimeSeconds = 30, SummaryTemplateVersion = "mc-assessment-v1"
            },
            Sources = [new("ReferenceQuote", true, 2), new("FeedHealth", true, 15),
                new("SessionCalendar", true, 60), new("EventRiskCalendar", true, 900),
                new("LastTrade", false, 5), new("NormalizedMovement", false, 15),
                new("VolatilityChange", false, 15)],
            FutureClockSkewSeconds = 2, SnapshotCaptureAttempts = 3,
            MaximumExecutionMilliseconds = 5000, TriggerMaximumAgeSeconds = 30,
            TickSize = .25m, HealthySpreadTicks = 1, DegradedSpreadTicks = 2,
            HealthyBestSize = 10, DegradedBestSize = 5,
            MovementStressThreshold = 1.50m, VolatilityChangeStressThreshold = .15m,
            CalendarDownloadMaximumAgeSeconds = 86400,
            HighImpactBeforeMinutes = 15, HighImpactAfterMinutes = 10,
            RateDecisionBeforeMinutes = 30, RateDecisionAfterMinutes = 20,
            EconomicCalendarDataset = "EconomicCalendar", EconomicCalendarProvider = "FMP",
            EconomicCalendarScopes = "ALL,US", CalendarCoveragePolicy = "FMP.CalendarCoverage.v1"
        };
        profile.Validate();
        return profile;
    }

    public static async Task<MarketConditionAssessmentBinding> ResolveAsync(IConfigurationDbReadContext database,
        EsDailyParameterReference portfolio, string strategyPolicy, DateTime atUtc, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(database);
        if (atUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("UTC permission selection time is required.", nameof(atUtc));
        var expected = Create(portfolio, strategyPolicy);
        var published = await database.GetEffectiveMarketConditionAssessmentAsync(atUtc,
            expected.MarketProfileId, "ES", TimeFrameType.Daily, token).ConfigureAwait(false);
        var hash = MarketConditionAssessmentHash.Parameters(expected);
        if (published is null || published.Status != ConfigurationParameterSetStatus.Published
            || published.EffectiveFromUtc is not { } effective || effective > atUtc
            || published.ParameterSet.ParameterSetId != expected.ParameterSetId
            || published.ParameterSet.Version != expected.Version
            || published.PayloadSha256 != hash
            || MarketConditionAssessmentHash.Parameters(published.ParameterSet) != hash)
            throw new InvalidOperationException("ES_DAILY.EXACT_PUBLISHED_MARKET_PERMISSION_REQUIRED");
        published.ParameterSet.Validate();
        var binding = new MarketConditionAssessmentBinding { Parameters = published.ParameterSet, PayloadSha256 = hash };
        binding.Validate();
        return binding;
    }
}
