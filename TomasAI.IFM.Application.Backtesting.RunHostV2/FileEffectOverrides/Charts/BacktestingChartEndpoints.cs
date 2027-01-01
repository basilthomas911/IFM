using System.Globalization;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using TomasAI.IFM.Application.Backtesting.Control;

namespace TomasAI.IFM.Application.Backtesting.RunHost.Charts;

public static class BacktestingChartEndpoints
{
    public const string Route = "/api/backtesting/run/charts";
    public static IEndpointConventionBuilder MapBacktestingReadonlyCharts(this IEndpointRouteBuilder routes,
        Func<BacktestingChartPublisher?> current, Guid runId, long generation, BacktestingControlHttpAccess access)
        => routes.MapGet(Route, async (HttpContext http) =>
        {
            if (!access.Allows(http)) return Results.Unauthorized();
            if (!BacktestingReadonlyPublications.Matches(http, runId, generation))
                return Results.Conflict(new { Code = "BACKTEST.OBSERVER.GENERATION_FENCED" });
            var publisher = current();
            if (publisher is null) return Results.Json(new { Code = "BACKTEST.CHARTS.STARTUP_PENDING" }, statusCode: 503);
            try
            {
                var query = http.Request.Query;
                if (new[] { "valueDate", "after", "limit" }.Any(key => query[key].Count > 1))
                    return Results.BadRequest(new { Code = "BACKTEST.CHARTS.QUERY_INVALID" });
                DateOnly? date = null;
                if (query.ContainsKey("valueDate"))
                {
                    if (!DateOnly.TryParseExact(query["valueDate"][0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                        return Results.BadRequest(new { Code = "BACKTEST.CHARTS.DATE_INVALID" });
                    date = parsed;
                }
                var limit = 2048;
                if (query.ContainsKey("limit") && (!int.TryParse(query["limit"][0], NumberStyles.None, CultureInfo.InvariantCulture, out limit) || limit is < 1 or > 2048))
                    return Results.BadRequest(new { Code = "BACKTEST.CHARTS.LIMIT_INVALID" });
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted);
                deadline.CancelAfter(TimeSpan.FromSeconds(2));
                var page = await publisher.GetAsync(date, query["after"].FirstOrDefault(), limit, deadline.Token).ConfigureAwait(false);
                return page is null ? Results.Json(new { Code = "BACKTEST.CHARTS.NO_COVERAGE" }, statusCode: 503) : Results.Bytes(publisher.SerializeResponse(page),"application/json; charset=utf-8");
            }
            catch (SupervisionException) { return Results.StatusCode(StatusCodes.Status413PayloadTooLarge); }
            catch (ArgumentException) { return Results.Conflict(new { Code = "BACKTEST.CHARTS.CURSOR_FENCED" }); }
        });
}
