using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Commands;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Queries;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;

/// <summary>Real loopback Kestrel/HTTP qualification with administrative actor
/// substitutes. No real worker, reset, database, strategy or order is installed.</summary>
public sealed class BacktestingControlHttpTests : IAsyncLifetime
{
    const string Token = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    sealed class Ready : IBacktestingControlReadiness
    { public bool IsReady { get; set; } = true; public bool TradingBusinessActivated { get; set; } }
    sealed class Admission : IBacktestingRunAdmissionReadiness
    { public bool IsQualified { get; set; } = true; public string? UnavailableReason => IsQualified ? null : "BACKTEST.WORKER.NOT_QUALIFIED"; }
    sealed class Preparation : IBacktestingControlInputPreparation
    {
        internal int Calls; internal bool RefuseCalls;
        public Task<IReadOnlyList<BacktestingInputChoice>> ListAsync(CancellationToken physicalCancellation)
            => Task.FromResult<IReadOnlyList<BacktestingInputChoice>>([new("HTTP mechanics only", new('b', 64), new('c', 64), new(2026, 11, 1), new(2026, 11, 30))]);
        public Task<PreparedBacktestingControlStart> PrepareAsync(BacktestingStartInput input, CancellationToken physicalCancellation)
        {
            Interlocked.Increment(ref Calls);
            if (RefuseCalls) throw new InvalidOperationException("Retry must not depend on disposable preparation/worker services.");
            return Task.FromResult(new PreparedBacktestingControlStart(new(input.OperationId), 1, input.OperationId,
                BacktestingInputFingerprint.Compute(input), new('d', 64), new('e', 64), new('f', 32), "HTTP-only qualification; no effects installed."));
        }
    }
    readonly Ready ready = new(); readonly Admission admission = new(); readonly Preparation preparation = new();
    readonly IActorService actors = Substitute.For<IActorService>();
    BacktestingRun? stored;
    WebApplication app = null!; HttpClient client = null!;
    static BacktestingStartInput Input() => new(Guid.NewGuid(), new(2026, 11, 4), new(2026, 11, 4), 50_000m, new('b', 64), new('c', 64));
    public async Task InitializeAsync()
    {
        actors.RequestAsync<BacktestingControlStatus, GetSystemAdminBacktestingStatusQuery>(Arg.Any<GetSystemAdminBacktestingStatusQuery>(), Arg.Any<CancellationToken>())
            .Returns(_ => ValueTask.FromResult<ServiceResult<BacktestingControlStatus>>(new ServiceOk<BacktestingControlStatus>(new(stored is { IsTerminal: false } ? stored : null, stored))));
        actors.RequestAsync<BacktestingRun, GetSystemAdminBacktestingOperationQuery>(Arg.Any<GetSystemAdminBacktestingOperationQuery>(), Arg.Any<CancellationToken>())
            .Returns(call => ValueTask.FromResult<ServiceResult<BacktestingRun>>(stored is not null && stored.OperationId == call.Arg<GetSystemAdminBacktestingOperationQuery>().OperationId
                ? new ServiceOk<BacktestingRun>(stored) : new ServiceFailed<BacktestingRun>(404, "BACKTEST.OPERATION.NOT_FOUND")));
        actors.RequestAsync<BacktestingRun, GetSystemAdminBacktestingRunQuery>(Arg.Any<GetSystemAdminBacktestingRunQuery>(), Arg.Any<CancellationToken>())
            .Returns(call => ValueTask.FromResult<ServiceResult<BacktestingRun>>(stored is not null && stored.Id == call.Arg<GetSystemAdminBacktestingRunQuery>().EntityId
                ? new ServiceOk<BacktestingRun>(stored) : new ServiceFailed<BacktestingRun>(404, "BACKTEST.RUN.NOT_FOUND")));
        actors.SendAsync<StartSystemAdminBacktestingRunCommand, BacktestingRunId>(Arg.Any<StartSystemAdminBacktestingRunCommand>(), Arg.Any<BacktestingRunId>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var command = call.Arg<StartSystemAdminBacktestingRunCommand>();
                stored = new() { Id = command.EntityId, OperationId = command.OperationId, Generation = command.Generation, Revision = 1,
                    RequestSha256 = command.RequestSha256, TargetRegistrySha256 = command.TargetRegistrySha256,
                    InfrastructureInstance = command.InfrastructureInstance, EvidenceSha256 = command.EvidenceSha256,
                    AcceptedAtUtc = command.RequestedAtUtc, UpdatedAtUtc = command.RequestedAtUtc, Stage = BacktestingRunStage.Accepted };
                return ValueTask.FromResult<ServiceResult<Guid>>(new ServiceOk<Guid>(command.CommandId));
            });
        actors.SendAsync<StopSystemAdminBacktestingRunCommand, BacktestingRunId>(Arg.Any<StopSystemAdminBacktestingRunCommand>(), Arg.Any<BacktestingRunId>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var command = call.Arg<StopSystemAdminBacktestingRunCommand>();
                stored = stored! with { Stage = BacktestingRunStage.Stopping, Revision = stored.Revision + 1 };
                return ValueTask.FromResult<ServiceResult<Guid>>(new ServiceOk<Guid>(command.CommandId));
            });
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Backtesting", Args = [] });
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel(options => { options.Listen(IPAddress.Loopback, 0); options.Limits.MaxRequestBodySize = 16 * 1024; });
        builder.Services.AddSingleton(actors); builder.Services.AddSingleton<IBacktestingControlReadiness>(ready);
        builder.Services.AddSingleton<IBacktestingRunAdmissionReadiness>(admission);
        builder.Services.AddSingleton<IBacktestingControlInputPreparation>(preparation); builder.Services.AddSingleton<BacktestingControlGateway>();
        app = builder.Build(); app.MapBacktestingControl(new(Token)); await app.StartAsync();
        client = new() { BaseAddress = new Uri(app.Urls.Single()), Timeout = TimeSpan.FromSeconds(10) };
    }
    void Authenticate() => client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token);

    [Fact]
    public async Task AuthenticationAndBootstrapAreEnforcedBeforeAnyControlActorOrPreparationWork()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/backtesting/status")).StatusCode);
        Assert.Empty(actors.ReceivedCalls()); Authenticate(); ready.IsReady = false;
        using var response = await client.GetAsync("/api/backtesting/status"); response.EnsureSuccessStatusCode();
        var status = await response.Content.ReadFromJsonAsync<JsonElement>(); Assert.False(status.GetProperty("canStart").GetBoolean());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostAsJsonAsync("/api/backtesting/start", Input())).StatusCode);
        Assert.Equal(0, preparation.Calls); Assert.Empty(actors.ReceivedCalls());
    }
    [Fact]
    public async Task DuplicateStartAndStopKeepWorkingWhileDisposableWorkerPreparationIsUnavailable()
    {
        Authenticate(); var input = Input();
        using var start = await client.PostAsJsonAsync("/api/backtesting/start", input);
        Assert.Equal(HttpStatusCode.Accepted, start.StatusCode); Assert.Equal(1, preparation.Calls);
        var accepted = await start.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(stored!.Id.Value, accepted.GetProperty("runId").GetGuid());
        Assert.Equal("Accepted", accepted.GetProperty("stage").GetString());
        admission.IsQualified = false; preparation.RefuseCalls = true;
        using var duplicate = await client.PostAsJsonAsync("/api/backtesting/start", input);
        duplicate.EnsureSuccessStatusCode(); Assert.Equal(1, preparation.Calls);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/backtesting/start", input with { InitialCapitalUsd = 60_000m })).StatusCode);
        var stopInput = new BacktestingStopInput(stored!.Id.Value, stored.Generation, stored.Revision, Guid.NewGuid());
        using var stop = await client.PostAsJsonAsync("/api/backtesting/stop", stopInput); stop.EnsureSuccessStatusCode();
        Assert.Equal("Stopping", (await stop.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("stage").GetString());
        Assert.Equal(BacktestingRunStage.Stopping, stored.Stage); Assert.Equal(2, stored.Revision);
        (await client.PostAsJsonAsync("/api/backtesting/stop", stopInput)).EnsureSuccessStatusCode();
        await actors.Received(1).SendAsync<StartSystemAdminBacktestingRunCommand, BacktestingRunId>(Arg.Any<StartSystemAdminBacktestingRunCommand>(), Arg.Any<BacktestingRunId>(), Arg.Any<CancellationToken>());
        await actors.Received(1).SendAsync<StopSystemAdminBacktestingRunCommand, BacktestingRunId>(Arg.Any<StopSystemAdminBacktestingRunCommand>(), Arg.Any<BacktestingRunId>(), Arg.Any<CancellationToken>());
    }
    [Fact]
    public async Task UnknownScopeFieldsAndAnUnqualifiedNewStartCannotReachTheCommandActor()
    {
        Authenticate(); var input = Input();
        var json = JsonSerializer.SerializeToNode(input, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        json["brokerEnvironment"] = "Live";
        using var unknown = await client.PostAsync("/api/backtesting/start", new StringContent(json.ToJsonString(), System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode); Assert.Equal(0, preparation.Calls);
        admission.IsQualified = false;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostAsJsonAsync("/api/backtesting/start", input)).StatusCode);
        await actors.DidNotReceive().SendAsync<StartSystemAdminBacktestingRunCommand, BacktestingRunId>(Arg.Any<StartSystemAdminBacktestingRunCommand>(), Arg.Any<BacktestingRunId>(), Arg.Any<CancellationToken>());
    }
    [Fact]
    public void InputFingerprintIsStableAcrossDecimalFormattingAndSeparatesIntentFromOperationalIdentity()
    {
        var input = Input(); var first = BacktestingInputFingerprint.Compute(input);
        Assert.Equal(first, BacktestingInputFingerprint.Compute(input with { OperationId = Guid.NewGuid(), InitialCapitalUsd = 50_000.00m }));
        Assert.NotEqual(first, BacktestingInputFingerprint.Compute(input with { InitialCapitalUsd = 50_000.01m }));
        Assert.Throws<BacktestingControlFailure>(() => BacktestingInputFingerprint.Compute(input with { InitialCapitalUsd = 50_000.001m }));
    }
    [Fact]
    public void AccessCapabilityRejectsNonloopbackPeersAndIncorrectTokens()
    {
        var access = new BacktestingControlHttpAccess(Token); var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.1"); context.Request.Headers.Authorization = "Bearer " + Token;
        Assert.False(access.Allows(context)); context.Connection.RemoteIpAddress = IPAddress.IPv6Loopback; Assert.True(access.Allows(context));
        context.Request.Headers.Authorization = "Bearer " + new string('b', 64); Assert.False(access.Allows(context));
    }
    public async Task DisposeAsync()
    {
        client.Dispose(); using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await app.StopAsync(deadline.Token); await app.DisposeAsync();
    }
}
