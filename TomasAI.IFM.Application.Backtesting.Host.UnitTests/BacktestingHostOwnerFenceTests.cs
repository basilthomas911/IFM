using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;

public sealed class BacktestingHostOwnerFenceTests
{
    [Theory]
    [InlineData("/api/backtesting/start", "POST")]
    [InlineData("/api/backtesting/stop", "POST")]
    [InlineData("/api/backtesting/status", "GET")]
    [InlineData("/api/backtesting/runs/example/results", "GET")]
    public async Task Replacement_controller_rejects_frozen_old_owner_without_route_dispatch(string path, string method)
    {
        await using var server = await Fixture.Start();
        server.Client.DefaultRequestHeaders.Add(BacktestingHostOwnership.OwnerHeader, Guid.NewGuid().ToString());
        using var response = await server.Client.SendAsync(new(new HttpMethod(method), path));
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode); Assert.Equal(0, server.Dispatched); Assert.Equal(0, server.Stops);
    }

    [Fact]
    public async Task Frozen_old_client_cannot_mutate_a_new_server_on_the_same_port_with_the_same_capability()
    {
        var original = await Fixture.Start();
        var endpoint = original.Client.BaseAddress!; var oldOwner = original.Owner; var oldController = original.Controller;
        await original.DisposeAsync();
        await using var replacement = await Fixture.Start(port: endpoint.Port);
        using var client = new HttpClient { BaseAddress = endpoint };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new('a', 64));
        client.DefaultRequestHeaders.Add(BacktestingHostOwnership.OwnerHeader, oldOwner.ToString());
        using var start = await client.PostAsJsonAsync("/api/backtesting/start", new { });
        using var stop = await client.PostAsJsonAsync("/api/backtesting/host/stop", new { expectedStackOwnerToken = oldOwner, expectedController = oldController });
        Assert.Equal(HttpStatusCode.Conflict, start.StatusCode); Assert.Equal(HttpStatusCode.Conflict, stop.StatusCode);
        Assert.Equal(0, replacement.Dispatched); Assert.Equal(0, replacement.Stops);
        replacement.Client.DefaultRequestHeaders.Add(BacktestingHostOwnership.OwnerHeader, replacement.Owner.ToString());
        using var current = await replacement.Client.GetAsync("/api/backtesting/status");
        Assert.Equal(HttpStatusCode.OK, current.StatusCode);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Correct_owner_header_and_legacy_omission_preserve_route_dispatch(bool header)
    {
        await using var server = await Fixture.Start();
        if (header) server.Client.DefaultRequestHeaders.Add(BacktestingHostOwnership.OwnerHeader, server.Owner.ToString());
        using var response = await server.Client.GetAsync("/api/backtesting/status");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode); Assert.Equal(1, server.Dispatched);
    }

    [Theory]
    [InlineData("not-a-token", false)] [InlineData("00000000-0000-0000-0000-000000000000", false)] [InlineData("valid", true)]
    public async Task Invalid_or_unavailable_owner_is_never_treated_as_legacy(string value, bool missing)
    {
        await using var server = await Fixture.Start(missing);
        server.Client.DefaultRequestHeaders.Add(BacktestingHostOwnership.OwnerHeader, value == "valid" ? server.Owner.ToString() : value);
        using var response = await server.Client.GetAsync("/api/backtesting/status");
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode); Assert.Equal(0, server.Dispatched);
    }

    [Fact]
    public async Task Owner_header_does_not_bypass_authentication()
    {
        await using var server = await Fixture.Start();
        server.Client.DefaultRequestHeaders.Authorization = null;
        server.Client.DefaultRequestHeaders.Add(BacktestingHostOwnership.OwnerHeader, server.Owner.ToString());
        using var response = await server.Client.PostAsJsonAsync("/api/backtesting/host/stop", new { });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode); Assert.Equal(0, server.Stops);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Exact_current_stop_proof_and_legacy_empty_object_stop_only_current_host(bool proof)
    {
        await using var server = await Fixture.Start();
        using var response = await server.Client.PostAsJsonAsync("/api/backtesting/host/stop", proof
            ? (object)new { expectedStackOwnerToken = server.Owner, expectedController = server.Controller } : new { });
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode); Assert.Equal(1, server.Stops);
    }

    [Theory]
    [InlineData("token")] [InlineData("pid")] [InlineData("ticks")] [InlineData("path")] [InlineData("partial")]
    public async Task Tampered_reused_or_incomplete_stop_proof_cannot_stop_replacement_host(string variant)
    {
        await using var server = await Fixture.Start();
        var controller = variant switch
        {
            "pid" => server.Controller with { ProcessId = server.Controller.ProcessId + 1 },
            "ticks" => server.Controller with { StartedUtcTicks = server.Controller.StartedUtcTicks - 1 },
            "path" => server.Controller with { ExecutablePath = Path.Combine(Path.GetTempPath(), "foreign-host.exe") },
            _ => server.Controller
        };
        var body = variant == "partial" ? (object)new { expectedStackOwnerToken = server.Owner }
            : new { expectedStackOwnerToken = variant == "token" ? Guid.NewGuid() : server.Owner, expectedController = controller };
        using var response = await server.Client.PostAsJsonAsync("/api/backtesting/host/stop", body);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode); Assert.Equal(0, server.Stops);
    }

    [Fact]
    public async Task Legacy_no_body_still_works_but_oversized_or_malformed_proof_never_dispatches_stop()
    {
        await using var server = await Fixture.Start();
        using var oversized = await server.Client.PostAsync("/api/backtesting/host/stop", new StringContent(new('x', 65537), Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, oversized.StatusCode); Assert.Equal(0, server.Stops);
        using var malformed = await server.Client.PostAsync("/api/backtesting/host/stop", new StringContent("{", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode); Assert.Equal(0, server.Stops);
        using var empty = await server.Client.PostAsync("/api/backtesting/host/stop", null);
        Assert.Equal(HttpStatusCode.Accepted, empty.StatusCode); Assert.Equal(1, server.Stops);
    }

    [Fact]
    public void Direct_legacy_discovery_omits_unproven_launch_owner_and_keeps_original_schema()
    {
        var root = Path.Combine(Path.GetTempPath(), "IFM-StackOwnershipTests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        try
        {
            using var lease = StackSessionLease.Acquire(root, StackMode.Backtesting, root);
            using var process = Process.GetCurrentProcess(); var controller = StackProcessIdentity.Capture(process);
            var options = new BacktestingHostOptions(1, root, root, root, "unused", "unused", "unused", "unused", null,
                "unused", "unused", Path.Combine(root, "control.token"), 35001, [], TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
            using var json = JsonDocument.Parse(BacktestingHostOwnership.Discovery(options, lease, controller, null));
            Assert.Equal(1, json.RootElement.GetProperty("Version").GetInt32());
            Assert.Equal(lease.Token, json.RootElement.GetProperty("StackOwnerToken").GetGuid());
            Assert.False(json.RootElement.TryGetProperty("LaunchOwner", out _)); Assert.False(json.RootElement.TryGetProperty("ExternalUi", out _));
            using var external = JsonDocument.Parse(BacktestingHostOwnership.Discovery(options, lease, controller, controller));
            Assert.Equal(controller.ProcessId, external.RootElement.GetProperty("ExternalUi").GetProperty("ProcessId").GetInt32());
            Assert.False(external.RootElement.TryGetProperty("LaunchOwner", out _));
        }
        finally
        {
            var allowed = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "IFM-StackOwnershipTests")) + Path.DirectorySeparatorChar;
            if (!Path.GetFullPath(root).StartsWith(allowed, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Cleanup escaped test root.");
            Directory.Delete(root, true);
        }
    }

    sealed class Fixture : IAsyncDisposable
    {
        public readonly Guid Owner = Guid.NewGuid();
        public readonly StackProcessIdentity Controller;
        public int Dispatched, Stops;
        public HttpClient Client = null!;
        WebApplication app = null!;
        Fixture() { using var current = Process.GetCurrentProcess(); Controller = StackProcessIdentity.Capture(current); }
        public static async Task<Fixture> Start(bool missingOwner = false, int port = 0)
        {
            var fixture = new Fixture();
            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [], EnvironmentName = "Testing" });
            builder.Logging.ClearProviders(); builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, port));
            fixture.app = builder.Build();
            var access = new BacktestingControlHttpAccess(new('a', 64));
            BacktestingHostOwnership.UseOwnerFence(fixture.app, access, missingOwner ? null : fixture.Owner);
            BacktestingHostOwnership.MapStop(fixture.app, access, fixture.Owner, fixture.Controller,
                () => fixture.Stops++, () => { });
            fixture.app.MapGet("/api/backtesting/status", () => { fixture.Dispatched++; return Results.Ok(); });
            fixture.app.MapGet("/api/backtesting/runs/example/results", () => { fixture.Dispatched++; return Results.Ok(); });
            fixture.app.MapPost("/api/backtesting/start", () => { fixture.Dispatched++; return Results.Ok(); });
            fixture.app.MapPost("/api/backtesting/stop", () => { fixture.Dispatched++; return Results.Ok(); });
            await fixture.app.StartAsync();
            fixture.Client = new HttpClient { BaseAddress = new Uri(fixture.app.Urls.Single()) };
            fixture.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new('a', 64));
            return fixture;
        }
        public async ValueTask DisposeAsync() { Client.Dispose(); await app.StopAsync(); await app.DisposeAsync(); }
    }
}
