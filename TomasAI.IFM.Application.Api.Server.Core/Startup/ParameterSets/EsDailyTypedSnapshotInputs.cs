using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Immutable references for capture. Prepared facts never grant authority over an actual financial owner.</summary>
public sealed record EsDailyTypedSnapshotInputs(EsDailySnapshotSourceView? Source, IReadOnlyList<EsDailySnapshotAuxiliaryPublication> Publications)
{
    public bool FinancialExecutionDisabled { get; init; }
    public TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing.EsDailyEnabledStrategies EnabledStrategies {get;init;}=TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing.EsDailyEnabledStrategies.All;
    public EsDailyTypedPreparedSourceCoordinate? PreparedSource { get; init; }
    public EsDailyTypedNativeOrigin? NativeOrigin { get; init; }
    public EsDailyTypedRamOrigin? RamOrigin { get; init; }
    public string? FinancialBlockReason { get; init; }
    public TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime.EsDailyWaveFinancialInput? WaveFinancialInput { get; init; }
    public static EsDailyTypedSnapshotInputs WithActualFinancialAuthority(EsDailySnapshotCaptureTrigger trigger,
        EsDailySnapshotSourceView? source, IReadOnlyList<EsDailySnapshotAuxiliaryPublication> prepared,
        IEnumerable<EsDailyAuthorizedSnapshotProjection> configurations, EsDailySnapshotAuxiliaryPublication? actualFinancial)
    {
        ArgumentNullException.ThrowIfNull(trigger);
        ArgumentNullException.ThrowIfNull(prepared);
        ArgumentNullException.ThrowIfNull(configurations);
        var key = EsDailyCapturedRiskAuthorityCodec.ExtensionKey;
        var publications = prepared.Select(p => !p.Targets.Values.Any(t => t.Extensions.ContainsKey(key)) ? p : p with
        {
            Targets = p.Targets.ToImmutableDictionary(t => t.Key, t => t.Value with { Extensions = t.Value.Extensions.Remove(key) })
        }).ToList();
        if (source is not null && source.Targets.Values.Any(t => t.Extensions.ContainsKey(key) ||
            t.FinancialObservation.Value is not null || t.FinancialObservation.Status == EsDailyFieldStatus.Present)) source = source with
        {
            Targets = source.Targets.ToImmutableDictionary(t => t.Key, t => t.Value with
            {
                Extensions = t.Value.Extensions.Remove(key),
                FinancialObservation = new()
                {
                    Status = EsDailyFieldStatus.NotCaptured,
                    Reason = "Current financial inputs are captured in ES.Daily.CapturedRiskSizingAuthority.v1; supplied legacy financial diagnostics are not reused."
                }
            })
        };
        foreach (var configuration in configurations)
        foreach (var publication in EsDailySnapshotPreparationProjection.CreateIndependent(configuration, trigger))
        {
            // Configuration-only Missing markers must not overwrite independent guard/H2 history.
            var targets = publication.Targets.ToImmutableDictionary(t => t.Key, t => new EsDailySnapshotAuxiliaryTarget
            {
                Configuration = t.Value.Configuration, Catalog = t.Value.Catalog, Extensions = t.Value.Extensions.Remove(key)
            });
            if (targets.Values.Any(t => t.Configuration is not null || t.Catalog is not null || !t.Extensions.IsEmpty))
                publications.Add(publication with { Targets = targets });
        }
        // A failed actual-owner observation leaves authority absent, never reuses supplied account data.
        if (actualFinancial is not null) publications.Add(actualFinancial);
        return new(source, publications.ToArray());
    }
}
