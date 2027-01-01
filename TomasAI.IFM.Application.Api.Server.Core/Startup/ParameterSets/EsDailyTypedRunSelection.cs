using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>One cold immutable Run-selection overlay. Published policy/authority is not rewritten;
/// deselection is explicit data consumed by the existing five operators, not a capture gate.</summary>
public static class EsDailyTypedRunSelection
{
    public static IReadOnlyList<EsDailySnapshotAuxiliaryPublication> Apply(
        IReadOnlyList<EsDailySnapshotAuxiliaryPublication> publications, IEnumerable<EsDailyStrategyCode> selected)
    {
        var choices = selected.ToHashSet();
        if (choices.Count == 0 || choices.Any(s => !Enum.IsDefined(s))) throw new ArgumentException("Explicit supported strategy selection required.");
        return publications.Select(p => p with
        {
            Targets = p.Targets.ToImmutableDictionary(t => t.Key, t => t.Value with
            {
                Configuration = !choices.Contains(t.Key) && t.Value.Configuration?.Value is { } config
                    ? t.Value.Configuration with { Value = config with { Enabled = EsDailyField<EsDailyFlag>.Present(new(false)) } }
                    : t.Value.Configuration,
                Extensions = t.Value.Extensions.SetItem("Resident.RunSelection.v1", new EsDailyCanonicalValue.Boolean(choices.Contains(t.Key)))
            })
        }).ToArray();
    }
}
