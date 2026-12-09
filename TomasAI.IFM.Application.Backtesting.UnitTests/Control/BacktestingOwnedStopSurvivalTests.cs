using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;
using TomasAI.IFM.Domain.SystemAdmin.Backtesting.Run.Command.Model;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Commands;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Queries;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;

public sealed partial class BacktestingProcessRunEffectsTests
{
    /// <summary>Actual supervisor, owned synthetic child, Stop/archive effects and
    /// loopback HTTP remain alive. Administrative actor persistence is substituted;
    /// this is not historical trading or production PostgreSQL qualification.</summary>
    [PythonFact]
    public async Task NormalRunStopJoinsTheRealOwnedChildButKeepsSupervisorAndHttpResponsive()
    {
        using var f = new Fixture(ArchiveWorker); await f.InitializeAsync();
        var current = f.Effect.Run with { Stage = BacktestingRunStage.Stopped };
        f.Actors.RequestAsync<BacktestingControlStatus, GetSystemAdminBacktestingStatusQuery>(Arg.Any<GetSystemAdminBacktestingStatusQuery>(), Arg.Any<CancellationToken>())
            .Returns(_ => ValueTask.FromResult<ServiceResult<BacktestingControlStatus>>(new ServiceOk<BacktestingControlStatus>(new(current.IsTerminal ? null : current, current))));
        f.Actors.RequestAsync<BacktestingRun, GetSystemAdminBacktestingRunQuery>(Arg.Any<GetSystemAdminBacktestingRunQuery>(), Arg.Any<CancellationToken>())
            .Returns(_ => ValueTask.FromResult<ServiceResult<BacktestingRun>>(new ServiceOk<BacktestingRun>(current)));
        void Register<T>() where T : class, IBacktestingRunCommand =>
            f.Actors.SendAsync<T, BacktestingRunId>(Arg.Any<T>(), Arg.Any<BacktestingRunId>(), Arg.Any<CancellationToken>()).Returns(call =>
            {
                var result = BacktestingRunComputation.Compute(call.Arg<T>(), current, DateTimeOffset.UtcNow);
                Assert.NotNull(result.Run); current = result.Run!;
                return ValueTask.FromResult<ServiceResult<Guid>>(new ServiceOk<Guid>(call.Arg<T>().CommandId));
            });
        Register<RecordSystemAdminBacktestingRunPreparationCommand>(); Register<BeginSystemAdminBacktestingReplayCommand>();
        Register<StopSystemAdminBacktestingRunCommand>(); Register<RecordSystemAdminBacktestingRunStoppedCommand>(); Register<FailSystemAdminBacktestingRunCommand>();
        var ready = new Ready(); var gateway = new BacktestingControlGateway(f.Actors, ready, ready);
        var supervisor = new BacktestingRunSupervisor(gateway, new(gateway, f.Actors, f.Effects), TimeSpan.FromMilliseconds(10), TimeSpan.FromSeconds(10));
        using var shutdown = new CancellationTokenSource(); var running = supervisor.RunAsync(shutdown.Token);
        Assert.True(supervisor.RecoveryCompleted);
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [], EnvironmentName = "Backtesting" });
        builder.Logging.ClearProviders(); builder.WebHost.UseKestrel(server => server.Listen(IPAddress.Loopback, 0));
        builder.Services.AddSingleton(f.Actors); builder.Services.AddSingleton<IBacktestingControlReadiness>(ready);
        builder.Services.AddSingleton<IBacktestingRunAdmissionReadiness>(ready); builder.Services.AddSingleton(gateway);
        builder.Services.AddSingleton<IBacktestingControlInputPreparation>(f.Inputs);
        await using var app = builder.Build(); const string capability = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        app.MapBacktestingControl(new(capability)); await app.StartAsync();
        var hostExit = Task.WhenAny(app.WaitForShutdownAsync(), running);
        using var client = new HttpClient { BaseAddress = new(app.Urls.Single()), Timeout = TimeSpan.FromSeconds(3) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", capability);
        try
        {
            current = f.Effect.Run;
            using var bound = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (current.Stage != BacktestingRunStage.Replaying) { await Task.Delay(10, bound.Token); if (running.IsCompleted) await running; }
            var invocation = await f.Effects.ReadInvocationAsync(current, bound.Token);
            while (!File.Exists(System.IO.Path.Combine(invocation.MutableDirectory, "replay-seen.json"))) await Task.Delay(10, bound.Token);
            var owner = await BacktestingControlEvidence.ReadAsync<BacktestingWorkerOwnership>(BacktestingOwnedWorkerProcess.OwnershipPath(invocation), bound.Token);
            Assert.Equal(ProcessIdentityStatus.Live, new StackProcessInspector().Inspect(owner.Worker));
            var response = await System.Net.Http.Json.HttpClientJsonExtensions.PostAsJsonAsync(client,"/api/backtesting/stop", new BacktestingStopInput(current.Id.Value, current.Generation, current.Revision, Guid.NewGuid()), bound.Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            while (current.Stage != BacktestingRunStage.Stopped) { await Task.Delay(10, bound.Token); if (running.IsCompleted) await running; }
            Assert.Equal(ProcessIdentityStatus.Missing, new StackProcessInspector().Inspect(owner.Worker));
            for (var repeat = 0; repeat < 5; repeat++)
            {
                using var status = JsonDocument.Parse(await client.GetStringAsync("/api/backtesting/status", bound.Token));
                Assert.Equal("Stopped", status.RootElement.GetProperty("currentRun").GetProperty("stage").GetString());
                Assert.True(status.RootElement.GetProperty("canStart").GetBoolean());
                await Task.Delay(25, bound.Token);
            }
            Assert.False(running.IsCompleted); Assert.False(hostExit.IsCompleted); Assert.True(supervisor.RecoveryCompleted);
        }
        finally { await shutdown.CancelAsync(); await running.WaitAsync(TimeSpan.FromSeconds(10)); await app.StopAsync(); }
    }
}
