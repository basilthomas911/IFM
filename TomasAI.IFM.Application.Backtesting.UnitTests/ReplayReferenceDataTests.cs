using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseData;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Framework.MarketData.ReferenceData;
using TomasAI.IFM.Shared.MarketData.Contracts;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ReplayReferenceDataTests
{
    internal sealed class Fixture : IDisposable
    {
        public readonly string Root=Path.Combine(Path.GetTempPath(),"ifm-reference-data-"+Guid.NewGuid().ToString("N"));
        public readonly ReplayTimeProvider Clock=new(DateTimeOffset.Parse("2026-11-04T14:30:00Z"),new(Guid.NewGuid(),1));
        public readonly ReplayReferenceDataPackage Package;
        public Fixture(bool futureActual=false)
        {
            Directory.CreateDirectory(Root);var eventAt=Clock.GetUtcNow().AddMinutes(5);var announced=Clock.GetUtcNow().AddHours(-1);
            var entry=new EconomicCalendarEntry(eventAt,"US","Controlled release",futureActual?"999":null,"100","98","High",null,null,null,announced,"controlled-provider");
            var calendar=Write("calendar",HarnessSourceKind.EconomicCalendar,"EconomicCalendarEntry.v1",new[]{
                new HarnessObservation<EconomicCalendarEntry>("US","EconomicCalendarEntry.v1",1,announced,announced,1,"controlled.v1",entry),
                new("US","EconomicCalendarEntry.v1",2,eventAt,eventAt.AddMinutes(1),1,"controlled.v1",entry with {Actual="101",RetrievedAtUtc=eventAt})});
            var at=Clock.GetUtcNow().AddHours(-16);var curve=new TreasuryCurveSnapshot(new(2026,11,3),new[]{new TreasuryRatePoint(TreasuryTenor.OneMonth,4.25m)},at,UsTreasuryCurve.Source);
            var treasury=Write("treasury",HarnessSourceKind.TreasuryCurves,"TreasuryCurveSnapshot.v1",new[]{
                new HarnessObservation<TreasuryCurveSnapshot>("US/USD","TreasuryCurveSnapshot.v1",1,at,at,1,"controlled.v1",curve)});
            Package=new(Root,new(calendar,new(2026,11,3),new(2026,11,5)),new(treasury,new(2026,11,3),new(2026,11,5)),
                UsTreasuryCurve.ConversionPolicy,UsTreasuryPublicationCalendar.Default2026);
        }
        HarnessSource Write<T>(string id,HarnessSourceKind kind,string schema,HarnessObservation<T>[] rows)
        {
            var bytes=JsonSerializer.SerializeToUtf8Bytes(rows);File.WriteAllBytes(Path.Combine(Root,id+".json"),bytes);
            return new(id,kind,id+".json",bytes.Length,Convert.ToHexStringLower(SHA256.HashData(bytes)),schema,"controlled.v1",
                rows.Select(row=>row.Contract).Distinct().ToArray(),Clock.GetUtcNow().AddDays(-2),Clock.GetUtcNow().AddDays(2),rows.Min(row=>row.AvailableAtUtc));
        }
        public ReplayReferenceData Source()=>new(Package,Clock);
        public void Dispose()=>Directory.Delete(Root,true);
    }
    [Fact]
    public async Task Known_future_release_is_visible_but_its_later_actual_value_waits_for_original_availability()
    {
        using var f=new Fixture();var source=f.Source();var day=new DateOnly(2026,11,4);
        var before=Assert.Single(await source.GetAsync(day,day,new HashSet<string>{"us"}));Assert.Null(before.Actual);Assert.Equal("100",before.Forecast);
        f.Clock.AdvanceClockTo(f.Clock.GetUtcNow().AddMinutes(5));Assert.Null(Assert.Single(await source.GetAsync(day,day)).Actual);
        f.Clock.AdvanceClockTo(f.Clock.GetUtcNow().AddMinutes(1));Assert.Equal("101",Assert.Single(await source.GetAsync(day,day)).Actual);
        Assert.Null(before.Actual);
    }
    [Fact]
    public async Task Original_curve_uses_normal_conversion_and_pricing_without_synthesizing_missing_tenors()
    {
        using var f=new Fixture();var source=f.Source();var curve=Assert.IsType<TreasuryCurveSnapshot>(await source.GetLatestAsync(new(2026,11,4)));
        Assert.Equal(4.25m,Assert.Single(curve.Rates).RatePercent);
        Assert.True(source.GetContinuouslyCompoundedAnnualRate(curve,TreasuryTenor.OneMonth,f.Package.TreasuryConvention).Succeeded);
        Assert.False(source.GetContinuouslyCompoundedAnnualRate(curve,TreasuryTenor.TwoMonth,f.Package.TreasuryConvention).Succeeded);
        using var pricing=new TreasuryPricingProvider(source,f.Clock);
        var admitted=await pricing.GetAsync(f.Clock.GetUtcNow(),0,f.Package.TreasuryPublications,f.Package.TreasuryConvention,default);
        Assert.NotNull(admitted.Rate);
        ((IList<TreasuryRatePoint>)curve.Rates)[0]=new(TreasuryTenor.OneMonth,999);
        Assert.Equal(4.25m,Assert.Single((await source.GetLatestAsync(new(2026,11,4)))!.Rates).RatePercent);
    }
    [Fact]
    public async Task Unsupported_queries_and_future_actual_values_are_explicit_coverage_failures()
    {
        using var f=new Fixture();var source=f.Source();
        await Assert.ThrowsAsync<ReplayNoCoverageException>(()=>source.GetLatestAsync(new(2027,1,1)));
        await Assert.ThrowsAsync<ReplayNoCoverageException>(()=>source.GetAsync(new(2026,11,4),new(2026,11,4),new HashSet<string>{"GB"}));
        using var invalid=new Fixture(futureActual:true);
        await Assert.ThrowsAsync<InvalidDataException>(()=>invalid.Source().GetAsync(new(2026,11,4),new(2026,11,4)));
    }
}
