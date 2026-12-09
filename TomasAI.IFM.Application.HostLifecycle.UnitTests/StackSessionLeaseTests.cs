using System.Text.Json;
using System.Diagnostics;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;

namespace TomasAI.IFM.Application.HostLifecycle.UnitTests;

public sealed class StackSessionLeaseTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "IFM-StackOwnershipTests", Guid.NewGuid().ToString("N"));
    public StackSessionLeaseTests() => Directory.CreateDirectory(root);

    [Theory]
    [InlineData(StackMode.Development, StackMode.Backtesting)]
    [InlineData(StackMode.Backtesting, StackMode.Development)]
    [InlineData(StackMode.Development, StackMode.Development)]
    public void One_atomic_owner_refuses_both_conflicting_modes(StackMode first, StackMode second)
    {
        using var owner = StackSessionLease.Acquire(root, first, root);
        var before = ReadOwnedReceipt();
        Assert.Throws<InvalidOperationException>(() => StackSessionLease.Acquire(root, second, root));
        Assert.Equal(before, ReadOwnedReceipt());
    }

    [Fact]
    public void Verified_release_allows_a_new_mode_with_a_new_token()
    {
        Guid token;
        using (var first = StackSessionLease.Acquire(root, StackMode.Development, root)) token = first.Token;
        using var second = StackSessionLease.Acquire(root, StackMode.Backtesting, root);
        Assert.NotEqual(token, second.Token);
    }

    [Fact]
    public void Another_worktree_cannot_own_the_same_endpoints_until_the_first_owner_releases()
    {
        var secondWorkspace = Path.Combine(root, "another-worktree");
        Directory.CreateDirectory(secondWorkspace);
        using (var first = StackSessionLease.Acquire(root, StackMode.Development, root))
        {
            var error = Assert.Throws<InvalidOperationException>(() => StackSessionLease.Acquire(secondWorkspace, StackMode.Backtesting, root));
            Assert.Contains("RESOURCE_OWNERSHIP_CONFLICT", error.Message);
        }
        using var replacement = StackSessionLease.Acquire(secondWorkspace, StackMode.Backtesting, root);
        Assert.Equal(StackMode.Backtesting, replacement.Mode);
    }

    [Fact]
    public void Surviving_child_evidence_also_fences_other_worktrees()
    {
        var secondWorkspace = Path.Combine(root, "another-worktree"); Directory.CreateDirectory(secondWorkspace);
        var inspector = new Inspector { Child = ProcessIdentityStatus.Live };
        using (var owner = StackSessionLease.Acquire(root, StackMode.Development, root, inspector: inspector))
            owner.TrackChild(new(2, 3, Path.Combine(root, "owned-child.exe")));
        var error = Assert.Throws<InvalidOperationException>(() => StackSessionLease.Acquire(secondWorkspace, StackMode.Backtesting, root, inspector: inspector));
        Assert.Contains("CHILDREN_NOT_PROVEN_STOPPED", error.Message);
    }

    [Theory]
    [InlineData(ProcessIdentityStatus.Live)]
    [InlineData(ProcessIdentityStatus.Unverified)]
    public void Surviving_or_ambiguous_children_prevent_abandoned_owner_takeover(ProcessIdentityStatus status)
    {
        var inspector = new Inspector { Child = status };
        WritePrevious(children: [new(2, 3, "child")]);
        Assert.Throws<InvalidOperationException>(() => StackSessionLease.Acquire(root, StackMode.Backtesting, root, inspector: inspector));
    }

    [Fact]
    public void Proven_dead_owner_and_children_can_be_reclaimed_without_killing_any_process()
    {
        WritePrevious(children: [new(2, 3, "child")]);
        using var lease = StackSessionLease.Acquire(root, StackMode.Backtesting, root, inspector: new Inspector());
        Assert.Equal(StackMode.Backtesting, lease.Mode);
    }

    [Theory]
    [InlineData(ProcessIdentityStatus.Missing)]
    [InlineData(ProcessIdentityStatus.Reused)]
    public void Original_owner_and_child_proven_absent_allow_safe_reacquisition(ProcessIdentityStatus status)
    {
        WritePrevious([new(2, 3, "child")]);
        using var lease = StackSessionLease.Acquire(root, StackMode.Backtesting, root, inspector: new Inspector { Child = status, Owner = status });
        Assert.Equal(StackMode.Backtesting, lease.Mode);
    }

    [Theory]
    [InlineData(ProcessIdentityStatus.Live)]
    [InlineData(ProcessIdentityStatus.Unverified)]
    public void Owner_with_live_or_unverified_identity_still_blocks_acquisition(ProcessIdentityStatus status)
    {
        WritePrevious([]); var before = File.ReadAllBytes(StackSessionLease.ReceiptPath(root, root));
        Assert.Throws<InvalidOperationException>(() => StackSessionLease.Acquire(root, StackMode.Backtesting, root, inspector: new Inspector { Owner = status }));
        Assert.Equal(before, File.ReadAllBytes(StackSessionLease.ReceiptPath(root, root)));
    }

    [Theory]
    [InlineData(ProcessIdentityStatus.Missing, true)]
    [InlineData(ProcessIdentityStatus.Reused, true)]
    [InlineData(ProcessIdentityStatus.Live, false)]
    [InlineData(ProcessIdentityStatus.Unverified, false)]
    public void Legacy_admission_uses_original_identity_absence_not_pid_existence(ProcessIdentityStatus status, bool admitted)
    {
        var legacy = new StackProcessIdentity(2, 3, Path.Combine(root, "legacy.exe"));
        var inspector = new Inspector { Child = status };
        if (admitted) { using var lease = StackSessionLease.Acquire(root, StackMode.Backtesting, root, [legacy], inspector); }
        else Assert.Throws<InvalidOperationException>(() => StackSessionLease.Acquire(root, StackMode.Backtesting, root, [legacy], inspector));
    }

    [Fact]
    public void Inspector_proves_reuse_by_creation_time_but_path_only_mismatch_is_unverified()
    {
        using var current = Process.GetCurrentProcess(); var exact = StackProcessIdentity.Capture(current); var inspector = new StackProcessInspector();
        Assert.Equal(ProcessIdentityStatus.Live, inspector.Inspect(exact));
        Assert.Equal(ProcessIdentityStatus.Reused, inspector.Inspect(exact with { StartedUtcTicks = exact.StartedUtcTicks - 1, ExecutablePath = Path.Combine(root, "different.exe") }));
        Assert.Equal(ProcessIdentityStatus.Unverified, inspector.Inspect(exact with { ExecutablePath = Path.Combine(root, "different.exe") }));
        Assert.False(current.HasExited); // Inspection/recovery never kills the unrelated current PID.
    }

    [Fact]
    public void Actual_live_pid_with_different_recorded_creation_can_be_reclaimed_without_touching_that_process()
    {
        using var current = Process.GetCurrentProcess(); var exact = StackProcessIdentity.Capture(current);
        var previousIdentity = exact with { StartedUtcTicks = exact.StartedUtcTicks - 1 };
        var receiptPath = StackSessionLease.ReceiptPath(root, root); Directory.CreateDirectory(Path.GetDirectoryName(receiptPath)!);
        File.WriteAllText(receiptPath, JsonSerializer.Serialize(new StackOwnerReceipt(1, OperatingSystem.IsWindows() ? root.ToUpperInvariant() : root,
            StackMode.Development, Guid.NewGuid(), previousIdentity, [previousIdentity], false)));
        using var lease = StackSessionLease.Acquire(root, StackMode.Backtesting, root);
        Assert.False(current.HasExited); Assert.Equal(ProcessIdentityStatus.Live, new StackProcessInspector().Inspect(exact));
    }

    [Fact]
    public void Actual_same_creation_with_only_path_mismatch_cannot_be_reclaimed()
    {
        using var current = Process.GetCurrentProcess(); var exact = StackProcessIdentity.Capture(current);
        var uncertain = exact with { ExecutablePath = Path.Combine(root, "different.exe") };
        var receiptPath = StackSessionLease.ReceiptPath(root, root); Directory.CreateDirectory(Path.GetDirectoryName(receiptPath)!);
        File.WriteAllText(receiptPath, JsonSerializer.Serialize(new StackOwnerReceipt(1, OperatingSystem.IsWindows() ? root.ToUpperInvariant() : root,
            StackMode.Development, Guid.NewGuid(), uncertain, [], false)));
        var before = File.ReadAllBytes(receiptPath);
        Assert.Throws<InvalidOperationException>(() => StackSessionLease.Acquire(root, StackMode.Backtesting, root));
        Assert.Equal(before, File.ReadAllBytes(receiptPath)); Assert.False(current.HasExited);
    }

    [Fact]
    public void Live_legacy_development_process_blocks_the_first_new_backtesting_owner()
    {
        var inspector = new Inspector { Child = ProcessIdentityStatus.Live };
        Assert.Throws<InvalidOperationException>(() => StackSessionLease.Acquire(root, StackMode.Backtesting, root,
            [new(2, 3, "child")], inspector));
    }

    [Fact]
    public void Corrupt_receipt_fails_closed_without_replacing_evidence()
    {
        var path = StackSessionLease.ReceiptPath(root, root);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "invalid-json");
        Assert.Throws<JsonException>(() => StackSessionLease.Acquire(root, StackMode.Backtesting, root));
        Assert.Equal("invalid-json", File.ReadAllText(path));
    }

    [Fact]
    public void Disposing_with_a_live_child_retains_its_identity_and_blocks_replacement()
    {
        var inspector = new Inspector { Child = ProcessIdentityStatus.Live };
        var child = new StackProcessIdentity(2, 3, Path.Combine(root, "child.exe"));
        using (var owner = StackSessionLease.Acquire(root, StackMode.Development, root, inspector: inspector))
            owner.TrackChild(child);
        var retained = JsonSerializer.Deserialize<StackOwnerReceipt>(File.ReadAllText(StackSessionLease.ReceiptPath(root, root)))!;
        Assert.False(retained.Released);
        Assert.Equal(child, Assert.Single(retained.Children));
        Assert.Throws<InvalidOperationException>(() => StackSessionLease.Acquire(root, StackMode.Backtesting, root, inspector: inspector));
    }

    [Theory]
    [InlineData(StackMode.Development, StackMode.Backtesting)]
    [InlineData(StackMode.Backtesting, StackMode.Development)]
    public async Task Separate_processes_cannot_acquire_opposite_modes_and_dead_owner_is_recoverable(StackMode first, StackMode second)
    {
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        start.ArgumentList.Add(typeof(TomasAI.IFM.Application.ServerManager.TestProcess.TestProcessMarker).Assembly.Location);
        foreach (var argument in new[] { "--stack-lease-root", root, "--stack-lease-mode", first.ToString(), "--delay-ms", "30000" })
            start.ArgumentList.Add(argument);
        using var child = Process.Start(start)!;
        try
        {
            var line = await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal("STACK_LEASE_READY", line);
            Assert.Throws<InvalidOperationException>(() => StackSessionLease.Acquire(root, second, root));
        }
        finally
        {
            if (!child.HasExited) child.Kill(); // Only the exact isolated test process just created above.
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        }
        // Windows can signal process exit just before its last file handle closes.
        // Only that observed sharing-violation race is retried, with a physical bound.
        var release = Stopwatch.StartNew();
        StackSessionLease recovered;
        while (true)
        {
            try { recovered = StackSessionLease.Acquire(root, second, root); break; }
            catch (InvalidOperationException error) when (error.InnerException is IOException && child.HasExited && release.Elapsed < TimeSpan.FromSeconds(2))
            { await Task.Delay(10); }
        }
        using var recoveredLease = recovered;
        Assert.Equal(second, recovered.Mode);
    }

    void WritePrevious(StackProcessIdentity[] children)
    {
        var path = StackSessionLease.ReceiptPath(root, root);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var canonical = OperatingSystem.IsWindows() ? root.ToUpperInvariant() : root;
        var qualified = children.Select(child => child with { ExecutablePath = Path.Combine(root, child.ExecutablePath) }).ToArray();
        File.WriteAllText(path, JsonSerializer.Serialize(new StackOwnerReceipt(1, canonical, StackMode.Development,
            Guid.NewGuid(), new(1, 2, Path.Combine(root, "owner.exe")), qualified, false)));
    }
    byte[] ReadOwnedReceipt()
    {
        using var file = new FileStream(StackSessionLease.ReceiptPath(root, root), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var copy = new MemoryStream();
        file.CopyTo(copy);
        return copy.ToArray();
    }
    sealed class Inspector : IStackProcessInspector
    {
        public ProcessIdentityStatus Child { get; init; }
        public ProcessIdentityStatus Owner { get; init; }
        public ProcessIdentityStatus Inspect(StackProcessIdentity identity) => identity.ProcessId == 2 ? Child : Owner;
    }
    public void Dispose()
    {
        var allowed = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "IFM-StackOwnershipTests")) + Path.DirectorySeparatorChar;
        var resolved = Path.GetFullPath(root);
        if (!resolved.StartsWith(allowed, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Test cleanup escaped its temporary root.");
        Directory.Delete(resolved, recursive: true);
    }
}
