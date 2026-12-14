using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;

internal static class BacktestingHostOwnership
{
    internal static byte[] Discovery(BacktestingHostOptions options, StackSessionLease lease, StackProcessIdentity controller, StackProcessIdentity? externalUi) =>
        JsonSerializer.SerializeToUtf8Bytes(new { Version = 1, Mode = "Backtesting", BaseUrl = $"http://127.0.0.1:{options.Port}",
            ControlTokenPath = options.ControlTokenPath, Controller = controller, StackOwnerToken = lease.Token,
            LaunchOwner = lease.LaunchOwner, ExternalUi = externalUi },
            new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });

    internal const string OwnerHeader = "X-IFM-Backtesting-Stack-Owner";

    internal static void UseOwnerFence(WebApplication app, BacktestingControlHttpAccess access, Guid? owner)
    {
        app.Use(async (http, next) =>
        {
            if (http.Request.Headers.TryGetValue(OwnerHeader, out var header))
            {
                if (!access.Allows(http)) { http.Response.StatusCode = StatusCodes.Status401Unauthorized; return; }
                if (owner is null || !Guid.TryParse(header.ToString(), out var expected) || expected != owner)
                { http.Response.StatusCode = StatusCodes.Status409Conflict; return; }
            }
            await next(http);
        });
    }

    internal static void MapStop(WebApplication app, BacktestingControlHttpAccess access, Guid owner,
        StackProcessIdentity controller, Action stop, Action observed)
    {
        app.MapPost("/api/backtesting/host/stop", async (HttpContext http) =>
        {
            if (!access.Allows(http)) return Results.Unauthorized();
            // Keep the established evidence/request limit; inspect one bounded body only after authentication.
            var bytes = new byte[65537]; var length = 0;
            while (length < bytes.Length)
            {
                var read = await http.Request.Body.ReadAsync(bytes.AsMemory(length), http.RequestAborted);
                if (read == 0) break;
                length += read;
            }
            if (length > 65536) return Results.BadRequest();
            if (length != 0)
            {
                try
                {
                    using var body = JsonDocument.Parse(bytes.AsMemory(0, length));
                    if (body.RootElement.ValueKind != JsonValueKind.Object) return Results.BadRequest();
                    var properties = body.RootElement.EnumerateObject().ToArray();
                    if (properties.Any(p => p.Name is not ("expectedStackOwnerToken" or "expectedController"))) return Results.BadRequest();
                    if (properties.Length != 0)
                    {
                        if (properties.Length != 2 || !body.RootElement.TryGetProperty("expectedStackOwnerToken", out var token)
                            || token.ValueKind != JsonValueKind.String || !Guid.TryParse(token.GetString(), out var expected) || expected != owner
                            || !body.RootElement.TryGetProperty("expectedController", out var process))
                            return Results.Conflict(new { Code = "BACKTEST.HOST.OWNER_FENCED" });
                        var identity = process.Deserialize<StackProcessIdentity>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                        if (identity is null || identity.ProcessId != controller.ProcessId || identity.StartedUtcTicks != controller.StartedUtcTicks
                            || !string.Equals(identity.ExecutablePath, controller.ExecutablePath, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                            return Results.Conflict(new { Code = "BACKTEST.HOST.OWNER_FENCED" });
                    }
                }
                catch (JsonException) { return Results.BadRequest(); }
            }
            observed(); stop();
            return Results.Accepted(value: new { Mode = "Backtesting", Stopping = true });
        });
    }
}
