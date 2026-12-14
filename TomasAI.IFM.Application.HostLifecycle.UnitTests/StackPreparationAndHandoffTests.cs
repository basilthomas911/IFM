using System.Diagnostics;
using System.Text.Json;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;

namespace TomasAI.IFM.Application.HostLifecycle.UnitTests;

public sealed class StackPreparationAndHandoffTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "IFM-StackOwnershipTests", Guid.NewGuid().ToString("N"));
    public StackPreparationAndHandoffTests() => Directory.CreateDirectory(root);

    [Fact]
    public void PreparationBlocksOtherModesAndDirectOwnersUntilTheLeaseIsAcquired()
    {
        using var preparation = StackPreparationLease.Acquire(root, StackMode.Development, root);
        Assert.Throws<InvalidOperationException>(() => StackPreparationLease.Acquire(root, StackMode.Backtesting, root));
        Assert.Throws<InvalidOperationException>(() => StackSessionLease.Acquire(root, StackMode.Backtesting, root));
        using var owner = StackSessionLease.Acquire(root, StackMode.Development, root, preparation: preparation);
        Assert.Throws<InvalidOperationException>(() => StackSessionLease.Acquire(root, StackMode.Backtesting, root, preparation: preparation));
        preparation.Dispose();
        Assert.Throws<InvalidOperationException>(() => StackSessionLease.Acquire(root, StackMode.Backtesting, root));
    }

    [Fact]
    public void ReleasedPreparationCannotAuthorizeAnotherLaunch()
    {
        var preparation = StackPreparationLease.Acquire(root, StackMode.Development, root); preparation.Dispose();
        Assert.Throws<ObjectDisposedException>(() => StackSessionLease.Acquire(root, StackMode.Development, root, preparation: preparation));
        using var valid = StackSessionLease.Acquire(root, StackMode.Backtesting, root);
    }

    [Fact]
    public async Task PartialHandoffConfigurationNeverFallsBackToDirectLaunch()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => StackSessionLease.AcquireForLaunchAsync(root, StackMode.Development,
            root, [], name => name == StackSessionLease.HandoffPipeVariable ? "IFM.partial" : null, CancellationToken.None));
        Assert.False(File.Exists(StackSessionLease.ReceiptPath(root, root)));
    }

    [Fact]
    public async Task OrdinaryManagerLaunchStillAcquiresThePhysicalGate()
    {
        using var owner = await StackSessionLease.AcquireForLaunchAsync(root, StackMode.Development, root, [], _ => null, CancellationToken.None);
        Assert.Throws<InvalidOperationException>(() => StackSessionLease.Acquire(root, StackMode.Backtesting, root));
        owner.AssertOwned();
    }

    [Theory]
    [InlineData(StackMode.Development)]
    [InlineData(StackMode.Backtesting)]
    public async Task RealProcessHandoffNeverReleasesEitherOwnershipFile(StackMode mode)
    {
        using var preparation = StackPreparationLease.Acquire(root, mode, root);
        using var owner = StackSessionLease.Acquire(root, mode, root, preparation: preparation);
        var pipe = "IFM.StackHandoff." + Guid.NewGuid().ToString("N");
        var nonce = Guid.NewGuid();
        using var child = StartChild(pipe, nonce, mode);
        try
        {
            await owner.ExportToProcessAsync(child, pipe, nonce, CancellationToken.None);
            preparation.Dispose();
            Assert.Throws<ObjectDisposedException>(() => owner.AssertOwned());
            Assert.Equal("STACK_LEASE_READY", await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)));
            var receipt = ReadReceipt();
            Assert.Equal(child.Id, receipt.Owner.ProcessId);
            Assert.Equal(owner.Token, receipt.Token);
            Assert.False(receipt.Released);
            Assert.Throws<InvalidOperationException>(() => StackSessionLease.Acquire(root,
                mode == StackMode.Development ? StackMode.Backtesting : StackMode.Development, root));
            await child.StandardInput.WriteLineAsync("stop");
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(0, child.ExitCode);
            Assert.True(ReadReceipt().Released);
            using var replacement = StackSessionLease.Acquire(root, StackMode.Backtesting, root);
        }
        finally { await StopOwnedChild(child); }
    }

    [Fact]
    public async Task WrongNonceCannotTransferOwnershipOrActivateChild()
    {
        using var owner = StackSessionLease.Acquire(root, StackMode.Development, root);
        var pipe = "IFM.StackHandoff." + Guid.NewGuid().ToString("N");
        using var child = StartChild(pipe, Guid.NewGuid(), StackMode.Development);
        try
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => owner.ExportToProcessAsync(child, pipe, Guid.NewGuid(), CancellationToken.None));
            Assert.Contains("NONCE_MISMATCH", error.Message);
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.NotEqual(0, child.ExitCode);
            Assert.DoesNotContain("STACK_LEASE_READY", await child.StandardOutput.ReadToEndAsync());
            Assert.Equal(Environment.ProcessId, ReadReceipt().Owner.ProcessId);
        }
        finally { await StopOwnedChild(child); }
    }

    [Fact]
    public async Task APreparedDebuggerLaunchCanReceiveTheReservationAfterThePreparationTaskReturns()
    {
        using var preparation = StackPreparationLease.Acquire(root, StackMode.Development, root);
        using var owner = StackSessionLease.Acquire(root, StackMode.Development, root, preparation: preparation);
        var pipe = "IFM.StackHandoff." + Guid.NewGuid().ToString("N"); var nonce = Guid.NewGuid();
        var host = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe");
        var exchange = owner.ExportToAwaitingLaunchAsync(host, pipe, nonce, CancellationToken.None);
        using var child = StartChild(pipe, nonce, StackMode.Development);
        try
        {
            await exchange;
            preparation.Dispose();
            Assert.Equal("STACK_LEASE_READY", await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal(child.Id, ReadReceipt().Owner.ProcessId);
            Assert.Throws<InvalidOperationException>(() => StackSessionLease.Acquire(root, StackMode.Backtesting, root));
            await child.StandardInput.WriteLineAsync("stop");
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(0, child.ExitCode);
        }
        finally { await StopOwnedChild(child); }
    }

    [Fact]
    public async Task APreparedReservationRefusesAnotherExecutableEvenWithTheCorrectNonce()
    {
        using var owner = StackSessionLease.Acquire(root, StackMode.Development, root);
        var pipe = "IFM.StackHandoff." + Guid.NewGuid().ToString("N"); var nonce = Guid.NewGuid();
        var exchange = owner.ExportToAwaitingLaunchAsync(Environment.ProcessPath!, pipe, nonce, CancellationToken.None);
        using var child = StartChild(pipe, nonce, StackMode.Development);
        try
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => exchange);
            Assert.Contains("NOT_PREPARED_EXECUTABLE", error.Message);
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.DoesNotContain("STACK_LEASE_READY", await child.StandardOutput.ReadToEndAsync());
            Assert.Equal(Environment.ProcessId, ReadReceipt().Owner.ProcessId);
        }
        finally { await StopOwnedChild(child); }
    }

    [Theory]
    [InlineData(StackMode.Development)]
    [InlineData(StackMode.Backtesting)]
    public async Task PreparedExecutableThroughDirectoryJunctionMatchesTheExactKernelImage(StackMode mode)
    {
        var host = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe");
        var alias = Path.Combine(root, "prepared-image-alias");
        var junction = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[] { "/c", "mklink", "/J", alias, Path.GetDirectoryName(host)! }) junction.ArgumentList.Add(argument);
        using (var create = Process.Start(junction)!)
        {
            await create.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(create.ExitCode == 0, await create.StandardError.ReadToEndAsync());
        }
        try
        {
            using var owner = StackSessionLease.Acquire(root, mode, root);
            var pipe = "IFM.JunctionHandoff." + Guid.NewGuid().ToString("N"); var nonce = Guid.NewGuid();
            var preparedHost = Path.Combine(alias, "dotnet.exe");
            var exchange = owner.ExportToAwaitingLaunchAsync(preparedHost, pipe, nonce, CancellationToken.None);
            using var child = StartChild(pipe, nonce, mode, preparedHost);
            try
            {
                await exchange.WaitAsync(TimeSpan.FromSeconds(15));
                Assert.Equal("STACK_LEASE_READY", await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)));
                Assert.Equal(child.Id, ReadReceipt().Owner.ProcessId);
                Assert.Throws<InvalidOperationException>(() => StackSessionLease.Acquire(root, mode == StackMode.Development ? StackMode.Backtesting : StackMode.Development, root));
                await child.StandardInput.WriteLineAsync("stop");
                await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
                Assert.Equal(0, child.ExitCode);
            }
            finally { await StopOwnedChild(child); }
        }
        finally
        {
            if (!Path.GetFullPath(alias).StartsWith(Path.GetFullPath(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || new DirectoryInfo(alias).LinkTarget is null) throw new InvalidOperationException("Unexpected junction cleanup target.");
            Directory.Delete(alias); // Remove the junction itself, never recurse into the installed SDK.
        }
    }

    Process StartChild(string pipe, Guid nonce, StackMode mode, string? host = null)
    {
        var start = new ProcessStartInfo(host ?? "dotnet") { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(typeof(TomasAI.IFM.Application.ServerManager.TestProcess.TestProcessMarker).Assembly.Location);
        foreach (var value in new[] { "--stack-lease-root", root, "--stack-lease-mode", mode.ToString(),
            "--stack-handoff-pipe", pipe, "--stack-handoff-nonce", nonce.ToString(), "--stack-handoff-parent", Environment.ProcessId.ToString(), "--stack-handoff-wait", "true" })
            start.ArgumentList.Add(value);
        return Process.Start(start)!;
    }
    StackOwnerReceipt ReadReceipt()
    {
        using var stream = new FileStream(StackSessionLease.ReceiptPath(root, root), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return JsonSerializer.Deserialize<StackOwnerReceipt>(stream)!;
    }
    static async Task StopOwnedChild(Process child)
    {
        if (!child.HasExited) child.Kill(entireProcessTree: true);
        await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
    }
    public void Dispose()
    {
        var allowed = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "IFM-StackOwnershipTests")) + Path.DirectorySeparatorChar;
        if (!Path.GetFullPath(root).StartsWith(allowed, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Test cleanup escaped its temporary root.");
        Directory.Delete(root, recursive: true);
    }
}
