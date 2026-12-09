using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace TomasAI.IFM.Application.Backtesting.Control;

public static class BacktestingResultsControlEndpoints
{
    public static void MapBacktestingResults(this IEndpointRouteBuilder routes,
        Func<HttpContext, Func<CancellationToken, Task<IResult>>, Task<IResult>> execute)
    {
        Map("/runs/{runId:guid}/results", "index");
        Map("/runs/{runId:guid}/results/positions", "positions");
        Map("/runs/{runId:guid}/results/positions/{positionId}", "detail");
        void Map(string path, string kind) => routes.MapGet(path,
            (Guid runId, HttpContext http) => execute(http, async token =>
            {
                // Optional Results composition is resolved only after the owning authentication boundary.
                // Handler parameters must not be inferred as GET bodies in a minimal control host.
                var output = http.RequestServices.GetService<BacktestingControlOutput>();
                var inputs = http.RequestServices.GetService<BacktestingFrozenInputPreparation>();
                var options = http.RequestServices.GetService<BacktestingHostOptions>();
                if (output is null || inputs is null || options is null)
                    return Results.Json(new { Code = "BACKTEST.RESULTS.NOT_COMPOSED" }, statusCode: 503);
                var gateway = http.RequestServices.GetRequiredService<BacktestingControlGateway>();
                var run = await gateway.GetRunAsync(new(runId), token).ConfigureAwait(false);
                if (http.Request.Headers["X-IFM-Backtesting-Run"].Count != 1
                    || !Guid.TryParse(http.Request.Headers["X-IFM-Backtesting-Run"][0], out var id) || id != runId
                    || http.Request.Headers["X-IFM-Backtesting-Generation"].Count != 1
                    || !long.TryParse(http.Request.Headers["X-IFM-Backtesting-Generation"][0], out var generation) || generation != run.Generation)
                    return Results.Conflict(new { Code = "BACKTEST.OBSERVER.GENERATION_FENCED" });
                try
                {
                    var query = BacktestingResultsHttpQuery.Parse(http.Request.Query, kind, http.Request.RouteValues["positionId"] as string);
                    var response = await BacktestingResultsRelay.ReadAsync(output, inputs, options, run, query, token).ConfigureAwait(false);
                    return Results.Json(response.Body, statusCode: response.Status);
                }
                catch (ArgumentException error)
                { return Results.Conflict(new { Code = error.Message.StartsWith("BACKTEST.RESULTS.", StringComparison.Ordinal) ? error.Message : "BACKTEST.RESULTS.CURSOR_FENCED" }); }
                catch (HttpRequestException) { return Results.Json(new { Code = "BACKTEST.RESULTS.OWNED_WORKER_READ_UNAVAILABLE" }, statusCode: 503); }
            }));
    }
}
