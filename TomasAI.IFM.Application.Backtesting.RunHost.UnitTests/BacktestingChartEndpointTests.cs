using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.RunHost;
using TomasAI.IFM.Application.Backtesting.RunHost.Charts;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class BacktestingChartEndpointTests
{
    sealed class Reader : IBacktestingChartProjectionReader
    {
        internal int Calls;
        public Task<BacktestingChartProjectionBatch> ReadAsync(BacktestingChartReadContext context, CommittedMarketChartCursor? after, int limit, CancellationToken token)
        { Calls++; return Task.FromResult(new BacktestingChartProjectionBatch(null, false, [new("original/1", "price", "ES", "#61afef", context.LogicalUtc, 6000)])); }
    }
    [Fact]
    public async Task ActualHttpChartsAreCapabilityAndGenerationFencedAndDoNotQueryOnGet()
    {
        var root = Path.Combine(Path.GetTempPath(), "ifm-chart-http-" + Guid.NewGuid().ToString("N"));
        var id = Guid.NewGuid(); var worker = Guid.NewGuid(); var epoch = Guid.NewGuid(); var source = new Reader();
        var context = new BacktestingChartReadContext(id, 1, worker, epoch, "ES20261218", new(2026, 11, 4), new(2026, 11, 4, 20, 0, 0, TimeSpan.Zero));
        var publisher = new BacktestingChartPublisher(id, 1, worker, () => [context], source, root);
        await publisher.PollOnceAsync(default);
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [], EnvironmentName = "Backtesting" });
        builder.Logging.ClearProviders(); builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var app = builder.Build(); var token = new string('a', 64);
        app.MapBacktestingReadonlyCharts(() => publisher, id, 1, new(token)); await app.StartAsync();
        try
        {
            using var client = new HttpClient { BaseAddress = new(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(BacktestingChartEndpoints.Route)).StatusCode);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            client.DefaultRequestHeaders.Add(BacktestingReadonlyPublications.RunHeader, id.ToString("D"));
            client.DefaultRequestHeaders.Add(BacktestingReadonlyPublications.GenerationHeader, "2");
            Assert.Equal(HttpStatusCode.Conflict, (await client.GetAsync(BacktestingChartEndpoints.Route)).StatusCode);
            client.DefaultRequestHeaders.Remove(BacktestingReadonlyPublications.GenerationHeader); client.DefaultRequestHeaders.Add(BacktestingReadonlyPublications.GenerationHeader, "1");
            var response = await client.GetAsync(BacktestingChartEndpoints.Route); response.EnsureSuccessStatusCode();
            Assert.Contains("6000", await response.Content.ReadAsStringAsync());
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(BacktestingChartEndpoints.Route + "?limit=2049")).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await client.GetAsync(BacktestingChartEndpoints.Route + "?after=bad")).StatusCode);
            using var malformed = await client.GetAsync(BacktestingChartEndpoints.Route + "?after=" + Uri.EscapeDataString(Convert.ToBase64String("{}"u8.ToArray())));
            Assert.Equal(HttpStatusCode.Conflict, malformed.StatusCode);
            Assert.Contains("BACKTEST.CHARTS.CURSOR_FENCED", await malformed.Content.ReadAsStringAsync());
            Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.PostAsync(BacktestingChartEndpoints.Route, new StringContent("{}"))).StatusCode);
            Assert.Equal(1, source.Calls);
        }
        finally { await app.StopAsync(); if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
