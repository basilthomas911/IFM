using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Backtesting.Control;

namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;

public sealed class BacktestingResultsEndpointBindingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Optional_results_mapping_is_valid_without_composition_and_authentication_precedes_dependency_resolution(bool authenticated)
    {
        const string capability = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        var resolutions = 0;
        var builder = WebApplication.CreateBuilder(); builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        if (!authenticated)
        {
            builder.Services.AddSingleton<BacktestingControlOutput>(_ => { resolutions++; throw new InvalidOperationException("Must authenticate first"); });
            builder.Services.AddSingleton<BacktestingFrozenInputPreparation>(_ => { resolutions++; throw new InvalidOperationException("Must authenticate first"); });
            builder.Services.AddSingleton<BacktestingHostOptions>(_ => { resolutions++; throw new InvalidOperationException("Must authenticate first"); });
        }
        await using var app = builder.Build(); var access = new BacktestingControlHttpAccess(capability);
        app.MapBacktestingResults((http, operation) => access.Allows(http)
            ? operation(http.RequestAborted) : Task.FromResult<IResult>(Results.Unauthorized()));
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(Assert.Single(app.Urls)) };
        if (authenticated) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", capability);
        foreach (var suffix in new[] { "", "/positions", "/positions/selected" })
        {
            using var response = await client.GetAsync("/runs/" + Guid.NewGuid() + "/results" + suffix);
            Assert.Equal(authenticated ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.Unauthorized, response.StatusCode);
            if (authenticated) Assert.Contains("BACKTEST.RESULTS.NOT_COMPOSED", await response.Content.ReadAsStringAsync());
        }
        Assert.Equal(0, resolutions);
        await app.StopAsync();
    }
}
