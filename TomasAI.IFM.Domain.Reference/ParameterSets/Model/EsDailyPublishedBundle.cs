using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;

namespace TomasAI.IFM.Domain.Reference.ParameterSets.Model;

/// <summary>Validates the closed published dependency graph before an ES/Daily session may activate.</summary>
public static class EsDailyPublishedBundle
{
    public static ParameterSetVersion[] Validate(ParameterSetVersion portfolio, IReadOnlyList<ParameterSetVersion> dependencies,
        DateOnly sessionDate, DateTime availableAtUtc)
    {
        ArgumentNullException.ThrowIfNull(portfolio); ArgumentNullException.ThrowIfNull(dependencies);
        if (availableAtUtc.Kind != DateTimeKind.Utc || sessionDate == default)
            throw new ArgumentException("ES_DAILY.BUNDLE_TIME_INVALID");
        var root = Require<EsDailyPortfolioParameterValue>(portfolio, portfolio.Reference, availableAtUtc).Value;
        if (!root.Enabled) throw new InvalidOperationException("ES_DAILY.PORTFOLIO_DISABLED");
        var expected = root.Strategies.Concat([root.Filter!, root.Guard!]).ToArray();
        if (dependencies.Count != expected.Length || dependencies.Select(x => x.Reference).Distinct().Count() != dependencies.Count)
            throw new InvalidOperationException("ES_DAILY.BUNDLE_DEPENDENCIES_MISMATCH");
        var selected = expected.Select(reference => dependencies.SingleOrDefault(x => x.Reference == reference)
            ?? throw new InvalidOperationException("ES_DAILY.BUNDLE_EXACT_VERSION_MISSING")).ToArray();
        var kinds = selected.Take(root.Strategies.Length).Select((version, index) =>
            Require<EsDailyStrategyParameterValue>(version, expected[index], availableAtUtc).Value.Kind).Order().ToArray();
        if (!EsDailyPolicyIds.SupportedKinds(kinds))
            throw new InvalidOperationException("ES_DAILY.BUNDLE_STRATEGY_KINDS_MISMATCH");
        _=EsDailyFlattenPolicy.RequireRegularMinute(selected.Take(root.Strategies.Length).Select(x=>((EsDailyStrategyParameterValue)x.Parameters!).Value));
        _ = Require<EsDailyFailureFilterParameterValue>(selected[root.Strategies.Length], root.Filter!, availableAtUtc);
        var guard = Require<EsDailyMorningGuardParameterValue>(selected[root.Strategies.Length + 1], root.Guard!, availableAtUtc).Value;
        if (guard.ForecastMonth != new DateOnly(sessionDate.Year, sessionDate.Month, 1))
            throw new InvalidOperationException("ES_DAILY.BUNDLE_GUARD_MONTH_MISMATCH");
        // Detach caller-owned arrays; publication facts cannot change after activation validation.
        return new[] { portfolio }.Concat(selected).Select(version => version with
        { Parameters = ParameterValueCodec.Snapshot(version.Parameters!) }).ToArray();
    }

    static T Require<T>(ParameterSetVersion version, ParameterVersionRef reference, DateTime atUtc) where T : ParameterSetValue
    {
        if (version.Reference != reference || version.ReferenceCodec != ParameterValueCodec.Codec
            || version.Status != ParameterVersionStatus.Published || version.PublishedAtUtc is not { } published
            || published.Kind != DateTimeKind.Utc || published > atUtc || version.RetiredAtUtc is not null
            || version.Parameters is not T values || values.SetId != reference.SetId || values.Version != reference.Version
            || ParameterValueCodec.Hash(values) != reference.PayloadSha256 || values.ComponentCode != reference.ComponentCode
            || new EsDailyParameterModel(reference.ComponentCode).ValidateTyped(values, version.SchemaVersion).Length != 0)
            throw new InvalidOperationException("ES_DAILY.BUNDLE_PUBLISHED_EVIDENCE_INVALID");
        return values;
    }
}
