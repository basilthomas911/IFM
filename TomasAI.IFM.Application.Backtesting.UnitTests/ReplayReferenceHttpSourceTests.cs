using System.Net;
using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

[Collection("Native options component")]
public sealed class ReplayReferenceHttpSourceTests
{
    sealed class Fixture:IDisposable
    {
        public readonly string Root=Path.Combine(Path.GetTempPath(),"ifm-reference-http-"+Guid.NewGuid().ToString("N"));
        public readonly ReplayTimeProvider Clock=new(DateTimeOffset.Parse("2026-11-20T14:30:00Z"),new(Guid.NewGuid(),1));
        public readonly ReplayReferenceHttpInput Source;
        public readonly byte[] Original;
        public Fixture()
        {
            Directory.CreateDirectory(Root);
            // Explicitly controlled original HTTP fixture; never claimed to be a historical provider capture.
            Original=Encoding.UTF8.GetBytes("<feed xmlns='http://www.w3.org/2005/Atom' xmlns:d='http://schemas.microsoft.com/ado/2007/08/dataservices' xmlns:m='http://schemas.microsoft.com/ado/2007/08/dataservices/metadata'><entry><content><m:properties><d:NEW_DATE>2026-11-19T00:00:00</d:NEW_DATE><d:BC_1MONTH>5.00</d:BC_1MONTH><d:BC_2MONTH>5.10</d:BC_2MONTH></m:properties></content></entry></feed>");
            var path=Path.Combine(Root,"treasury-original.xml");File.WriteAllBytes(path,Original);
            Source=new("/curve.xml?data=daily_treasury_yield_curve&field_tdr_date_value_month=202611",
                new(path,Original.Length,Convert.ToHexStringLower(SHA256.HashData(Original))),"application/xml",Clock.GetUtcNow().AddDays(-1),Clock.GetUtcNow().AddDays(1));
        }
        public void Dispose()=>Directory.Delete(Root,true);
    }
    sealed class NativeReferenceFactAttribute:FactAttribute
    {
        public NativeReferenceFactAttribute()
        {if(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("IFM_TEST_NATIVE_REPLAY_LIBRARY")))Skip="Requires the isolated actual native DLL; no development runtime is started.";}
    }
    [NativeReferenceFact]
    public async Task Ordinary_native_treasury_client_and_parser_consume_the_frozen_http_bytes()
    {
        using var fixture=new Fixture();await using var source=new ReplayReferenceHttpSource(fixture.Clock,[fixture.Source]);
        await using var runtime=new NativeMarketDataRuntime(Environment.GetEnvironmentVariable("IFM_TEST_NATIVE_REPLAY_LIBRARY")!);
        runtime.ConfigureApiClock(fixture.Clock.GetUtcNow(),advanceClock:false);
        runtime.ConfigureTreasury(new Uri(source.BaseAddress,"curve.xml").AbsoluteUri,["127.0.0.1:1"]);
        var rows=await runtime.ReadTreasuryCurvesAsync(new(2026,11,19),new(2026,11,20),TimeSpan.FromSeconds(5));
        var curve=Assert.Single(rows);Assert.Equal(new DateOnly(2026,11,19),curve.ValueDate);Assert.Equal("USTreasury",curve.Source);
        Assert.Equal(new[]{5.00m,5.10m},curve.Rates.Select(point=>point.RatePercent));
        Assert.Equal(fixture.Clock.GetUtcNow(),curve.RetrievedAtUtc);
        Assert.Equal(1,source.DeliveredResponses);Assert.Equal(0,source.RejectedRequests);
        Assert.Equal(DateTimeOffset.Parse("2026-11-20T14:30:00Z"),fixture.Clock.GetUtcNow());
    }
    [Fact]
    public async Task Only_exact_available_original_responses_are_served_and_files_are_detached()
    {
        using var fixture=new Fixture();await using var source=new ReplayReferenceHttpSource(fixture.Clock,[fixture.Source]);
        File.WriteAllText(fixture.Source.Body.Path,"modified after admission");
        using var client=new HttpClient(new SocketsHttpHandler {UseProxy=false});
        Assert.Equal(fixture.Original,await client.GetByteArrayAsync(new Uri(source.BaseAddress,fixture.Source.Target)));
        using var absent=await client.GetAsync(new Uri(source.BaseAddress,"/curve.xml?different=202611"));Assert.Equal(HttpStatusCode.ServiceUnavailable,absent.StatusCode);
        Assert.Equal(1,source.DeliveredResponses);Assert.Equal(1,source.RejectedRequests);
    }
    [Theory]
    [InlineData(true)][InlineData(false)]
    public async Task Future_or_expired_acquisition_coverage_never_leaks_original_body(bool future)
    {
        using var fixture=new Fixture();var now=fixture.Clock.GetUtcNow();
        var descriptor=fixture.Source with {AvailableAtUtc=future?now.AddMinutes(1):now.AddDays(-1),ExclusiveEndUtc=future?now.AddDays(1):now};
        await using var source=new ReplayReferenceHttpSource(fixture.Clock,[descriptor]);
        using var client=new HttpClient(new SocketsHttpHandler {UseProxy=false});
        using var response=await client.GetAsync(new Uri(source.BaseAddress,descriptor.Target));
        Assert.Equal(HttpStatusCode.ServiceUnavailable,response.StatusCode);Assert.DoesNotContain("5.00",await response.Content.ReadAsStringAsync());
        Assert.Equal(0,source.DeliveredResponses);
    }
    [Fact]
    public void Altered_bytes_or_ambiguous_routes_are_rejected_before_opening_a_listener()
    {
        using var fixture=new Fixture();
        Assert.Throws<InvalidDataException>(()=>new ReplayReferenceHttpSource(fixture.Clock,[fixture.Source with {Body=fixture.Source.Body with {Sha256=new string('0',64)}}]));
        Assert.Throws<InvalidDataException>(()=>new ReplayReferenceHttpSource(fixture.Clock,[fixture.Source,fixture.Source]));
        Assert.Throws<InvalidDataException>(()=>new ReplayReferenceHttpSource(fixture.Clock,[fixture.Source with {Target="//external.example/"}]));
    }
}
