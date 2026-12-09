using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.RunHost;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class ReadonlyPublicationBoundaryTests
{
    [Fact]
    public async Task Actual_http_observer_requires_capability_and_exact_generation_and_never_offers_a_mutation_route()
    {
        var id=Guid.NewGuid();const string token="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        var builder=WebApplication.CreateBuilder(new WebApplicationOptions{Args=[],EnvironmentName="Backtesting"});
        builder.Logging.ClearProviders();builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var app=builder.Build();var reads=0;
        app.MapBacktestingReadonlyPublications(()=>{Interlocked.Increment(ref reads);return null;},id,1,"ES20261218",new(token));
        await app.StartAsync();
        using var client=new HttpClient{BaseAddress=new(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single())};
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.GetAsync(BacktestingReadonlyPublications.Route)).StatusCode);
        Assert.Equal(0,reads);
        client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",token);
        client.DefaultRequestHeaders.Add(BacktestingReadonlyPublications.RunHeader,Guid.NewGuid().ToString("D"));
        client.DefaultRequestHeaders.Add(BacktestingReadonlyPublications.GenerationHeader,"1");
        Assert.Equal(HttpStatusCode.Conflict,(await client.GetAsync(BacktestingReadonlyPublications.Route)).StatusCode);
        Assert.Equal(0,reads);
        client.DefaultRequestHeaders.Remove(BacktestingReadonlyPublications.RunHeader);
        client.DefaultRequestHeaders.Add(BacktestingReadonlyPublications.RunHeader,id.ToString("D"));
        client.DefaultRequestHeaders.Remove(BacktestingReadonlyPublications.GenerationHeader);
        client.DefaultRequestHeaders.Add(BacktestingReadonlyPublications.GenerationHeader,"2");
        Assert.Equal(HttpStatusCode.Conflict,(await client.GetAsync(BacktestingReadonlyPublications.Route)).StatusCode);
        Assert.Equal(0,reads);
        client.DefaultRequestHeaders.Remove(BacktestingReadonlyPublications.GenerationHeader);
        client.DefaultRequestHeaders.Add(BacktestingReadonlyPublications.GenerationHeader,"1");
        using var pending=await client.GetAsync(BacktestingReadonlyPublications.Route);
        Assert.Equal(HttpStatusCode.ServiceUnavailable,pending.StatusCode);
        Assert.Contains("BACKTEST.OBSERVER.STARTUP_PENDING",await pending.Content.ReadAsStringAsync());
        Assert.Equal(1,reads);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.GetAsync("/api/backtesting/run/workflows/"+Guid.NewGuid().ToString("N"))).StatusCode);
        Assert.Equal(1,reads);
        Assert.Equal(HttpStatusCode.ServiceUnavailable,(await client.GetAsync("/api/backtesting/run/workflows/"+Guid.NewGuid().ToString("D"))).StatusCode);
        Assert.Equal(2,reads);
        Assert.Equal(HttpStatusCode.MethodNotAllowed,(await client.PostAsync(BacktestingReadonlyPublications.Route,new StringContent("{}"))).StatusCode);
        Assert.Equal(2,reads);
        await app.StopAsync();
    }

    [Theory]
    [InlineData(null,null)]
    [InlineData("1","1")]
    [InlineData("RUN","-1")]
    public void Absent_or_invalid_observer_identity_never_matches(string? run,string? generation)
    {
        var context=new DefaultHttpContext();
        if(run is not null)context.Request.Headers[BacktestingReadonlyPublications.RunHeader]=run;
        if(generation is not null)context.Request.Headers[BacktestingReadonlyPublications.GenerationHeader]=generation;
        Assert.False(BacktestingReadonlyPublications.Matches(context,Guid.NewGuid(),1));
    }
}
