using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Control;

/// <summary>Loopback-only bearer capability, supplied by the owning launcher
/// from its restricted token file. It exposes neither plaintext nor a token URL.</summary>
public sealed class BacktestingControlHttpAccess
{
    readonly byte[] digest;
    public BacktestingControlHttpAccess(string token)
    {
        if (token is not { Length: 64 } || !token.All(char.IsAsciiHexDigitLower)) throw new ArgumentException("A private 256-bit control token is required.", nameof(token));
        digest = SHA256.HashData(Encoding.ASCII.GetBytes(token));
    }
    public bool Allows(HttpContext context)
    {
        var ip = context.Connection.RemoteIpAddress;
        if (ip is null || !IPAddress.IsLoopback(ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip)) return false;
        var header = context.Request.Headers.Authorization;
        if (header.Count != 1 || header[0] is not { Length: 71 } value || !value.StartsWith("Bearer ", StringComparison.Ordinal)) return false;
        var incoming = SHA256.HashData(Encoding.ASCII.GetBytes(value.AsSpan(7).ToString()));
        return CryptographicOperations.FixedTimeEquals(incoming, digest);
    }
}

public static class BacktestingControlHttp
{
    /// <summary>Maps only administrative controls. The host must bind loopback,
    /// limit request bodies and finish exclusive-mode/bootstrap composition.
    /// No internal lifecycle-completion or generic actor-command route is exposed.</summary>
    public static IEndpointRouteBuilder MapBacktestingControl(this IEndpointRouteBuilder endpoints, BacktestingControlHttpAccess access)
    {
        ArgumentNullException.ThrowIfNull(endpoints); ArgumentNullException.ThrowIfNull(access);
        var group = endpoints.MapGroup("/api/backtesting");
        group.AddEndpointFilter(async (context, next) => access.Allows(context.HttpContext)
            ? await next(context).ConfigureAwait(false) : Results.Unauthorized());
        group.MapGet("/status", (HttpContext http, BacktestingControlGateway gateway, IBacktestingControlReadiness ready,
            IBacktestingRunAdmissionReadiness admission) => Execute(http, async token =>
            {
                if (!ready.IsReady) return Results.Json(new { Mode = "Backtesting", BootstrapReady = false,
                    CanStart = false, CanStop = false, UnavailableReason = "BACKTEST.CONTROL.BOOTSTRAP_PENDING", CurrentRun = (BacktestingRunReceipt?)null, ActiveRun = (BacktestingRunReceipt?)null });
                var status = await gateway.GetStatusAsync(token).ConfigureAwait(false);
                var output = http.RequestServices.GetService<BacktestingControlOutput>();
                BacktestingWorkerEndpoint? worker = null; string? workerDiscoveryError = null;
                if (output is not null && status.CurrentRun is { } current)
                    try { worker = await output.GetEndpointAsync(current, token).ConfigureAwait(false); }
                    catch (Exception error) when (error is IOException or InvalidDataException or System.Text.Json.JsonException)
                    { workerDiscoveryError = "BACKTEST.OUTPUT.WORKER_DISCOVERY_UNAVAILABLE"; }
                return Results.Json(new { Mode = "Backtesting", BootstrapReady = true,
                    CanStart = admission.IsQualified && status.ActiveRun is null,
                    CanStop = status.ActiveRun is { IsTerminal: false, Stage: not BacktestingRunStage.Stopping },
                    admission.UnavailableReason, CurrentRun = BacktestingRunReceipt.From(status.CurrentRun), ActiveRun = BacktestingRunReceipt.From(status.ActiveRun), Worker = worker, WorkerDiscoveryError = workerDiscoveryError });
            }));
        group.MapGet("/inputs", (HttpContext http, IBacktestingControlReadiness ready, IBacktestingControlInputPreparation prepare)
            => Execute(http, async token =>
            {
                RequireReady(ready); return Results.Json(await prepare.ListAsync(token).ConfigureAwait(false));
            }));
        group.MapGet("/runs/{runId:guid}", (Guid runId, HttpContext http, BacktestingControlGateway gateway)
            => Execute(http, async token => Results.Json(BacktestingRunReceipt.From(await gateway.GetRunAsync(new(runId), token).ConfigureAwait(false)))));
        group.MapGet("/runs/{runId:guid}/output", (Guid runId, HttpContext http, BacktestingControlGateway gateway)
            => Execute(http, async token => http.RequestServices.GetService<BacktestingControlOutput>() is { } output
                ? Results.Json(await output.ReadAsync(await gateway.GetRunAsync(new(runId), token).ConfigureAwait(false), token).ConfigureAwait(false))
                : Results.Json(new { Code = "BACKTEST.OUTPUT.NOT_COMPOSED" }, statusCode: 503)));
        group.MapGet("/runs/{runId:guid}/charts", (Guid runId, HttpContext http, BacktestingControlGateway gateway)
            => Execute(http, async token =>
            {
                var run = await gateway.GetRunAsync(new(runId), token).ConfigureAwait(false);
                if (http.Request.Headers["X-IFM-Backtesting-Run"].Count != 1
                    || !Guid.TryParse(http.Request.Headers["X-IFM-Backtesting-Run"][0], out var requested) || requested != runId
                    || http.Request.Headers["X-IFM-Backtesting-Generation"].Count != 1
                    || !long.TryParse(http.Request.Headers["X-IFM-Backtesting-Generation"][0], out var generation) || generation != run.Generation)
                    return Results.Conflict(new { Code = "BACKTEST.OBSERVER.GENERATION_FENCED" });
                var query = http.Request.Query; DateOnly? date = null; var limit = 2048;
                if (new[] { "valueDate", "after", "limit" }.Any(key => query[key].Count > 1)) return Results.BadRequest(new { Code = "BACKTEST.CHARTS.QUERY_INVALID" });
                if (query.ContainsKey("valueDate"))
                { if (!DateOnly.TryParseExact(query["valueDate"][0], "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var parsed)) return Results.BadRequest(new { Code = "BACKTEST.CHARTS.DATE_INVALID" }); date = parsed; }
                if (query.ContainsKey("limit") && (!int.TryParse(query["limit"][0], out limit) || limit is < 1 or > 2048)) return Results.BadRequest(new { Code = "BACKTEST.CHARTS.LIMIT_INVALID" });
                try
                {
                    var output = http.RequestServices.GetService<BacktestingControlOutput>();
                    var page = output is null ? null : await output.ReadChartsAsync(run, date, query["after"].FirstOrDefault(), limit, token).ConfigureAwait(false);
                    return page is null ? Results.Json(new { Code = "BACKTEST.CHARTS.NO_COVERAGE" }, statusCode: 503) : Results.Json(page);
                }
                catch (ArgumentException) { return Results.Conflict(new { Code = "BACKTEST.CHARTS.CURSOR_FENCED" }); }
            }));
        group.MapBacktestingResults(Execute);
        group.MapGet("/operations/{operationId:guid}", (Guid operationId, HttpContext http, BacktestingControlGateway gateway)
            => Execute(http, async token => await gateway.FindOperationAsync(operationId, token).ConfigureAwait(false) is { } run
                ? Results.Json(BacktestingRunReceipt.From(run)) : Results.NotFound(new { Code = "BACKTEST.OPERATION.NOT_FOUND" })));
        group.MapPost("/start", (BacktestingStartInput input, HttpContext http, BacktestingControlGateway gateway,
            IBacktestingControlReadiness ready, IBacktestingControlInputPreparation prepare) => Execute(http, async token =>
            {
                RequireReady(ready); var hash = BacktestingInputFingerprint.Compute(input);
                // Reconnection/retry can resolve a durable operation without
                // requiring its now-unavailable worker or source preparation.
                if (await gateway.FindOperationAsync(input.OperationId, token).ConfigureAwait(false) is { } prior)
                {
                    if (prior.RequestSha256 != hash) throw new BacktestingControlFailure(409, "BACKTEST.START.OPERATION_CONFLICT");
                    return Results.Json(BacktestingRunReceipt.From(prior));
                }
                var prepared = await prepare.PrepareAsync(input, token).ConfigureAwait(false);
                if (prepared.OperationId != input.OperationId || prepared.RequestSha256 != hash)
                    throw new BacktestingControlFailure(503, "BACKTEST.START.PREPARATION_IDENTITY_CONFLICT");
                var accepted = await gateway.AcceptPreparedStartAsync(prepared, token).ConfigureAwait(false);
                return Results.Json(BacktestingRunReceipt.From(accepted), statusCode: StatusCodes.Status202Accepted);
            }));
        group.MapPost("/stop", (BacktestingStopInput input, HttpContext http, BacktestingControlGateway gateway)
            => Execute(http, async token =>
            {
                var evidence = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(FormattableString.Invariant(
                    $"IFM.Backtesting.StopIntent.v1:{input.RunId:N}:{input.Generation}:{input.ExpectedRevision}:{input.OperationId:N}"))));
                return Results.Json(BacktestingRunReceipt.From(await gateway.StopAsync(new(input.RunId), input.Generation, input.ExpectedRevision,
                    input.OperationId, evidence, token).ConfigureAwait(false)));
            }));
        return endpoints;
    }
    static void RequireReady(IBacktestingControlReadiness ready)
    {
        if (!ready.IsReady) throw new BacktestingControlFailure(503, "BACKTEST.CONTROL.BOOTSTRAP_PENDING");
        if (ready.TradingBusinessActivated) throw new BacktestingControlFailure(503, "BACKTEST.CONTROL.TRADING_ACTIVATION_FORBIDDEN");
    }
    static async Task<IResult> Execute(HttpContext http, Func<CancellationToken, Task<IResult>> operation)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2), TimeProvider.System);
        using var request = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted, deadline.Token);
        try { return await operation(request.Token).WaitAsync(request.Token).ConfigureAwait(false); }
        catch (BacktestingControlFailure error)
        { return Results.Json(new { Code = "BACKTEST.CONTROL.REJECTED", Reason = error.Message }, statusCode: error.Status); }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !http.RequestAborted.IsCancellationRequested)
        { return Results.Json(new { Code = "BACKTEST.CONTROL.PHYSICAL_DEADLINE", Reason = "Query the operation receipt before retrying the same operation." }, statusCode: 504); }
    }
}
