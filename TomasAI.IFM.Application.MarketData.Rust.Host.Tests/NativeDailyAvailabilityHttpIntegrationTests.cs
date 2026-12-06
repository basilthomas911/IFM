using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using NSubstitute;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Rust.Api;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Shared.MarketData.Contracts.Historical;
using Xunit;

namespace TomasAI.IFM.Application.MarketData.Rust.Host.Tests;

public sealed partial class NativeIndicatorSeedTests
{
    sealed class NativeHistoryFactAttribute : FactAttribute
    {
        public NativeHistoryFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("IFM_TEST_NATIVE_HISTORY_LIBRARY")))
                Skip = "Set IFM_TEST_NATIVE_HISTORY_LIBRARY to the built native DLL; uses loopback HTTP only.";
        }
    }

    [NativeHistoryFact]
    public async Task Actual_native_schema_availability_over_http_blocks_unpublished_daily_seed_then_recovers()
    {
        var now = new DateTimeOffset(2026, 12, 1, 22, 0, 27, TimeSpan.Zero);
        var end = new DateTimeOffset(2026, 12, 1, 22, 0, 0, TimeSpan.Zero);
        await using var http = new AvailabilityHttpFixture(end.AddMinutes(-10));
        await using var runtime = new NativeMarketDataRuntime(Environment.GetEnvironmentVariable("IFM_TEST_NATIVE_HISTORY_LIBRARY")!, 2);
        runtime.ConfigureApiClock(now, false);
        runtime.ConfigureHistory(http.Endpoint, new string('x', 32), ["127.0.0.1:9"]);
        var native = new NativeHistoricalProvider(runtime, TimeSpan.FromSeconds(5));
        var provider = Substitute.For<IMarketDataHistoricalProvider, IHistoricalProviderAvailability>();
        ((IHistoricalProviderAvailability)provider).GetAvailableEndAsync(Arg.Any<HistoricalProviderRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => native.GetAvailableEndAsync(call.Arg<HistoricalProviderRequest>(), call.Arg<CancellationToken>()));
        provider.EstimateAsync(Arg.Any<HistoricalProviderRequest>(), Arg.Any<CancellationToken>())
            .Returns(new HistoricalProviderEstimate(0m, 1000, 100, now));
        provider.OpenRangeAsync(Arg.Any<HistoricalProviderRequest>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(call => new Reader(Minutes(call.Arg<HistoricalProviderRequest>())));
        var (database, saved) = Cache();
        var host = Create(provider, database, now: now);

        Assert.Empty(await host.ReadAsync(Contract, TimeFrameType.Daily, default));
        Assert.Empty(saved);
        Assert.DoesNotContain(provider.ReceivedCalls(), c => c.GetMethodInfo().Name is "EstimateAsync" or "OpenRangeAsync");
        Assert.Equal(1, http.Requests);

        http.AvailableEnd = end;
        var bars = await host.ReadAsync(Contract, TimeFrameType.Daily, default);
        Assert.Equal(48, bars.Length);
        Assert.Equal(end, bars[^1].IntervalEndUtc);
        Assert.Equal(48, saved.Count);
        Assert.Equal(2, http.Requests);
    }

    sealed class AvailabilityHttpFixture : IAsyncDisposable
    {
        readonly TcpListener listener = new(IPAddress.Loopback, 0);
        readonly CancellationTokenSource stop = new();
        readonly Task server;
        long endTicks;
        int requests;
        public int Requests => Volatile.Read(ref requests);
        public DateTimeOffset AvailableEnd { set => Interlocked.Exchange(ref endTicks, value.UtcTicks); }
        public string Endpoint => $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";

        public AvailabilityHttpFixture(DateTimeOffset end)
        {
            AvailableEnd = end;
            listener.Start();
            server = ServeAsync();
        }

        async Task ServeAsync()
        {
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    using var client = await listener.AcceptTcpClientAsync(stop.Token);
                    await using var stream = client.GetStream();
                    using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, true);
                    var first = await reader.ReadLineAsync(stop.Token);
                    Assert.Contains("metadata.get_dataset_range", first);
                    Assert.Contains("dataset=GLBX.MDP3", first);
                    while (await reader.ReadLineAsync(stop.Token) is { Length: > 0 }) { }
                    Interlocked.Increment(ref requests);
                    // The dataset end deliberately leads the minute schema. Using
                    // overall coverage would reproduce the original bad request.
                    var range = new { start = "2010-06-06T00:00:00Z", end = new DateTimeOffset(Interlocked.Read(ref endTicks), TimeSpan.Zero).ToString("O") };
                    var body = JsonSerializer.SerializeToUtf8Bytes(new
                    {
                        start = range.start, end = "2026-12-02T00:00:00Z",
                        schema = new Dictionary<string, object> { ["ohlcv-1m"] = range }
                    });
                    await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"), stop.Token);
                    await stream.WriteAsync(body, stop.Token);
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        }

        public async ValueTask DisposeAsync()
        {
            await stop.CancelAsync();
            listener.Stop();
            try { await server.WaitAsync(TimeSpan.FromSeconds(5)); }
            finally { stop.Dispose(); }
        }
    }
}
