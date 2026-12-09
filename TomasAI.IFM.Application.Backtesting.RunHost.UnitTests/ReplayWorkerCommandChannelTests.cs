using System.Diagnostics;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.RunHost;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;
using TomasAI.IFM.Domain.SystemAdmin.Shared.Backtesting.Run.Contracts;
using TomasAI.IFM.Tools.BacktestingControlPipeProbe;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class ReplayWorkerCommandChannelTests
{
    sealed class WindowsPipeFactAttribute : FactAttribute
    { public WindowsPipeFactAttribute() { if (!OperatingSystem.IsWindows()) Skip = "Windows redirected anonymous-pipe cancellation contract."; } }

    [WindowsPipeFact]
    public async Task RealChildStartupReturnsBeforeAnyStdinThenStopOrEofJoinsTheReader()
    {
        foreach (var mode in new[] { "stop", "eof", "replay-stop" }) await CheckActualPipeAsync(mode);
    }
    [WindowsPipeFact]
    public Task RealChildCanCancelAndJoinAnIdlePhysicalReadWhileItsParentKeepsStdinOpen() => CheckActualPipeAsync("cancel");

    static async Task CheckActualPipeAsync(string mode)
    {
        var path = Path.Combine(Path.GetTempPath(), "ifm-control-pipe-" + Guid.NewGuid().ToString("N") + ".json");
        var invocation = Invocation(); await File.WriteAllBytesAsync(path, JsonSerializer.SerializeToUtf8Bytes(invocation));
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add("exec"); start.ArgumentList.Add("--runtimeconfig");
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "TomasAI.IFM.Application.Backtesting.RunHost.UnitTests.runtimeconfig.json"));
        start.ArgumentList.Add(typeof(ControlPipeProbeMarker).Assembly.Location); start.ArgumentList.Add(path); start.ArgumentList.Add(mode == "cancel" ? "cancel" : "commands");
        BacktestingChildEnvironment.Sanitize(start);
        using var job = new BacktestingChildProcessJob(); using var child = Process.Start(start)!; job.Assign(child);
        var errors = child.StandardError.ReadToEndAsync();
        try
        {
            // This would deadlock when the product used Console.In: no command
            // can be sent until startup yields to the controller.
            Assert.Equal("CONTROL_PIPE_READER_STARTED", await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)));
            if (mode == "eof") child.StandardInput.Close();
            else if (mode != "cancel")
            {
                if (mode == "replay-stop") await child.StandardInput.WriteLineAsync(JsonSerializer.Serialize(Command(invocation, "Replay")));
                await child.StandardInput.WriteLineAsync(JsonSerializer.Serialize(Command(invocation, "Stop")));
            }
            // In cancel mode stdin deliberately stays open through physical exit.
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
            var output = await child.StandardOutput.ReadToEndAsync();
            Assert.Equal(0, child.ExitCode); Assert.Contains("CONTROL_PIPE_JOINED", output); Assert.Contains("ADMISSION_STOPPED=True", output);
            Assert.Contains("STARTUP_CANCELLED=" + (mode == "replay-stop" ? "False" : "True"), output);
            Assert.Empty(await errors);
        }
        finally
        {
            if (!child.HasExited) child.Kill(true);
            await child.WaitForExitAsync(); await job.TerminateAndJoinAsync(TimeSpan.FromSeconds(5)); File.Delete(path);
        }
    }
    static BacktestingWorkerInvocation Invocation()
    {
        var root = Path.GetTempPath();
        var input = new BacktestingStartInput(Guid.NewGuid(), new(2026, 11, 4), new(2026, 11, 4), 50_000, new('a', 64), new('b', 64));
        var run = new BacktestingRun { Id = new(Guid.NewGuid()), Generation = 1, Revision = 3, OperationId = input.OperationId,
            Stage = BacktestingRunStage.Reset, RequestSha256 = BacktestingInputFingerprint.Compute(input), TargetRegistrySha256 = new('c', 64), InfrastructureInstance = new('d', 32) };
        using var process = Process.GetCurrentProcess();
        return new(1, run, input, Path.Combine(root, "frozen.json"), Path.Combine(root, "source.json"), Path.Combine(root, "preset.json"),
            Path.Combine(root, "target.json"), Path.Combine(root, "generation.json"), Path.Combine(root, "mutable"), Path.Combine(root, "ready.json"),
            Path.Combine(root, "completed.json"), Guid.NewGuid(), StackProcessIdentity.Capture(process), Path.Combine(root, "owner.json"));
    }
    static BacktestingWorkerCommand Command(BacktestingWorkerInvocation i, string kind) => new(1, i.Run.Id.Value, i.Run.Generation,
        kind == "Replay" ? BacktestingRunEffect.Create(i.Run, "Replaying").OperationId : Guid.NewGuid(), kind);
    static string Lines(params BacktestingWorkerCommand[] commands) => string.Concat(commands.Select(c => JsonSerializer.Serialize(c) + "\n"));

    [Fact]
    public async Task ReplayRequiresActualReadyAndCannotDisableStartupCancellationPrematurely()
    {
        var i = Invocation(); using var channel = new ReplayWorkerCommandChannel(i);
        await Assert.ThrowsAsync<InvalidDataException>(() => channel.RunAsync(new StringReader(Lines(Command(i, "Replay")))));
        Assert.False(channel.IsReplayRequested); Assert.True(channel.StartupCancellation.IsCancellationRequested);
        Assert.True(channel.StopAdmission.IsCancellationRequested);
    }
    [Fact]
    public async Task DuplicateReplayUsesOneOperationAndStopCancelsAdmissionWithoutCancellingAdmittedWork()
    {
        var i = Invocation(); using var channel = new ReplayWorkerCommandChannel(i); channel.MarkReady();
        Assert.Throws<InvalidOperationException>(() => channel.MarkReady());
        var command = Command(i, "Replay");
        await channel.RunAsync(new StringReader(Lines(command, command, Command(i, "Stop"))));
        Assert.Equal(command.OperationId, await channel.WaitForReplayAsync());
        Assert.True(channel.IsReplayRequested); Assert.True(channel.StopAdmission.IsCancellationRequested);
        Assert.False(channel.StartupCancellation.IsCancellationRequested);
    }
    [Fact]
    public async Task StopOrEofBeforeReplayCancelsActualStartupAndPreventsReadinessPublication()
    {
        var i = Invocation();
        foreach (var text in new[] { "", Lines(Command(i, "Stop")) })
        {
            using var channel = new ReplayWorkerCommandChannel(i);
            await channel.RunAsync(new StringReader(text));
            Assert.True(channel.StartupCancellation.IsCancellationRequested); Assert.True(channel.StopAdmission.IsCancellationRequested);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => channel.WaitForReplayAsync());
            Assert.Throws<InvalidOperationException>(() => channel.MarkReady());
        }
    }
    [Theory]
    [InlineData("run")][InlineData("generation")][InlineData("operation")][InlineData("kind")][InlineData("version")]
    public async Task ForeignOrUnknownCommandsFenceAdmission(string mutation)
    {
        var i = Invocation(); using var channel = new ReplayWorkerCommandChannel(i); channel.MarkReady();
        var original = Command(i, "Replay");
        var altered = mutation switch { "run" => original with { RunId = Guid.NewGuid() }, "generation" => original with { Generation = 2 },
            "operation" => original with { OperationId = Guid.NewGuid() }, "kind" => original with { Kind = "Reset" }, _ => original with { Version = 2 } };
        await Assert.ThrowsAsync<InvalidDataException>(() => channel.RunAsync(new StringReader(Lines(altered))));
        Assert.False(channel.IsReplayRequested); Assert.True(channel.StopAdmission.IsCancellationRequested);
    }
    [Theory]
    [InlineData("oversized")][InlineData("truncated")][InlineData("unknown-field")]
    public async Task ControlInputIsBoundedAndMalformedInputCannotBecomeReplay(string shape)
    {
        var i = Invocation(); using var channel = new ReplayWorkerCommandChannel(i); channel.MarkReady();
        var json = JsonSerializer.Serialize(Command(i, "Replay"));
        var text = shape switch { "oversized" => new string('x', 4097) + "\n", "truncated" => json,
            _ => json[..^1] + ",\"ArbitraryCommand\":true}\n" };
        if (shape == "unknown-field") await Assert.ThrowsAsync<JsonException>(() => channel.RunAsync(new StringReader(text)));
        else await Assert.ThrowsAsync<InvalidDataException>(() => channel.RunAsync(new StringReader(text)));
        Assert.False(channel.IsReplayRequested); Assert.True(channel.StartupCancellation.IsCancellationRequested);
    }
    [Fact]
    public async Task GuardRejectsAnInvocationOutsideTheClosedControlRootBeforeAnyStoreCanOpen()
    {
        var path = Path.Combine(Path.GetTempPath(), "ifm-worker-guard-unit-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            await File.WriteAllBytesAsync(path, JsonSerializer.SerializeToUtf8Bytes(Invocation()));
            await Assert.ThrowsAsync<InvalidDataException>(() => ReplayWorkerInvocationGuard.ValidateAsync(path));
        }
        finally { File.Delete(path); }
    }
}
