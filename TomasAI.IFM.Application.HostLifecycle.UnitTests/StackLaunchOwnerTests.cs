using System.Diagnostics;
using System.Text.Json;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;

namespace TomasAI.IFM.Application.HostLifecycle.UnitTests;

public sealed class StackLaunchOwnerTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "IFM-StackOwnershipTests", Guid.NewGuid().ToString("N"));
    public StackLaunchOwnerTests() => Directory.CreateDirectory(root);

    [Theory]
    [InlineData(StackMode.Backtesting)]
    [InlineData(StackMode.Development)]
    public async Task Committed_real_transfer_exposes_exact_authenticated_exporter(StackMode mode)
    {
        using var current = Process.GetCurrentProcess(); var expected = StackProcessIdentity.Capture(current);
        using var owner = StackSessionLease.Acquire(root, mode, root);
        Assert.Null(owner.LaunchOwner);
        var pipe = "IFM.LaunchOwner." + Guid.NewGuid().ToString("N"); var nonce = Guid.NewGuid();
        using var child = Child(pipe, nonce, mode, Environment.ProcessId);
        try
        {
            await owner.ExportToProcessAsync(child, pipe, nonce, default);
            var proof = await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.StartsWith("STACK_LAUNCH_OWNER:", proof);
            Assert.Equal(expected, JsonSerializer.Deserialize<StackProcessIdentity>(proof!["STACK_LAUNCH_OWNER:".Length..]));
            Assert.Equal("STACK_LEASE_READY", await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)));
            await child.StandardInput.WriteLineAsync("stop");
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(0, child.ExitCode);
        }
        finally { await Join(child); }
    }

    [Fact]
    public async Task Direct_and_legacy_launches_do_not_invent_an_authenticated_exporter()
    {
        using var lease = await StackSessionLease.AcquireForLaunchAsync(root, StackMode.Backtesting, root, [], _ => null, default);
        Assert.Null(lease.LaunchOwner); lease.AssertOwned();
        var property = typeof(StackSessionLease).GetProperty(nameof(StackSessionLease.LaunchOwner))!;
        Assert.False(property.SetMethod!.IsPublic);
    }

    [Fact]
    public async Task Forged_nonce_produces_neither_ready_nor_owner_proof()
    {
        using var owner = StackSessionLease.Acquire(root, StackMode.Backtesting, root);
        var pipe = "IFM.LaunchOwner." + Guid.NewGuid().ToString("N");
        using var child = Child(pipe, Guid.NewGuid(), StackMode.Backtesting, Environment.ProcessId);
        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => owner.ExportToProcessAsync(child, pipe, Guid.NewGuid(), default));
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            var output = await child.StandardOutput.ReadToEndAsync();
            Assert.DoesNotContain("STACK_LAUNCH_OWNER:", output); Assert.DoesNotContain("STACK_LEASE_READY", output);
            Assert.Null(owner.LaunchOwner);
        }
        finally { await Join(child); }
    }

    [Fact]
    public async Task Foreign_expected_parent_cannot_receive_a_real_exporters_proof()
    {
        var pipe = "IFM.LaunchOwner." + Guid.NewGuid().ToString("N"); var nonce = Guid.NewGuid();
        await using var server = new System.IO.Pipes.NamedPipeServerStream(pipe, System.IO.Pipes.PipeDirection.InOut, 1,
            System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.Asynchronous);
        using var child = Child(pipe, nonce, StackMode.Backtesting, Environment.ProcessId == int.MaxValue ? 1 : Environment.ProcessId + 1);
        try
        {
            await server.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(5));
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.NotEqual(0, child.ExitCode);
            Assert.DoesNotContain("STACK_LAUNCH_OWNER:", await child.StandardOutput.ReadToEndAsync());
        }
        finally { await Join(child); }
    }

    [Theory]
    [InlineData("reused")] [InlineData("foreign-path")] [InlineData("version")] [InlineData("token")]
    public async Task Forged_or_stale_descriptor_never_exposes_launch_owner(string corruption)
    {
        var pipe = "IFM.LaunchOwner." + Guid.NewGuid().ToString("N"); var nonce = Guid.NewGuid();
        await using var server = new System.IO.Pipes.NamedPipeServerStream(pipe, System.IO.Pipes.PipeDirection.InOut, 1,
            System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.Asynchronous);
        using var current = Process.GetCurrentProcess(); var parent = StackProcessIdentity.Capture(current);
        if (corruption == "reused") parent = parent with { StartedUtcTicks = parent.StartedUtcTicks - 1 };
        if (corruption == "foreign-path") parent = parent with { ExecutablePath = Path.Combine(root, "foreign.exe") };
        using var child = Child(pipe, nonce, StackMode.Backtesting, Environment.ProcessId);
        try
        {
            await server.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(5));
            var prefix = new byte[4]; await server.ReadExactlyAsync(prefix).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            var length = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(prefix);
            Assert.InRange(length, 1, 65536); var hello = new byte[length];
            await server.ReadExactlyAsync(hello).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new { Version = corruption == "version" ? 0 : 1,
                Nonce = nonce, Token = corruption == "token" ? Guid.Empty : Guid.NewGuid(), Parent = parent, WorkspaceHandle = 1L, ResourceHandle = 2L });
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(prefix, bytes.Length);
            await server.WriteAsync(prefix); await server.WriteAsync(bytes); await server.FlushAsync();
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.NotEqual(0, child.ExitCode); var output = await child.StandardOutput.ReadToEndAsync();
            Assert.DoesNotContain("STACK_LAUNCH_OWNER:", output); Assert.DoesNotContain("STACK_LEASE_READY", output);
        }
        finally { await Join(child); }
    }

    Process Child(string pipe, Guid nonce, StackMode mode, int parent)
    {
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(typeof(TomasAI.IFM.Application.ServerManager.TestProcess.TestProcessMarker).Assembly.Location);
        foreach (var value in new[] { "--stack-lease-root", root, "--stack-lease-mode", mode.ToString(), "--stack-handoff-pipe", pipe,
            "--stack-handoff-nonce", nonce.ToString(), "--stack-handoff-parent", parent.ToString(), "--stack-handoff-wait", "true", "--stack-launch-owner-proof", "true" })
            start.ArgumentList.Add(value);
        return Process.Start(start)!;
    }
    static async Task Join(Process child)
    {
        if (!child.HasExited) child.Kill(entireProcessTree: true);
        await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
    }
    public void Dispose()
    {
        var allowed = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "IFM-StackOwnershipTests")) + Path.DirectorySeparatorChar;
        if (!Path.GetFullPath(root).StartsWith(allowed, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Test cleanup escaped its root.");
        Directory.Delete(root, recursive: true);
    }
}
