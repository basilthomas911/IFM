using System.Text.Json;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared;

namespace TomasAI.IFM.Domain.Reference.ParameterSets.Model;

/// <summary>Typed authoring and v1 compatibility validation for the three daily ES strategies.</summary>
public sealed class EsDailyParameterModel(string component) : IParameterComponentDescriptor
{
    public ParameterComponentSummary Summary => new("strategy-workflow", "Strategy Workflow", component,
        component, [1], true);

    public ParameterSetValue CreateTypedDraft(Guid setId)
    {
        if (setId == Guid.Empty) throw new ArgumentException("Parameter identity required", nameof(setId));
        return component switch
        {
            ParameterSchemaRegistry.EsDailyPortfolioComponent => ParameterSetValue.From(new EsDailyPortfolioParameterSet { ParameterSetId = setId }),
            ParameterSchemaRegistry.EsDailyStrategyComponent => ParameterSetValue.From(new EsDailyStrategyParameterSet { ParameterSetId = setId }),
            ParameterSchemaRegistry.EsDailyFailureFilterComponent => ParameterSetValue.From(new EsDailyFailureFilterParameterSet { ParameterSetId = setId }),
            ParameterSchemaRegistry.EsDailyMorningGuardComponent => ParameterSetValue.From(new EsDailyMorningGuardParameterSet { ParameterSetId = setId }),
            _ => throw new ArgumentException("PARAM.COMPONENT_UNSUPPORTED")
        };
    }

    public string CreateDraftPayload(Guid setId) => CreateTypedDraft(setId) switch
    {
        EsDailyPortfolioParameterValue x => JsonSerializer.Serialize(x.Value),
        EsDailyStrategyParameterValue x => JsonSerializer.Serialize(x.Value),
        EsDailyFailureFilterParameterValue x => JsonSerializer.Serialize(x.Value),
        EsDailyMorningGuardParameterValue x => JsonSerializer.Serialize(x.Value),
        _ => throw new InvalidOperationException("PARAM.COMPONENT_UNSUPPORTED")
    };

    public ParameterValidationIssue[] Validate(string payloadJson, int schemaVersion)
    {
        var structural = ParameterSchemaRegistry.Default.ValidateStructure(component, schemaVersion, payloadJson);
        if (structural.Length != 0) return structural;
        try { return ValidateTyped(ParameterHistoryReader.ReadValues(component, payloadJson), schemaVersion); }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidDataException)
        { return [new("PARAM.STRUCTURE_INVALID", "Payload", e.Message)]; }
    }

    public ParameterValidationIssue[] ValidateTyped(ParameterSetValue parameters, int schemaVersion)
    {
        if (parameters.ComponentCode != component || parameters.SchemaVersion != 1 || schemaVersion != 1)
            return [new("PARAM.SCHEMA_MISMATCH", "Parameters", "Exact ES Daily schema v1 required")];
        var errors = new List<ParameterValidationIssue>();
        void Require(bool valid, string path, string reason)
        { if (!valid) errors.Add(new("PARAM.ES_DAILY.INVALID", path, reason)); }
        Require(parameters.SetId != Guid.Empty && parameters.Version >= 0, "Identity", "Valid set identity/version required");
        EsDailyScope? scope = parameters switch
        {
            EsDailyPortfolioParameterValue x => x.Value.Scope,
            EsDailyStrategyParameterValue x => x.Value.Scope,
            EsDailyFailureFilterParameterValue x => x.Value.Scope,
            EsDailyMorningGuardParameterValue x => x.Value.Scope,
            _ => null
        };
        Require(scope is { Root: "ES", Horizon: TimeFrameType.Daily, Family: "Future", Currency: "USD", TickSize: .25m, Multiplier: 50m },
            "Scope", "Only USD ES outright futures with Daily horizon, tick .25 and multiplier 50 are supported");
        static bool Reference(ParameterVersionRef? r, string code) => r is { SetId: var id, Version: > 0, PayloadSha256.Length: 64 }
            && id != Guid.Empty && r.ComponentCode == code && r.PayloadSha256.All(Uri.IsHexDigit);
        switch (parameters)
        {
            case EsDailyPortfolioParameterValue x:
                var p = x.Value;
                Require(p.Environment == BrokerEnvironment.Emulator && EsDailyExecutionProfileModel.SupportedContractCap(p), "Execution", "Explicit emulator contract cap required: legacy one-contract or opted-in StoneX up to fifteen");
                Require(p.DetectorPolicy == EsDailyPolicyIds.Detector, "DetectorPolicy", "Original asymmetric detector required");
                Require(!string.IsNullOrWhiteSpace(p.AccountAlias) && p.FundId > 0 && p.PortfolioId > 0, "Account", "Exact funded account/portfolio ownership required");
                Require(p.Strategies is { Length: 3 or 4 } && p.Strategies.All(r => Reference(r, ParameterSchemaRegistry.EsDailyStrategyComponent))
                    && p.Strategies.Select(r => r.SetId).Distinct().Count() == p.Strategies.Length, "Strategies", "Three legacy or four distinct exact strategy versions required");
                Require(Reference(p.Filter, ParameterSchemaRegistry.EsDailyFailureFilterComponent) && Reference(p.Guard, ParameterSchemaRegistry.EsDailyMorningGuardComponent), "Dependencies", "Exact filter and guard versions required");
                errors.AddRange(EsDailyExecutionProfileModel.Validate(p));
                break;
            case EsDailyStrategyParameterValue x:
                var s = x.Value;
                Require(Enum.IsDefined(s.Kind) && s.DetectorPolicy == EsDailyPolicyIds.Detector, "Policy", "Known strategy and original asymmetric calculation required");
                Require(s.BullishAtrFloor == 10 && s.BearishThreshold == 15 && s.EarlyEntryFraction == .15m && s.EntryFraction == (s.Kind == EsDailyStrategyKind.MorningBear ? .5m : .25m)
                    && s.TrailFraction == 1 && s.TargetFraction == .5m, "Geometry", "v1 must preserve tested thresholds, entries and full-threshold trails");
                Require(s.Kind == EsDailyStrategyKind.MorningBear ? s.MorningBear is { IsResearchedPolicy: true } : s.MorningBear is null,
                    "MorningBear", "Only the morning bearish policy accepts the researched ATR10/cash drawdown2000 parameters");
                var expected = s.Kind switch
                {
                    EsDailyStrategyKind.MorningBear => new[] { new EsDailyWindow(570, 660) },
                    EsDailyStrategyKind.MorningBull => new[] { new EsDailyWindow(570, 660) },
                    EsDailyStrategyKind.AfternoonBullFade => [new(810, 900)],
                    EsDailyStrategyKind.AfternoonBearExtension => [new(810, 945)],
                    _ => []
                };
                var matchesCurrent = s.EntryWindows is not null && s.EntryWindows.SequenceEqual(expected);
                var matchesHistoricalSplit = s.Kind == EsDailyStrategyKind.AfternoonBearExtension
                    && s.EntryWindows is not null && s.EntryWindows.SequenceEqual(new[] { new EsDailyWindow(810, 900), new EsDailyWindow(900, 945) });
                Require(matchesCurrent || matchesHistoricalSplit, "EntryWindows", "Exact current Eastern windows or explicit historical split Bear Extension windows required");
                Require(EsDailyFlattenPolicy.Supported(s.FlattenMinute,s.ShortenedFlattenMinute), "Flatten", "Published 15:45 or historical 15:55 regular cutoff and 12:45 shortened cutoff required");
                break;
            case EsDailyFailureFilterParameterValue x:
                var f = x.Value;
                Require(f.Policy == EsDailyPolicyIds.Filter && f.PriorSessions == 5 && f.FailureCutoff == .5 && f.ActivityCutoff == 1
                    && f.ContinuationEfficiencyCutoff == .10 && f.FadeEfficiencyCutoff == .50 && f.WindowSeconds == 30
                    && f.BaselineSeconds == 1800 && f.MinimumCoverageSeconds == 900 && f.GapSeconds == 60
                    && f.MaximumGapVolumeShare == .05 && f.InsufficientHistoryKeepsBaseline,
                    "Filter", "Exact frozen H2 v1 rules and visible insufficient-history fallback required");
                break;
            case EsDailyMorningGuardParameterValue x:
                var g = x.Value;
                var validMonth = g.ForecastMonth.Year is >= 1971 and <= 2260 && g.ForecastMonth.Day == 1;
                Require(g.Policy == EsDailyPolicyIds.Guard && validMonth
                    && g.HistoryStart == g.ForecastMonth.AddMonths(-6) && g.HistoryEndExclusive == g.ForecastMonth,
                    "History", "Six previous completed calendar months required");
                Require(g.HistoryFenceHash is { Length: 64 } && g.HistoryFenceHash.All(Uri.IsHexDigit) && g.CalculationEventId != Guid.Empty
                    && g.HistoryWaves > 0 && g.Signal15Samples > 0 && g.Signal15Samples <= g.HistoryWaves,
                    "Evidence", "Committed calculation and complete nonempty history required");
                var values = new[] { g.AtrQ40, g.EfficiencyQ40, g.VwapQ80, g.RthReturnQ80, g.DownsideQ60 };
                Require(values.All(double.IsFinite) && g.AtrQ40 > 0 && g.EfficiencyQ40 is >= 0 and <= 1 && g.DownsideQ60 >= 0,
                    "Cutoffs", "Finite validated reference quantiles required");
                Require(g.SourceLineage is "RawWithInitialBarCalibration.v1" or "CompletedSecondBars.v1", "SourceLineage", "Explicit tested guard source lineage required");
                var startNs = !validMonth ? 0 : checked((g.ForecastMonth.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).Ticks - DateTime.UnixEpoch.Ticks) * 100);
                Require(g.MaximumEvidenceNs > 0 && g.MaximumEvidenceNs < startNs, "MaximumEvidenceNs", "History evidence must precede the forecast month");
                break;
        }
        return errors.ToArray();
    }
}
