using System.Net;
using System.Xml;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Shared.MarketData.Contracts;
using TomasAI.IFM.Framework.MarketData.ReferenceData;
using Xunit.Abstractions;

namespace TomasAI.IFM.Application.MarketData.UnitTests;

public sealed class UsTreasuryCurveTests(ITestOutputHelper output)
{
    static readonly DateOnly Date = new(2026, 9, 4);
    static string Row(string date = "2026-09-04", string rate = "3.85") =>
        $"<entry><content><m:properties><d:NEW_DATE>{date}T00:00:00</d:NEW_DATE><d:BC_1MONTH>{rate}</d:BC_1MONTH><d:BC_2MONTH>3.89</d:BC_2MONTH><d:BC_3MONTH>3.92</d:BC_3MONTH></m:properties></content></entry>";
    static string Feed(string rows) => "<feed xmlns=\"http://www.w3.org/2005/Atom\" xmlns:d=\"http://schemas.microsoft.com/ado/2007/08/dataservices\" xmlns:m=\"http://schemas.microsoft.com/ado/2007/08/dataservices/metadata\">" + rows + "</feed>";
    sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 9, 8, 20, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
    sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        { Interlocked.Increment(ref Calls); return send(request, token); }
    }
    static HttpResponseMessage Response(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    static string Published(string date = "11-30-2026", string rate = "4.28") =>
        $"<QR_BC_CM><LIST_G_WEEK_OF_MONTH><G_WEEK_OF_MONTH><LIST_G_NEW_DATE><G_NEW_DATE><NEW_DATE>{date}</NEW_DATE><LIST_G_BC_CAT><G_BC_CAT><BC_1MONTH>{rate}</BC_1MONTH><BC_2MONTH/><BC_3MONTH>4.32</BC_3MONTH></G_BC_CAT></LIST_G_BC_CAT></G_NEW_DATE></LIST_G_NEW_DATE></G_WEEK_OF_MONTH></LIST_G_WEEK_OF_MONTH></QR_BC_CM>";

    [Theory]
    [InlineData("2026-12-03","12-04-2026",4)]
    [InlineData("2026-12-04","12-03-2026",4)]
    [InlineData("2026-12-03","12-07-2026",3)]
    [InlineData("2026-12-03","11-30-2026",3)]
    public async Task Successful_but_lagging_monthly_report_is_compared_with_published_dates_without_retimestamping(string monthly,string published,int expected)
    {
        var clock=new Clock { Now=new(2026,12,6,14,0,0,TimeSpan.Zero) };
        using var handler=new Handler((r,_)=>Task.FromResult(Response(r.RequestUri!.AbsoluteUri==UsTreasuryCurve.PublishedEndpoint
            ? Published(published) : Feed(Row(r.RequestUri.Query.EndsWith("202611")?"2026-11-30":monthly)))));
        using var http=new HttpClient(handler);using var source=new UsTreasuryCurve(http,clock);
        var first=await source.GetLatestAsync(new(2026,12,6));Assert.Equal(new DateOnly(2026,12,expected),first!.ValueDate);
        var calls=handler.Calls;clock.Now=clock.Now.AddSeconds(5);
        var cached=await source.GetLatestAsync(new(2026,12,6));Assert.Equal(first,cached);Assert.Equal(calls,handler.Calls);
    }

    [Fact]
    public async Task Actual_December_reports_supply_Friday_for_exact_import_and_pricing_without_weekend_staleness()
    {
        var clock=new Clock { Now=new(2026,12,6,14,0,0,TimeSpan.Zero) };
        var monthly=await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,"Fixtures/monthly-lagging-2026-12.xml"));
        var published=await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,"Fixtures/published-2026-12.xml"));
        using var handler=new Handler((r,_)=>Task.FromResult(Response(r.RequestUri!.AbsoluteUri==UsTreasuryCurve.PublishedEndpoint?published:monthly)));
        using var http=new HttpClient(handler);using var source=new UsTreasuryCurve(http,clock);
        var imported=Assert.Single(await source.GetRangeAsync(new(2026,12,4),new(2026,12,4)));
        Assert.Equal(new DateOnly(2026,12,4),imported.ValueDate);Assert.Equal(12,imported.Rates.Count);
        using var provider=new TreasuryPricingProvider(source,clock);
        var result=await provider.GetAsync(clock.Now,0,UsTreasuryPublicationCalendar.Default2026,UsTreasuryCurve.ConversionPolicy,default);
        Assert.True(result.Succeeded,result.Error);Assert.Equal(imported.ValueDate,result.Rate!.ValueDate);
        Assert.Equal(2,handler.Calls);
    }

    [Fact]
    public async Task Published_outage_keeps_real_monthly_data_but_pricing_still_rejects_its_stale_date()
    {
        var clock=new Clock { Now=new(2026,12,6,14,0,0,TimeSpan.Zero) };
        using var handler=new Handler((r,_)=>Task.FromResult(r.RequestUri!.AbsoluteUri==UsTreasuryCurve.PublishedEndpoint
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : Response(Feed(Row(r.RequestUri.Query.EndsWith("202611")?"2026-11-30":"2026-12-03")))));
        using var http=new HttpClient(handler);using var source=new UsTreasuryCurve(http,clock);
        Assert.Equal(new DateOnly(2026,12,3),(await source.GetLatestAsync(new(2026,12,6)))!.ValueDate);
        using var provider=new TreasuryPricingProvider(source,clock);
        Assert.Equal("TreasuryStale",(await provider.GetAsync(clock.Now,0,UsTreasuryPublicationCalendar.Default2026,UsTreasuryCurve.ConversionPolicy,default)).Error);
    }

    [Fact]
    public async Task Published_month_supports_exact_day_import_but_does_not_claim_other_months()
    {
        using var handler = new Handler((r, _) => Task.FromResult(r.RequestUri!.AbsoluteUri == UsTreasuryCurve.PublishedEndpoint
            ? Response(Published()) : new HttpResponseMessage(HttpStatusCode.NotFound)));
        using var client = new HttpClient(handler); using var source = new UsTreasuryCurve(client);
        var row = Assert.Single(await source.GetRangeAsync(new(2026, 11, 30), new(2026, 11, 30)));
        Assert.Equal(new DateOnly(2026, 11, 30), row.ValueDate);
        Assert.Equal(4.28m, row.Rates[0].RatePercent);
        Assert.Empty(await source.GetRangeAsync(new(2026, 11, 29), new(2026, 11, 29)));
        await Assert.ThrowsAsync<HttpRequestException>(() => source.GetRangeAsync(new(2026, 10, 30), new(2026, 10, 30)));
    }

    [Fact]
    public async Task Actual_published_month_preserves_real_curve_and_omits_explicit_federal_holidays()
    {
        var xml = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "published-treasury-2026-11.xml"));
        using var handler = new Handler((r, _) =>
        {
            if (r.RequestUri!.AbsoluteUri != UsTreasuryCurve.PublishedEndpoint) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            Assert.Equal("TomasAI.IFM/1.0", r.Headers.UserAgent.ToString());
            return Task.FromResult(Response(xml));
        });
        using var client = new HttpClient(handler); using var source = new UsTreasuryCurve(client, new Clock());
        var latest = await source.GetLatestAsync(new(2026, 12, 1));
        Assert.NotNull(latest); Assert.Equal(new DateOnly(2026, 11, 30), latest.ValueDate); Assert.Equal(12, latest.Rates.Count);
        var holiday = await source.GetLatestAsync(new(2026, 11, 26));
        Assert.Equal(new DateOnly(2026, 11, 25), holiday!.ValueDate);
    }

    [Fact]
    public async Task Missing_monthly_endpoint_uses_official_published_curve_across_month_rollover_without_changing_date_or_cache_age()
    {
        var clock = new Clock { Now = new(2026, 12, 1, 17, 0, 0, TimeSpan.Zero) };
        using var handler = new Handler((r, _) => Task.FromResult(r.RequestUri!.AbsoluteUri == UsTreasuryCurve.PublishedEndpoint
            ? Response(Published()) : new HttpResponseMessage(HttpStatusCode.NotFound)));
        using var client = new HttpClient(handler); using var source = new UsTreasuryCurve(client, clock);
        var row = await source.GetLatestAsync(new(2026, 12, 1));
        Assert.NotNull(row); Assert.Equal(new DateOnly(2026, 11, 30), row.ValueDate);
        Assert.Equal("USTreasury", row.Source); Assert.Equal(4.28m, row.Rates[0].RatePercent);
        Assert.False(row.TryGetRate(TreasuryTenor.TwoMonth, out _));
        clock.Now = clock.Now.AddSeconds(20);
        var cached = await source.GetLatestAsync(new(2026, 12, 1));
        Assert.Equal(row.RetrievedAtUtc, cached!.RetrievedAtUtc); Assert.Equal(3, handler.Calls);
        await Assert.ThrowsAsync<HttpRequestException>(() => source.GetRangeAsync(new(2026, 10, 1), new(2026, 10, 2)));
        Assert.Equal(4, handler.Calls); // Published current data cannot pretend to cover a historical range.
    }

    [Theory]
    [InlineData("12-02-2026", "2026-12-01")]
    [InlineData("11-01-2026", "2026-12-01")]
    public async Task Published_fallback_does_not_use_future_or_out_of_lookback_observations(string date, string asOf)
    {
        using var handler = new Handler((r, _) => Task.FromResult(r.RequestUri!.AbsoluteUri == UsTreasuryCurve.PublishedEndpoint
            ? Response(Published(date)) : new HttpResponseMessage(HttpStatusCode.NotFound)));
        using var client = new HttpClient(handler); using var source = new UsTreasuryCurve(client, new Clock());
        Assert.Null(await source.GetLatestAsync(DateOnly.Parse(asOf)));
    }

    [Theory]
    [InlineData("NaN")]
    [InlineData("1001")]
    public async Task Invalid_published_rates_fail_instead_of_returning_an_empty_or_zero_curve(string rate)
    {
        using var handler = new Handler((r, _) => Task.FromResult(r.RequestUri!.AbsoluteUri == UsTreasuryCurve.PublishedEndpoint
            ? Response(Published(rate: rate)) : new HttpResponseMessage(HttpStatusCode.NotFound)));
        using var client = new HttpClient(handler); using var source = new UsTreasuryCurve(client, new Clock());
        await Assert.ThrowsAsync<InvalidDataException>(() => source.GetLatestAsync(new(2026, 12, 1)));
    }

    [Fact]
    public async Task Official_fields_keep_units_source_date_and_cached_retrieval_time()
    {
        var clock = new Clock();
        using var handler = new Handler((r, _) =>
        {
            Assert.Equal("home.treasury.gov", r.RequestUri!.Host);
            Assert.Contains("data=daily_treasury_yield_curve&field_tdr_date_value_month=202609", r.RequestUri.Query);
            return Task.FromResult(Response(Feed(Row())));
        });
        using var client = new HttpClient(handler); using var source = new UsTreasuryCurve(client, clock);
        var first = Assert.Single(await source.GetRangeAsync(Date, Date));
        clock.Now = clock.Now.AddSeconds(20);
        await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => source.GetRangeAsync(Date, Date)));
        var again = Assert.Single(await source.GetRangeAsync(Date, Date));
        Assert.Equal(1, handler.Calls); Assert.Equal(first.RetrievedAtUtc, again.RetrievedAtUtc);
        Assert.Equal("USTreasury", first.Source); Assert.Equal(Date, first.ValueDate);
        Assert.Equal(3.85m, first.Rates[0].RatePercent); Assert.Equal(.0385m, first.Rates[0].DecimalRate);
        Assert.False(first.TryGetRate(TreasuryTenor.SixMonth, out _));
        var rate = source.GetContinuouslyCompoundedAnnualRate(first, TreasuryTenor.OneMonth, UsTreasuryCurve.ConversionPolicy);
        Assert.True(rate.Succeeded); Assert.Equal(2 * Math.Log(1 + .0385 / 2), rate.Value!.AnnualContinuousRate, 14);
        Assert.False(source.GetContinuouslyCompoundedAnnualRate(first, TreasuryTenor.OneMonth,
            UsTreasuryCurve.ConversionPolicy with { Source = "FinancialModelingPrep" }).Succeeded);
        clock.Now = clock.Now.AddMinutes(1);
        Assert.True(Assert.Single(await source.GetRangeAsync(Date, Date)).RetrievedAtUtc > first.RetrievedAtUtc);
        Assert.Equal(2, handler.Calls);
    }

    [Theory]
    [InlineData("date")]
    [InlineData("number")]
    [InlineData("conflict")]
    [InlineData("field")]
    [InlineData("root")]
    [InlineData("pagination")]
    public async Task Malformed_or_ambiguous_payloads_are_rejected(string kind)
    {
        var xml = kind switch
        {
            "date" => Feed(Row("2026-08-31")),
            "number" => Feed(Row(rate: "NaN")),
            "conflict" => Feed(Row() + Row(rate: "4.00")),
            "field" => Feed(Row().Replace("</m:properties>", "<d:BC_1MONTH>4</d:BC_1MONTH></m:properties>")),
            "root" => "<html>Error</html>",
            _ => Feed("<link rel=\"next\" href=\"ignored\"/>" + Row())
        };
        using var handler = new Handler((_, _) => Task.FromResult(Response(xml)));
        using var client = new HttpClient(handler); using var source = new UsTreasuryCurve(client);
        await Assert.ThrowsAsync<InvalidDataException>(() => source.GetRangeAsync(Date, Date));
    }

    [Fact]
    public async Task Dtd_and_oversize_responses_are_rejected()
    {
        using var handler = new Handler((_, _) => Task.FromResult(Response("<!DOCTYPE feed [<!ENTITY x 'unsafe'>]>" + Feed(Row()))));
        using var client = new HttpClient(handler); using var source = new UsTreasuryCurve(client);
        await Assert.ThrowsAsync<XmlException>(() => source.GetRangeAsync(Date, Date));
        using var largeHandler = new Handler((_, _) => Task.FromResult(Response(new string('x', 1_048_577))));
        using var largeClient = new HttpClient(largeHandler); using var large = new UsTreasuryCurve(largeClient);
        await Assert.ThrowsAsync<HttpRequestException>(() => large.GetRangeAsync(Date, Date));
    }

    [Fact]
    public async Task Null_is_missing_and_published_zero_is_a_real_rate()
    {
        using var handler = new Handler((_, _) => Task.FromResult(Response(Feed(Row(rate: "0").Replace(
            "<d:BC_2MONTH>3.89</d:BC_2MONTH>", "<d:BC_2MONTH m:null=\"true\"/>")))));
        using var client = new HttpClient(handler); using var source = new UsTreasuryCurve(client);
        var row = Assert.Single(await source.GetRangeAsync(Date, Date));
        Assert.True(row.TryGetRate(TreasuryTenor.OneMonth, out var zero)); Assert.Equal(0m, zero.RatePercent);
        Assert.False(row.TryGetRate(TreasuryTenor.TwoMonth, out _));
        Assert.False(source.GetContinuouslyCompoundedAnnualRate(row, TreasuryTenor.TwoMonth, UsTreasuryCurve.ConversionPolicy).Succeeded);
    }

    [Fact]
    public async Task Cancellation_propagates_and_latest_does_not_read_future_dates()
    {
        using var handler = new Handler((r, _) => Task.FromResult(Response(Feed(r.RequestUri!.Query.EndsWith("202608")
            ? Row("2026-08-31") : Row() + Row("2026-09-08")))));
        using var client = new HttpClient(handler); using var source = new UsTreasuryCurve(client);
        Assert.Equal(Date, (await source.GetLatestAsync(Date))!.ValueDate);
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.GetLatestAsync(Date, cancelled.Token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => source.GetRangeAsync(Date.AddDays(-366), Date));
    }

    [Theory]
    [InlineData("2026-09-07T23:00:00Z", "2026-09-04")]
    [InlineData("2026-09-08T21:59:59Z", "2026-09-04")]
    [InlineData("2026-09-08T22:00:00Z", "2026-09-08")]
    [InlineData("2026-11-02T22:59:59Z", "2026-10-30")]
    [InlineData("2026-11-02T23:00:00Z", "2026-11-02")]
    [InlineData("2026-07-03T23:00:00Z", "2026-07-02")]
    [InlineData("2026-04-03T23:00:00Z", "2026-04-03")]
    public void Publication_policy_handles_full_holidays_early_closes_and_dst(string at, string required)
        => Assert.Equal(DateOnly.Parse(required), UsTreasuryPublicationCalendar.Default2026.RequiredValueDate(DateTimeOffset.Parse(at)));

    [Fact]
    public async Task Outage_reuses_only_a_still_fresh_observation_and_fails_after_next_deadline()
    {
        var clock = new Clock(); var unavailable = false;
        using var handler = new Handler((r, _) => unavailable
            ? throw new HttpRequestException("offline")
            : Task.FromResult(Response(r.RequestUri!.AbsoluteUri==UsTreasuryCurve.PublishedEndpoint?Published("09-04-2026","3.85")
                : Feed(r.RequestUri.Query.EndsWith("202608") ? Row("2026-08-31") : Row()))));
        using var client = new HttpClient(handler); using var source = new UsTreasuryCurve(client, clock);
        var pricing = new TreasuryPricingProvider(source, clock);
        var policy = UsTreasuryPublicationCalendar.Default2026;
        Assert.True((await pricing.GetAsync(clock.Now, 0, policy, UsTreasuryCurve.ConversionPolicy, default)).Succeeded);
        unavailable = true; clock.Now = clock.Now.AddMinutes(2);
        Assert.True((await pricing.GetAsync(clock.Now, 0, policy, UsTreasuryCurve.ConversionPolicy, default)).Succeeded);
        clock.Now = new(2026, 9, 8, 22, 0, 0, TimeSpan.Zero);
        Assert.Equal("TreasuryStale", (await pricing.GetAsync(clock.Now, 0, policy, UsTreasuryCurve.ConversionPolicy, default)).Error);
        Assert.Throws<ArgumentException>(() => policy.RequiredValueDate(new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero)));
    }

    [LiveTreasuryFact]
    public async Task Live_official_feed_has_qualified_short_tenors()
    {
        using var client = new HttpClient(); using var source = new UsTreasuryCurve(client);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,
            TimeZoneInfo.FindSystemTimeZoneById("America/New_York")).DateTime);
        var row = await source.GetLatestAsync(today); Assert.NotNull(row);
        Assert.Equal("USTreasury", row.Source); Assert.Equal(12, row.Rates.Count);
        var now = DateTimeOffset.UtcNow;
        Assert.True(row.ValueDate >= UsTreasuryPublicationCalendar.Default2026.RequiredValueDate(now));
        foreach (var tenor in new[] { TreasuryTenor.OneMonth, TreasuryTenor.TwoMonth, TreasuryTenor.ThreeMonth })
        {
            var rate = source.GetContinuouslyCompoundedAnnualRate(row, tenor, UsTreasuryCurve.ConversionPolicy);
            Assert.True(rate.Succeeded, rate.Error);
            output.WriteLine($"{row.Source} {row.ValueDate:yyyy-MM-dd} {tenor}: {rate.Value!.RatePercent}% -> {rate.Value.AnnualContinuousRate:R}; observed {row.RetrievedAtUtc:O}; digest {rate.Value.CurveDigest}");
        }
    }
}

public sealed class LiveTreasuryFactAttribute : FactAttribute
{
    public LiveTreasuryFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("IFM_LIVE_TREASURY") != "1") Skip = "Set IFM_LIVE_TREASURY=1 to verify the official public endpoint.";
    }
}
