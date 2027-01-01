using System.Collections.Immutable;
using System.Text.Json;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.OrderComposition;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Explicit cold authoring for a fresh isolated published execution graph.
/// No setting changes an existing publication or bypasses ordinary composition.</summary>
public static class EsDailyExecutionPricingAuthoring
{
    public const string ConfigurationKey = "EsDailyExecutionAuthoring:MidpointToNaturalFraction";

    public static EsDailyExecutionDraft Apply(EsDailyExecutionDraft draft, decimal? fraction)
    {
        if (fraction is null) return draft;
        if (fraction is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(fraction));
        var replaced = 0;
        var definitions = draft.Definitions.Select(definition =>
        {
            if (definition.Key.Kind != StrategyCatalogKind.ParameterSet ||
                !definition.Code.EndsWith("CompositionRules", StringComparison.Ordinal)) return definition;
            var rules = CompositionRulesContract.Read(definition.Settings.GetRawText());
            rules = rules with { VariantRules = rules.VariantRules.Select(row => row with
                { BaseParameters = row.BaseParameters with { MidpointToNaturalFraction = fraction.Value } }).ToImmutableArray() };
            CompositionRulesContract.Validate(rules);
            replaced++;
            return definition with { Settings = JsonSerializer.SerializeToElement(rules) };
        }).ToArray();
        if (replaced != 1) throw new InvalidOperationException("ES_DAILY.EXACT_COMPOSITION_PRICING_AUTHORING_REQUIRED");
        return draft with { Definitions = definitions };
    }
}
