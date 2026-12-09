using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.ResultViews;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;

namespace TomasAI.IFM.Application.Backtesting.Control;

public sealed record BacktestingResultsResponse(int Status, object Body);

/// <summary>Relays only authenticated cache reads. Tokens never enter response bodies or URLs.</summary>
public static class BacktestingResultsRelay
{
    static readonly HttpClient Client = new(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false, MaxConnectionsPerServer = 2 })
        { Timeout = TimeSpan.FromSeconds(2) };

    public static async Task<BacktestingResultsResponse> ReadAsync(BacktestingControlOutput output,
        BacktestingFrozenInputPreparation inputs, BacktestingHostOptions options, BacktestingRun run,
        BacktestingResultsHttpQuery request, CancellationToken token)
    {
        var frozen = await inputs.ReadForRunAsync(run, token).ConfigureAwait(false);
        var retained = await BacktestingRetainedResults.ReadAsync(run, frozen.Input,
            Path.Combine(options.StateRoot, "control", "workers", run.Id.Value.ToString("N")), request.Revision, token).ConfigureAwait(false);
        if (retained is not null) return new(200, request.Read(retained,
            await BacktestingRetainedResults.ReadQualifierAsync(Path.Combine(options.StateRoot, "control", "workers", run.Id.Value.ToString("N")), token).ConfigureAwait(false)));
        var endpoint = await output.GetEndpointAsync(run, token).ConfigureAwait(false);
        if (endpoint is null) return new(503, new { Code = run.IsTerminal ? "BACKTEST.RESULTS.NO_COVERAGE" : "BACKTEST.RESULTS.AWAITING_COMMITTED_SNAPSHOT" });
        var capabilityBytes = await BacktestingControlEvidence.ReadAsync(endpoint.CapabilityFile, token, 128).ConfigureAwait(false);
        var capability = System.Text.Encoding.UTF8.GetString(capabilityBytes);
        if (capability.Length != 64 || !capability.All(char.IsAsciiHexDigitLower))
            throw new InvalidDataException("BACKTEST.RESULTS.WORKER_CAPABILITY_INVALID");
        using var message = new HttpRequestMessage(HttpMethod.Get, new Uri(new Uri(endpoint.BaseUrl), request.WorkerPath()));
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", capability);
        message.Headers.Add("X-IFM-Backtesting-Run", run.Id.Value.ToString());
        message.Headers.Add("X-IFM-Backtesting-Generation", run.Generation.ToString(System.Globalization.CultureInfo.InvariantCulture));
        using var response = await Client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (response.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.ServiceUnavailable or HttpStatusCode.Conflict))
            return new(503, new { Code = "BACKTEST.RESULTS.OWNED_WORKER_READ_UNAVAILABLE" });
        if (response.Content.Headers.ContentLength > 4 * 1024 * 1024) throw new InvalidDataException("BACKTEST.RESULTS.RESPONSE_BOUND");
        await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var buffer = new MemoryStream(); var chunk = new byte[16384];
        while (true)
        {
            var count = await stream.ReadAsync(chunk, token).ConfigureAwait(false); if (count == 0) break;
            if (buffer.Length + count > 4 * 1024 * 1024) throw new InvalidDataException("BACKTEST.RESULTS.RESPONSE_BOUND");
            buffer.Write(chunk, 0, count);
        }
        using var document = JsonDocument.Parse(buffer.ToArray()); var page = document.RootElement;
        if (response.StatusCode == HttpStatusCode.OK)
        {
            var scope = page.GetProperty("scope");
            if (scope.GetProperty("runId").GetGuid() != run.Id.Value || scope.GetProperty("generation").GetInt64() != run.Generation
                || scope.GetProperty("requestSha256").GetString() != run.RequestSha256
                || scope.GetProperty("targetRegistrySha256").GetString() != run.TargetRegistrySha256
                || scope.GetProperty("sourceManifestSha256").GetString() != frozen.Input.SourceManifestSha256
                || scope.GetProperty("strategyPresetSha256").GetString() != frozen.Input.StrategyPresetSha256
                || request.Revision is not null && scope.GetProperty("revision").GetString() != request.Revision)
                throw new InvalidDataException("BACKTEST.RESULTS.RELAY_SCOPE_FENCED");
            return new(200, page.Clone());
        }
        var code = page.TryGetProperty("code", out var value) ? value.GetString() : null;
        return new((int)response.StatusCode, new { Code = code is { Length: < 160 } && code.StartsWith("BACKTEST.RESULTS.", StringComparison.Ordinal)
            ? code : "BACKTEST.RESULTS.OWNED_WORKER_READ_UNAVAILABLE" });
    }
}
