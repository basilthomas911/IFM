using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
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
    [PythonTheory]
    [InlineData("malformed")]
    [InlineData("oversized")]
    [InlineData("foreign")]
    [InlineData("absent")]
    [InlineData("foreign-admission")]
    [InlineData("admission-operation")]
    [InlineData("admission-generation")]
    [InlineData("admission-hash")]
    [InlineData("legacy-absent")]
    public async Task Invalid_terminal_receipt_fails_joined_run_but_supervisor_and_HTTP_status_survive(string fault)
    {
        // Real test-owned child process/transport/join and concrete process effects.
        // The administrative actor boundary uses the actual computation, not a database/runtime.
        using var f = new Fixture(ArchiveWorker);
        var (stop, invocation, replay) = await StartArchiveWorker(f);
        var owner = await BacktestingControlEvidence.ReadAsync<BacktestingWorkerOwnership>(BacktestingOwnedWorkerProcess.OwnershipPath(invocation), default);
        await f.Workers.QuiesceAsync([owner], Guid.NewGuid(), default);
        await Assert.ThrowsAnyAsync<Exception>(async () => await replay);
        Assert.True(StackProcessInspector.IsOriginalProcessAbsent(new StackProcessInspector().Inspect(owner.Worker)));
        var completion = await BacktestingControlEvidence.ReadAsync<BacktestingWorkerCompletion>(invocation.CompletionReceiptPath, default);
        var originalEvidence = await File.ReadAllBytesAsync(completion.EvidencePath);
        var admission = Path.Combine(Path.GetDirectoryName(invocation.CompletionReceiptPath)!, "replay-admission.json");
        Assert.True(File.Exists(admission));
        switch (fault)
        {
            case "malformed": await File.WriteAllTextAsync(invocation.CompletionReceiptPath, "{invalid"); break;
            case "oversized": await File.WriteAllBytesAsync(invocation.CompletionReceiptPath,
                JsonSerializer.SerializeToUtf8Bytes(completion with { Detail = new('x', 70_000) })); break;
            case "foreign": await File.WriteAllBytesAsync(invocation.CompletionReceiptPath,
                JsonSerializer.SerializeToUtf8Bytes(completion with { RequestSha256 = new('f', 64) })); break;
            case "absent": File.Delete(invocation.CompletionReceiptPath); break;
            case "legacy-absent":
                File.Delete(invocation.CompletionReceiptPath);
                File.Delete(admission);
                File.Delete(Path.Combine(Path.GetDirectoryName(admission)!, "replay-transport-protocol.json")); break;
            case "foreign-admission":
            case "admission-operation":
            case "admission-generation":
            case "admission-hash":
                File.Delete(invocation.CompletionReceiptPath);
                var foreign = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(await File.ReadAllBytesAsync(admission))!;
                var key = fault switch { "admission-operation" => "OperationId", "admission-generation" => "Generation", "admission-hash" => "InvocationSha256", _ => "RunId" };
                foreign[key] = fault switch { "admission-generation" => JsonSerializer.SerializeToElement(invocation.Run.Generation + 1),
                    "admission-hash" => JsonSerializer.SerializeToElement(new string('f', 64)), _ => JsonSerializer.SerializeToElement(Guid.NewGuid()) };
                await File.WriteAllBytesAsync(admission, JsonSerializer.SerializeToUtf8Bytes(foreign)); break;
        }
        var invalidBytes = File.Exists(invocation.CompletionReceiptPath) ? await File.ReadAllBytesAsync(invocation.CompletionReceiptPath) : null;
        if (fault == "oversized")
        {
            var capped = await Assert.ThrowsAsync<InvalidDataException>(() => BacktestingControlEvidence.ReadAsync<BacktestingWorkerCompletion>(invocation.CompletionReceiptPath, default));
            Assert.Equal("BACKTEST.EVIDENCE.TOO_LARGE", capped.Message);
        }
        var current = stop;
        var commands = new List<FailSystemAdminBacktestingRunCommand>();
        f.Actors.RequestAsync<BacktestingControlStatus, GetSystemAdminBacktestingStatusQuery>(Arg.Any<GetSystemAdminBacktestingStatusQuery>(), Arg.Any<CancellationToken>())
            .Returns(_ => ValueTask.FromResult<ServiceResult<BacktestingControlStatus>>(new ServiceOk<BacktestingControlStatus>(new(current.IsTerminal ? null : current, current))));
        f.Actors.RequestAsync<BacktestingRun, GetSystemAdminBacktestingRunQuery>(Arg.Any<GetSystemAdminBacktestingRunQuery>(), Arg.Any<CancellationToken>())
            .Returns(_ => ValueTask.FromResult<ServiceResult<BacktestingRun>>(new ServiceOk<BacktestingRun>(current)));
        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Actors.SendAsync<FailSystemAdminBacktestingRunCommand, BacktestingRunId>(Arg.Any<FailSystemAdminBacktestingRunCommand>(), Arg.Any<BacktestingRunId>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var command = call.Arg<FailSystemAdminBacktestingRunCommand>(); commands.Add(command);
                var computed = BacktestingRunComputation.Compute(command, current, DateTimeOffset.UtcNow);
                current = computed.Run ?? throw new InvalidOperationException(computed.Rejection);
                failed.TrySetResult(); return ValueTask.FromResult<ServiceResult<Guid>>(new ServiceOk<Guid>(command.CommandId));
            });
        var ready = new Ready(); var gateway = new BacktestingControlGateway(f.Actors, ready, ready);
        // A reconstructed controller has no old in-memory child handles or
        // completion cache. Recover from the original owned files and exact PID absence.
        await using var restoredWorkers = new BacktestingOwnedWorkerProcess(f.Options, f.Lease);
        var restoredEffects = new BacktestingProcessRunEffects(f.Inputs, new(f.Resources), restoredWorkers, f.Options, f.Lease);
        var coordinator = new BacktestingRunCoordinator(gateway, f.Actors, restoredEffects);
        var supervisor = new BacktestingRunSupervisor(gateway, coordinator, TimeSpan.FromMilliseconds(5));
        using var shutdown = new CancellationTokenSource(); var running = supervisor.RunAsync(shutdown.Token);
        try
        {
            await failed.Task.WaitAsync(TimeSpan.FromSeconds(10));
            using var recovered = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (!supervisor.RecoveryCompleted)
            {
                if (running.IsCompleted) await running;
                await Task.Delay(5, recovered.Token);
            }
            Assert.Equal(BacktestingRunStage.Failed, current.Stage); Assert.Single(commands);
            Assert.True(supervisor.RecoveryCompleted); Assert.False(running.IsCompleted);
            Assert.NotEqual(stop.EvidenceSha256, current.EvidenceSha256);
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Backtesting", Args = [] });
            builder.Logging.ClearProviders(); builder.WebHost.UseKestrel(server => server.Listen(IPAddress.Loopback, 0));
            builder.Services.AddSingleton(f.Actors); builder.Services.AddSingleton<IBacktestingControlReadiness>(ready);
            builder.Services.AddSingleton<IBacktestingRunAdmissionReadiness>(ready); builder.Services.AddSingleton(gateway);
            builder.Services.AddSingleton<IBacktestingControlInputPreparation>(f.Inputs); builder.Services.AddSingleton(f.Inputs);
            builder.Services.AddSingleton(f.Options); builder.Services.AddSingleton(restoredEffects); builder.Services.AddSingleton<BacktestingControlOutput>();
            await using var app = builder.Build(); const string bearer = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
            app.MapBacktestingControl(new(bearer)); await app.StartAsync();
            using var client = new HttpClient { BaseAddress = new(app.Urls.Single()) };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            var response = await client.GetAsync("/api/backtesting/status"); Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var status = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Contains("Failed", status.RootElement.ToString(), StringComparison.Ordinal);
            for (var read = 0; read < 2; read++)
            {
                var outputResponse = await client.GetAsync($"/api/backtesting/runs/{current.Id.Value}/output");
                Assert.Equal(HttpStatusCode.OK, outputResponse.StatusCode);
                using var output = JsonDocument.Parse(await outputResponse.Content.ReadAsStringAsync());
                Assert.Equal(JsonValueKind.Null, output.RootElement.GetProperty("completion").ValueKind);
                Assert.Equal(JsonValueKind.Null, output.RootElement.GetProperty("results").ValueKind);
                var unavailable = output.RootElement.GetProperty("completionUnavailable");
                Assert.StartsWith("BACKTEST.", unavailable.GetProperty("code").GetString());
                Assert.Equal(invocation.CompletionReceiptPath, unavailable.GetProperty("originalReceiptPath").GetString());
                var artifact = unavailable.GetProperty("rejectionEvidencePath").GetString()!;
                Assert.Equal(BacktestingControlEvidence.Hash(await File.ReadAllBytesAsync(artifact)), unavailable.GetProperty("rejectionSha256").GetString());
                Assert.DoesNotContain("FinancialReconciled", unavailable.ToString(), StringComparison.Ordinal);
            }
            Assert.False(running.IsCompleted); await app.StopAsync();
        }
        finally { shutdown.Cancel(); await running.WaitAsync(TimeSpan.FromSeconds(10)); }
        Assert.Equal(originalEvidence, await File.ReadAllBytesAsync(completion.EvidencePath));
        if (invalidBytes is null) Assert.False(File.Exists(invocation.CompletionReceiptPath));
        else Assert.Equal(invalidBytes, await File.ReadAllBytesAsync(invocation.CompletionReceiptPath));
        var rejectionFiles = Directory.GetFiles(Path.Combine(f.Root, "control", "effects"), "*.completion-rejection.json", SearchOption.AllDirectories);
        Assert.Single(rejectionFiles);
        using var rejection = JsonDocument.Parse(await File.ReadAllBytesAsync(rejectionFiles[0]));
        Assert.Equal(current.EvidenceSha256, rejection.RootElement.GetProperty("QuiescenceEvidenceSha256").GetString());
        Assert.DoesNotContain("FinancialReconciled", rejection.RootElement.ToString(), StringComparison.Ordinal);
        Assert.Empty(f.Resources.ReceivedCalls());
    }

    [PythonTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Preparation_only_stop_is_distinct_from_crash_between_replay_intent_and_send(bool replayIntent)
    {
        using var f = new Fixture(ArchiveWorker); await f.InitializeAsync();
        await f.Effects.PrepareAsync(f.Effect, default);
        var invocation = await f.Effects.ReadInvocationAsync(f.Effect.Run, default);
        if (replayIntent)
            await BacktestingReplayAdmissionEvidence.RecordAsync(invocation,
                BacktestingRunEffect.Create(invocation.Run, BacktestingRunStage.Replaying.ToString()).OperationId, default);
        var stop = f.Effect.Run with { Stage = BacktestingRunStage.Stopping, Revision = 4 };
        var effect = BacktestingRunEffect.Create(stop, "Stopping");
        if (replayIntent)
        {
            var failure = await Assert.ThrowsAsync<BacktestingCompletionRejection>(() => f.Effects.QuiesceAsync(effect, default));
            Assert.Equal("BACKTEST.WORKER.ADMITTED_REPLAY_COMPLETION_MISSING", failure.Message);
            failure.Quiescence.Require(effect);
        }
        else (await f.Effects.QuiesceAsync(effect, default)).Require(effect);
        Assert.False(File.Exists(Path.Combine(invocation.MutableDirectory, "replay-seen.json")));
        Assert.False(File.Exists(invocation.CompletionReceiptPath));
        var owner = await BacktestingControlEvidence.ReadAsync<BacktestingWorkerOwnership>(BacktestingOwnedWorkerProcess.OwnershipPath(invocation), default);
        Assert.True(StackProcessInspector.IsOriginalProcessAbsent(new StackProcessInspector().Inspect(owner.Worker)));
    }
}
