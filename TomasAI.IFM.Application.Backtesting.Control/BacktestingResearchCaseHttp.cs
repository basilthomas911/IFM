using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace TomasAI.IFM.Application.Backtesting.Control;

/// <summary>Authenticated, read-only case/configuration/comparison inspection. No Run, preparation or actor mutation.</summary>
public static class BacktestingResearchCaseHttp
{
    internal static void MapResearchCases(this RouteGroupBuilder group)
    {
        group.MapGet("/research-cases", (Func<HttpContext,Task<IResult>>)((HttpContext h) => Read(h, (s, t) => s.ListAsync(t))));
        group.MapGet("/research-cases/{id}/{revision:long}", (string id, long revision, HttpContext h) =>
            Read(h, (s, t) => s.LoadAsync(id, revision, t)));
        group.MapGet("/research-cases/{id}/{revision:long}/comparisons", (string id, long revision, HttpContext h) =>
            Read(h, (s, t) => s.ComparisonsAsync(id, revision, t)));
    }

    static async Task<IResult> Read<T>(HttpContext context, Func<BacktestingResearchCaseStore, CancellationToken, Task<T>> action)
    {
        var source = context.RequestServices.GetService<NpgsqlDataSource>();
        if (source is null) return Results.StatusCode(503);
        var value = await action(new(source), context.RequestAborted).ConfigureAwait(false);
        return value is null ? Results.NotFound() : Results.Bytes(BacktestingResearchCaseStore.EncodeDocument(value), "application/x-msgpack");
    }
}
