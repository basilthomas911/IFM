using FluentAssertions;
using NATS.Client.Core;
using NSubstitute;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento.Workers;
using TomasAI.IFM.Application.MarketData.Remote;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Shared.MarketData.Contracts.Ticker;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Serializers;
using TomasAI.IFM.Shared.EventSourcing;
namespace TomasAI.IFM.Application.MarketData.UnitTests;

public sealed class MarketDataApiNatsContractTests
{
    private static string BrokerUrl => Harness.ExplicitBrokerUrl.Value;

    [Fact(Timeout = 15000)]
    public async Task Committed_reconciliation_preserves_the_native_deadline_over_real_NATS()
    {
        await using var connections = new NatsConnectionManager();
        var connection = new MarketDataHostConnection(connections, BrokerUrl, "handoff" + Guid.NewGuid().ToString("N"));
        var nats = await connection.GetClientAsync(default);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var subscription = await nats.Connection.SubscribeCoreAsync<MarketDataHostRequest>(connection.Scope + ".control",
            serializer: NatsMessagePackSerializer<MarketDataHostRequest>.Default, cancellationToken: deadline.Token);
        var server = Task.Run(async () =>
        {
            await foreach (var message in subscription.Msgs.ReadAllAsync(deadline.Token))
            {
                Assert.Equal("api/ReconcileCommittedSubscriptionsAsync", message.Data!.Path);
                Assert.Equal(DateTime.MaxValue, message.Data.DeadlineUtc);
                await message.ReplyAsync(new MarketDataHostReply(MarketDataHostConnection.Encode(true), null),
                    serializer: NatsMessagePackSerializer<MarketDataHostReply>.Default, cancellationToken: deadline.Token);
                break;
            }
        }, deadline.Token);
        await nats.PingAsync(deadline.Token);
        Assert.True(await connection.PostAsync<bool>("api/ReconcileCommittedSubscriptionsAsync", new { }, deadline.Token));
        await server.WaitAsync(deadline.Token);
        Assert.False(MarketDataHostConnection.IsRecoveryRequest("api/GetBackendStatusAsync"));
    }

    [Fact(Timeout = 15000)]
    public async Task Existing_API_supports_nullable_owner_and_polymorphic_result_over_real_NATS()
    {
        await using var connections = new NatsConnectionManager();
        var connection = new MarketDataHostConnection(connections, BrokerUrl, "apitest" + Guid.NewGuid().ToString("N"));
        var backend = Substitute.For<IMarketDataApi>();
        var owner = new TickerStreamOwner("Test", "1", "put");
        backend.StartStreamingFuturesTickDataAsync("ES", owner).Returns(true);
        backend.GetTradeStrategySymbolsAsync(default, Arg.Any<CancellationToken>())
            .Returns(new ServiceOk<TradeStrategySymbolReadModel[]>([]));
        var dispatcher = new MarketDataApiDispatcher(backend);
        var nats = await connection.GetClientAsync(CancellationToken.None);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var subscription = await nats.Connection.SubscribeCoreAsync<MarketDataHostRequest>(connection.Scope + ".control",
            serializer: NatsMessagePackSerializer<MarketDataHostRequest>.Default, cancellationToken: deadline.Token);
        var server = Task.Run(async () =>
        {
            var handled = 0;
            await foreach (var message in subscription.Msgs.ReadAllAsync(deadline.Token))
            {
                var payload = await dispatcher.InvokeAsync(MarketDataHostConnection.Decode<MarketDataApiCall>(message.Data!.Payload), deadline.Token);
                await message.ReplyAsync(new MarketDataHostReply(payload, null),
                    serializer: NatsMessagePackSerializer<MarketDataHostReply>.Default, cancellationToken: deadline.Token);
                if (++handled == 2) break;
            }
        }, deadline.Token);
        await nats.PingAsync(deadline.Token);
        var client = new MarketDataApiClient(connection, Substitute.For<IMarketDataApi>());
        (await client.StartStreamingFuturesTickDataAsync("ES", owner)).Should().BeTrue();
        var symbols = await client.GetTradeStrategySymbolsAsync(default, deadline.Token);
        symbols.Success.Should().BeTrue();
        await backend.Received(1).StartStreamingFuturesTickDataAsync("ES", owner);
        await server.WaitAsync(deadline.Token);
    }

    [Fact(Timeout = 15000)]
    public async Task Historical_availability_boundary_and_unsupported_null_cross_real_NATS()
    {
        await using var connections = new NatsConnectionManager();
        var connection = new MarketDataHostConnection(connections, BrokerUrl, "availabilitytest" + Guid.NewGuid().ToString("N"));
        var backend = Substitute.For<IMarketDataApi>();
        var request = new TomasAI.IFM.Application.MarketData.Contracts.Historical.MarketDataHistoricalRequest {
            DataLoadAttemptId = Guid.NewGuid(), Series = [], StartDate = new(2025,10,28), EndDate = new(2026,10,28),
            MaximumCostUsd = 10, MaximumBytes = 1_000_000, NormalizationVersion = "test", RequestedBy = "test" };
        DateTimeOffset? expected = new DateTimeOffset(2026, 10, 28, 0, 0, 0, TimeSpan.Zero);
        backend.GetHistoricalAvailableEndAsync(Arg.Any<TomasAI.IFM.Application.MarketData.Contracts.Historical.MarketDataHistoricalRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(expected), Task.FromResult<DateTimeOffset?>(null));
        var dispatcher = new MarketDataApiDispatcher(backend);
        var nats = await connection.GetClientAsync(CancellationToken.None);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var subscription = await nats.Connection.SubscribeCoreAsync<MarketDataHostRequest>(connection.Scope + ".control",
            serializer: NatsMessagePackSerializer<MarketDataHostRequest>.Default, cancellationToken: deadline.Token);
        var server = Task.Run(async () => {
            var handled = 0;
            await foreach (var message in subscription.Msgs.ReadAllAsync(deadline.Token)) {
                var payload = await dispatcher.InvokeAsync(MarketDataHostConnection.Decode<MarketDataApiCall>(message.Data!.Payload), deadline.Token);
                await message.ReplyAsync(new MarketDataHostReply(payload, null), serializer: NatsMessagePackSerializer<MarketDataHostReply>.Default, cancellationToken: deadline.Token);
                if (++handled == 2) break;
            }
        }, deadline.Token);
        await nats.PingAsync(deadline.Token);
        var client = new MarketDataApiClient(connection, Substitute.For<IMarketDataApi>());
        Assert.Equal(expected, await client.GetHistoricalAvailableEndAsync(request, deadline.Token));
        Assert.Null(await client.GetHistoricalAvailableEndAsync(request, deadline.Token));
        await server.WaitAsync(deadline.Token);
    }

    [Fact(Timeout = 5000)]
    public async Task API_dispatch_deadline_does_not_wait_for_a_noncooperative_implementation()
    {
        var backend = Substitute.For<IMarketDataApi>();
        backend.StopAsync(new DateOnly(2026, 10, 21)).Returns(new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously).Task);
        var method = typeof(IMarketDataApi).GetMethod(nameof(IMarketDataApi.StopAsync))!;
        var call = new MarketDataApiCall(MarketDataApiClient.Signature(method), [MarketDataHostConnection.Encode(new DateOnly(2026, 10, 21))]);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new MarketDataApiDispatcher(backend).InvokeAsync(call, timeout.Token));
    }

    [Fact]
    public async Task Dispatcher_rejects_undeclared_operations()
    {
        var dispatcher = new MarketDataApiDispatcher(Substitute.For<IMarketDataApi>());
        await Assert.ThrowsAsync<MarketDataApiRequestRejectedException>(() => dispatcher.InvokeAsync(new("System.Environment.Exit", []), CancellationToken.None));
    }

    [Theory]
    [InlineData("lifecycle")]
    [InlineData("host")]
    [InlineData("count")]
    [InlineData("payload")]
    public async Task Dispatcher_classifies_request_rejections_before_invoking_backend(string failure)
    {
        var backend = Substitute.For<IMarketDataApi>();
        var name = failure switch { "lifecycle" => nameof(IMarketDataApi.StopAsync), "host" => nameof(IMarketDataApi.ResetMarketDataAsync), _ => nameof(IMarketDataApi.GetFuturesContractAsync) };
        var method = typeof(IMarketDataApi).GetMethod(name)!;
        var call = new MarketDataApiCall(MarketDataApiClient.Signature(method), failure == "payload" ? [[0xc1]] : []);
        await Assert.ThrowsAsync<MarketDataApiRequestRejectedException>(() =>
            new MarketDataApiDispatcher(backend, allowLifecycle: false).InvokeAsync(call, default));
        Assert.Empty(backend.ReceivedCalls());
    }

    [Fact]
    public async Task Backend_failure_is_preserved_as_processing_failure_instead_of_request_rejection()
    {
        var backend = Substitute.For<IMarketDataApi>();
        var failure = new InvalidDataException("Injected backend processing failure.");
        backend.GetFuturesContractAsync("ES").Returns(Task.FromException<FuturesContractV3ReadModel>(failure));
        var method = typeof(IMarketDataApi).GetMethod(nameof(IMarketDataApi.GetFuturesContractAsync))!;
        var actual = await Assert.ThrowsAsync<InvalidDataException>(() => new MarketDataApiDispatcher(backend, allowLifecycle: false)
            .InvokeAsync(new(MarketDataApiClient.Signature(method), [MarketDataHostConnection.Encode("ES")]), default));
        Assert.Same(failure, actual);
    }
}
