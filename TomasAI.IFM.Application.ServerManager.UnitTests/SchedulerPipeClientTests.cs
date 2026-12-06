using FluentAssertions;
using TomasAI.IFM.Application.ServerManager.Contracts;

namespace TomasAI.IFM.Application.ServerManager.UnitTests;

public sealed class SchedulerPipeClientTests
{
    [Fact]
    public async Task Accepted_dashboard_query_uses_request_budget_instead_of_connection_budget()
    {
        var options = new SchedulerClientOptions { PipeName = "IFM.test." + Guid.NewGuid().ToString("N"),
            ConnectTimeoutMilliseconds = 500, RequestTimeoutMilliseconds = 5000 };
        await using var server = new System.IO.Pipes.NamedPipeServerStream(options.PipeName,
            System.IO.Pipes.PipeDirection.InOut, 1, System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.Asynchronous);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serving = Task.Run(async () =>
        {
            await server.WaitForConnectionAsync(timeout.Token);
            var header = new byte[4]; await server.ReadExactlyAsync(header, timeout.Token);
            var payload = new byte[System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(header)];
            await server.ReadExactlyAsync(payload, timeout.Token);
            var json = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);
            var request = System.Text.Json.JsonSerializer.Deserialize<SchedulerPipeRequest>(payload, json)!;
            await Task.Delay(750, timeout.Token);
            var dashboard = new SchedulerDashboardDto(new(SchedulerServiceState.Ready, "test", true, true, true, "Ready", DateTimeOffset.UtcNow), [], [], [], DateTimeOffset.UtcNow);
            var bytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new SchedulerPipeResponse(1, request.RequestId, true, null, null, dashboard), json);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(header, bytes.Length);
            await server.WriteAsync(header, timeout.Token); await server.WriteAsync(bytes, timeout.Token);
        }, timeout.Token);
        var result = await new SchedulerPipeClient(options).GetDashboardAsync(timeout.Token);
        await serving;
        result.Health.State.Should().Be(SchedulerServiceState.Ready);
    }
    [Fact]
    public async Task GetDashboard_returns_offline_when_optional_host_does_not_accept_connection()
    {
        var options = new SchedulerClientOptions
        {
            Enabled = true,
            PipeName = $"IFM.ServerManager.Missing.{Guid.NewGuid():N}",
            ConnectTimeoutMilliseconds = 25
        };

        var dashboard = await new SchedulerPipeClient(options).GetDashboardAsync(CancellationToken.None);

        dashboard.Health.State.Should().Be(SchedulerServiceState.Unhealthy);
        dashboard.Health.Message.Should().Contain("offline").And.Contain("25 ms");
        dashboard.TaskCatalog.Should().BeEmpty();
    }

    [Fact]
    public async Task GetDashboard_preserves_caller_cancellation()
    {
        var options = new SchedulerClientOptions
        {
            Enabled = true,
            PipeName = $"IFM.ServerManager.Missing.{Guid.NewGuid():N}",
            ConnectTimeoutMilliseconds = 10_000
        };
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var act = () => new SchedulerPipeClient(options).GetDashboardAsync(cancellation.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }
}
