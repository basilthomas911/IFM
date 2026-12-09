using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Worker.ResultViews;

namespace TomasAI.IFM.Application.Backtesting.RunHost.ResultViews;

public static class BacktestingResultsEndpoints
{
    public static void MapBacktestingReadonlyResults(this IEndpointRouteBuilder routes,
        Func<ReplayResultsPublisher?> current, Guid runId, long generation, BacktestingControlHttpAccess access)
    {
        Map("/api/backtesting/run/results", "index");
        Map("/api/backtesting/run/results/positions", "positions");
        Map("/api/backtesting/run/results/positions/{positionId}", "detail");
        void Map(string route, string kind) => routes.MapGet(route, async (HttpContext http) =>
        {
            if (!access.Allows(http)) return Results.Unauthorized();
            if (!BacktestingReadonlyPublications.Matches(http, runId, generation))
                return Results.Conflict(new { Code = "BACKTEST.OBSERVER.GENERATION_FENCED" });
            try
            {
                var request = BacktestingResultsHttpQuery.Parse(http.Request.Query, kind, http.Request.RouteValues["positionId"] as string);
                var publisher = current();
                var data = publisher is null ? null : await publisher.ReadAsync(request.Revision, http.RequestAborted).ConfigureAwait(false);
                return data is null ? Results.Json(new { Code = "BACKTEST.RESULTS.AWAITING_COMMITTED_SNAPSHOT" }, statusCode: 503)
                    : Results.Json(request.Read(data));
            }
            catch (ArgumentException error)
            { return Results.Conflict(new { Code = error.Message.StartsWith("BACKTEST.RESULTS.", StringComparison.Ordinal) ? error.Message : "BACKTEST.RESULTS.CURSOR_FENCED" }); }
        });
    }
}
