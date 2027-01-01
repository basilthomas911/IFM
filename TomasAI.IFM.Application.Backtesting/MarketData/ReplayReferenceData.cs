using TomasAI.IFM.Application.Backtesting.CaseData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Framework.MarketData.ReferenceData;
using TomasAI.IFM.Shared.MarketData.Contracts;

namespace TomasAI.IFM.Application.Backtesting.MarketData;

public sealed record ReplayReferenceSource(HarnessSource Source, DateOnly FromInclusive, DateOnly ToInclusive);
public sealed record ReplayReferenceDataPackage(string PackageRoot, ReplayReferenceSource Calendar, ReplayReferenceSource Treasury,
    TreasuryRateConversionPolicy TreasuryConvention,TomasAI.IFM.Application.MarketData.Pricing.TreasuryPublicationPolicy TreasuryPublications);
public sealed record ReplayReferenceServiceBinding(ReplayReferenceData Source,
    Func<CancellationToken,Task<TomasAI.IFM.Application.MarketData.Pricing.TreasuryPricingResult>> WarmTreasury);

/// <summary>Original reference observations, available at their recorded publication cuts.
/// Query date coverage is explicit: scheduled future calendar events are distinct from their earlier publication time.</summary>
public sealed class ReplayReferenceData : IEconomicCalendar, ITreasuryCurve, ITreasuryCurveIdentity,
    TomasAI.IFM.Shared.EventModelActor.Contracts.IReplayClockBinding
{
    readonly ReplayTimeProvider clock;
    readonly HarnessArchive<EconomicCalendarEntry> calendar;
    readonly HarnessArchive<TreasuryCurveSnapshot> treasury;
    readonly ReplayReferenceSource calendarScope, treasuryScope;
    readonly TreasuryRateConversionPolicy convention;
    public string DownloadLogProvider => convention.Source;
    public TimeProvider BusinessClock => clock;

    public ReplayReferenceData(ReplayReferenceDataPackage package, ReplayTimeProvider clock)
    {
        this.clock=clock;
        if (package.Calendar.Source.Kind!=HarnessSourceKind.EconomicCalendar || package.Treasury.Source.Kind!=HarnessSourceKind.TreasuryCurves
            || package.Calendar.Source.Schema!="EconomicCalendarEntry.v1"||package.Treasury.Source.Schema!="TreasuryCurveSnapshot.v1"
            || package.Calendar.FromInclusive>package.Calendar.ToInclusive || package.Treasury.FromInclusive>package.Treasury.ToInclusive)
            throw new InvalidDataException("REPLAY.REFERENCE.SOURCE_SCOPE");
        calendar=HarnessArchive<EconomicCalendarEntry>.Open(package.PackageRoot,package.Calendar.Source);
        treasury=HarnessArchive<TreasuryCurveSnapshot>.Open(package.PackageRoot,package.Treasury.Source);
        calendarScope=package.Calendar with {Source=calendar.Source};treasuryScope=package.Treasury with {Source=treasury.Source};
        convention=package.TreasuryConvention;
    }
    void Require(ReplayReferenceSource source,DateOnly first,DateOnly last)
    {
        if(first>last||first<source.FromInclusive||last>source.ToInclusive||source.Source.AvailableAtUtc>clock.GetUtcNow())
            throw new ReplayNoCoverageException("OriginalReferenceQueryCoverage:"+source.Source.Id);
    }
    public Task<IReadOnlyList<EconomicCalendarEntry>> GetAsync(DateOnly fromInclusive,DateOnly toInclusive,
        IReadOnlySet<string>? countryCodes=null,CancellationToken cancellationToken=default)
    {
        cancellationToken.ThrowIfCancellationRequested();Require(calendarScope,fromInclusive,toInclusive);
        if(countryCodes?.Any(country=>!calendarScope.Source.Contracts.Contains(country,StringComparer.OrdinalIgnoreCase))==true)
            throw new ReplayNoCoverageException("OriginalCalendarCountryCoverage");
        var rows=calendar.ReadAvailable(clock.GetUtcNow());
        if(rows.Any(row=>row.Frame!="EconomicCalendarEntry.v1"||row.SchemaVersion!=1||row.SourceUtc!=row.Value.RetrievedAtUtc || row.Value.EventTimeUtc.Offset!=TimeSpan.Zero
            || row.Value.RetrievedAtUtc.Offset!=TimeSpan.Zero || row.Contract!=row.Value.CountryCode
            || string.IsNullOrWhiteSpace(row.Value.EventName)||string.IsNullOrWhiteSpace(row.Value.Source)
            || row.Value.EventTimeUtc>clock.GetUtcNow()&&row.Value.Actual is not null))
            throw new InvalidDataException("REPLAY.REFERENCE.CALENDAR_PROVENANCE");
        var countries=countryCodes?.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result=rows.GroupBy(row=>(row.Value.EventTimeUtc,row.Value.CountryCode,row.Value.EventName))
            .Select(group=>group.OrderBy(row=>row.AvailableAtUtc).ThenBy(row=>row.Sequence).Last().Value)
            .Where(row=>DateOnly.FromDateTime(row.EventTimeUtc.UtcDateTime)>=fromInclusive
                &&DateOnly.FromDateTime(row.EventTimeUtc.UtcDateTime)<=toInclusive
                &&(countries is null||countries.Count==0||countries.Contains(row.CountryCode)))
            .OrderBy(row=>row.EventTimeUtc).ThenBy(row=>row.CountryCode,StringComparer.Ordinal).ThenBy(row=>row.EventName,StringComparer.Ordinal).ToArray();
        return Task.FromResult<IReadOnlyList<EconomicCalendarEntry>>(result);
    }
    TreasuryCurveSnapshot[] Curves()
    {
        var rows=treasury.ReadAvailable(clock.GetUtcNow());
        if(rows.Any(row=>row.Frame!="TreasuryCurveSnapshot.v1"||row.SchemaVersion!=1||row.SourceUtc!=row.Value.RetrievedAtUtc||row.Value.RetrievedAtUtc.Offset!=TimeSpan.Zero
            ||row.Contract!=row.Value.CountryCode+"/"+row.Value.CurrencyCode
            ||row.Value.ValueDate>DateOnly.FromDateTime(row.SourceUtc.UtcDateTime)||row.Value.Source!=convention.Source
            ||row.Value.Rates is null||row.Value.Rates.Select(rate=>rate.Tenor).Distinct().Count()!=row.Value.Rates.Count))
            throw new InvalidDataException("REPLAY.REFERENCE.TREASURY_PROVENANCE");
        return rows.GroupBy(row=>(row.Value.CountryCode,row.Value.CurrencyCode,row.Value.ValueDate))
            .Select(group=>group.OrderBy(row=>row.AvailableAtUtc).ThenBy(row=>row.Sequence).Last().Value)
            .OrderBy(row=>row.ValueDate).ThenBy(row=>row.CountryCode,StringComparer.Ordinal).ThenBy(row=>row.CurrencyCode,StringComparer.Ordinal).ToArray();
    }
    public Task<TreasuryCurveSnapshot?> GetLatestAsync(DateOnly asOfDate,CancellationToken cancellationToken=default)
    {
        cancellationToken.ThrowIfCancellationRequested();Require(treasuryScope,asOfDate,asOfDate);
        // The package describes one sovereign/currency series; ambiguity must not select an arbitrary curve.
        var rows=Curves().Where(row=>row.ValueDate<=asOfDate).ToArray();
        if(rows.Select(row=>(row.CountryCode,row.CurrencyCode)).Distinct().Count()>1)
            throw new ReplayNoCoverageException("UniqueTreasurySeries");
        return Task.FromResult(rows.LastOrDefault());
    }
    public Task<IReadOnlyList<TreasuryCurveSnapshot>> GetRangeAsync(DateOnly fromInclusive,DateOnly toInclusive,CancellationToken cancellationToken=default)
    {
        cancellationToken.ThrowIfCancellationRequested();Require(treasuryScope,fromInclusive,toInclusive);
        return Task.FromResult<IReadOnlyList<TreasuryCurveSnapshot>>(Curves().Where(row=>row.ValueDate>=fromInclusive&&row.ValueDate<=toInclusive).ToArray());
    }
    public TreasuryContinuousRateResult GetContinuouslyCompoundedAnnualRate(TreasuryCurveSnapshot snapshot,TreasuryTenor tenor,TreasuryRateConversionPolicy policy)
        => policy==convention && snapshot.Source==convention.Source
            ? TreasuryRateConversion.Convert(snapshot,tenor,policy) : TreasuryContinuousRateResult.Failed("TreasuryConventionUnverified");
}
