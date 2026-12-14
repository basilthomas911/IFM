using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TomasAI.IFM.Application.HostLifecycle.StackOwnership;

/// <summary>Physical stack selection; it never changes a business clock or broker route.</summary>
public enum StackMode { Development, Backtesting }
/// <summary>Reused means a readable, different creation timestamp proves that
/// the recorded process no longer occupies this PID. A path mismatch alone is
/// Unverified and never proves original-process absence.</summary>
public enum ProcessIdentityStatus { Missing, Live, Reused, Unverified }
public sealed record StackProcessIdentity(int ProcessId, long StartedUtcTicks, string ExecutablePath)
{
    public static StackProcessIdentity Capture(Process process) => new(process.Id, process.StartTime.ToUniversalTime().Ticks,
        Path.GetFullPath(ProcessImagePath.Read(process)));
}
public interface IStackProcessInspector
{
    ProcessIdentityStatus Inspect(StackProcessIdentity identity);
}
public sealed class StackProcessInspector : IStackProcessInspector
{
    public ProcessIdentityStatus Inspect(StackProcessIdentity identity)
    {
        try
        {
            using var process = Process.GetProcessById(identity.ProcessId);
            if (process.HasExited) return ProcessIdentityStatus.Missing;
            var started = process.StartTime.ToUniversalTime().Ticks;
            if (started != identity.StartedUtcTicks) return ProcessIdentityStatus.Reused;
            var path = Path.GetFullPath(ProcessImagePath.Read(process));
            return string.Equals(path, identity.ExecutablePath,
                    OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
                ? ProcessIdentityStatus.Live : ProcessIdentityStatus.Unverified;
        }
        catch (ArgumentException) { return ProcessIdentityStatus.Missing; }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
        { return ProcessIdentityStatus.Unverified; }
    }
    public static bool IsOriginalProcessAbsent(ProcessIdentityStatus status) => status is ProcessIdentityStatus.Missing or ProcessIdentityStatus.Reused;
}
public sealed record StackOwnerReceipt(int Version, string Workspace, StackMode Mode, Guid Token,
    StackProcessIdentity Owner, StackProcessIdentity[] Children, bool Released);

/// <summary>One atomic physical owner for both launch modes. Surviving children prevent abandoned-owner takeover.</summary>
public sealed partial class StackSessionLease : IDisposable
{
    readonly FileStream file;
    readonly FileStream resources;
    readonly IStackProcessInspector inspector;
    readonly object sync = new();
    readonly StackProcessIdentity originalOwner;
    StackOwnerReceipt receipt;
    bool disposed;
    bool transferring;
    StackSessionLease(FileStream file, FileStream resources, IStackProcessInspector inspector, StackOwnerReceipt receipt)
        => (this.file, this.resources, this.inspector, this.receipt, originalOwner) = (file, resources, inspector, receipt, receipt.Owner);
    /// <summary>Authenticated exporting process, available only after a validated committed handle transfer. Direct/legacy acquisition has no launch owner.</summary>
    public StackProcessIdentity? LaunchOwner { get; private set; }
    public Guid Token => receipt.Token;
    public StackMode Mode => receipt.Mode;
    public void AssertOwned()
    {
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (transferring) throw new InvalidOperationException("STACK.OWNERSHIP_TRANSFER_IN_PROGRESS");
        }
    }

    public static string ReceiptPath(string workspace, string stateDirectory)
    {
        var root = CanonicalWorkspace(workspace);
        var key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(root)));
        return Path.Combine(Path.GetFullPath(stateDirectory), key, "owner.json");
    }

    public static StackSessionLease Acquire(string workspace, StackMode mode, string stateDirectory,
        IEnumerable<StackProcessIdentity>? legacyProcesses = null, IStackProcessInspector? inspector = null,
        StackPreparationLease? preparation = null)
    {
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        using var automaticPreparation = preparation is null ? StackPreparationLease.Acquire(workspace, mode, stateDirectory) : null;
        using var preparationUse = (preparation ?? automaticPreparation)!.Enter(workspace, mode, stateDirectory);
        inspector ??= new StackProcessInspector();
        var root = CanonicalWorkspace(workspace);
        var path = ReceiptPath(root, stateDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // The default API/native endpoints are shared across worktrees. A
        // workspace-only lock cannot prevent two repositories owning those ports.
        var resourcePath = ResourceReceiptPath(stateDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(resourcePath)!);
        FileStream global;
        try { global = new(resourcePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read); }
        catch (IOException error) { throw new InvalidOperationException("STACK.RESOURCE_OWNERSHIP_CONFLICT: another workspace or launch mode owns the stack endpoints.", error); }
        FileStream stream;
        try { stream = new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read); }
        catch (IOException error) { global.Dispose(); throw new InvalidOperationException("STACK.OWNERSHIP_CONFLICT: another launch mode owns or is preparing this stack.", error); }
        catch { global.Dispose(); throw; }
        try
        {
            VerifyPrevious(global, requireWorkspace: false);
            VerifyPrevious(stream, requireWorkspace: true);
            if (legacyProcesses?.Any(process => !ValidIdentity(process) || !StackProcessInspector.IsOriginalProcessAbsent(inspector.Inspect(process))) == true)
                throw new InvalidOperationException("STACK.LEGACY_OWNER_OR_WORKERS_ACTIVE");
            using var current = Process.GetCurrentProcess();
            var receipt = new StackOwnerReceipt(1, root, mode, Guid.NewGuid(), StackProcessIdentity.Capture(current), [], false);
            var lease = new StackSessionLease(stream, global, inspector, receipt);
            lease.Save();
            return lease;

            void VerifyPrevious(FileStream previousFile, bool requireWorkspace)
            {
                if (previousFile.Length == 0) return;
                var previous = JsonSerializer.Deserialize<StackOwnerReceipt>(previousFile)
                    ?? throw new InvalidDataException("STACK.OWNER_RECEIPT_INVALID");
                if (previous.Version != 1 || string.IsNullOrWhiteSpace(previous.Workspace) || !Path.IsPathFullyQualified(previous.Workspace) ||
                    requireWorkspace && previous.Workspace != root || previous.Token == Guid.Empty
                    || previous.Owner is null || previous.Children is null || !Enum.IsDefined(previous.Mode)
                    || !ValidIdentity(previous.Owner) || previous.Children.Any(child => !ValidIdentity(child)))
                    throw new InvalidDataException("STACK.OWNER_RECEIPT_INVALID");
                if (!previous.Released && !StackProcessInspector.IsOriginalProcessAbsent(inspector.Inspect(previous.Owner)))
                    throw new InvalidOperationException("STACK.PREVIOUS_OWNER_NOT_PROVEN_ABSENT");
                if (previous.Children.Any(child => !StackProcessInspector.IsOriginalProcessAbsent(inspector.Inspect(child))))
                    throw new InvalidOperationException("STACK.PREVIOUS_CHILDREN_NOT_PROVEN_STOPPED");
            }
        }
        catch { stream.Dispose(); global.Dispose(); throw; }
    }

    public void TrackChild(StackProcessIdentity child)
    {
        ArgumentNullException.ThrowIfNull(child);
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (transferring) throw new InvalidOperationException("STACK.OWNERSHIP_TRANSFER_IN_PROGRESS");
            TrackVerifiedChild(child);
        }
    }

    void TrackVerifiedChild(StackProcessIdentity child)
    {
        if (!ValidIdentity(child) || inspector.Inspect(child) != ProcessIdentityStatus.Live)
            throw new InvalidOperationException("STACK.CHILD_IDENTITY_NOT_VERIFIED");
        if (receipt.Children.Any(value => value.ProcessId == child.ProcessId && value != child))
            throw new InvalidOperationException("STACK.CHILD_IDENTITY_CONFLICT");
        if (!receipt.Children.Contains(child)) receipt = receipt with { Children = [.. receipt.Children, child] };
        Save();
    }

    public void Dispose()
    {
        lock (sync)
        {
            if (disposed) return;
            disposed = true;
            try
            {
                // Never clear surviving child evidence, including when the owner exits unexpectedly.
                var activeTransferOwner = transferring && receipt.Owner != originalOwner && !StackProcessInspector.IsOriginalProcessAbsent(inspector.Inspect(receipt.Owner));
                receipt = receipt with { Released = !activeTransferOwner && receipt.Children.All(child => StackProcessInspector.IsOriginalProcessAbsent(inspector.Inspect(child))) };
                Save();
            }
            finally { file.Dispose(); resources.Dispose(); }
        }
    }

    void Save()
    {
        SaveReceipt(file);
        SaveReceipt(resources);
        void SaveReceipt(FileStream destination)
        {
            destination.Position = 0;
            JsonSerializer.Serialize(destination, receipt);
            destination.SetLength(destination.Position);
            destination.Flush(flushToDisk: true);
        }
    }
    static bool ValidIdentity(StackProcessIdentity identity) => identity is not null && identity.ProcessId > 0
        && identity.StartedUtcTicks > 0 && identity.StartedUtcTicks <= DateTime.MaxValue.Ticks
        && !string.IsNullOrWhiteSpace(identity.ExecutablePath) && Path.IsPathFullyQualified(identity.ExecutablePath);
    internal static string ResourceReceiptPath(string stateDirectory) =>
        Path.Combine(Path.GetFullPath(stateDirectory), "default-stack-endpoints-v1", "owner.json");
    internal static string CanonicalWorkspace(string workspace)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspace);
        var directory = new DirectoryInfo(Path.GetFullPath(workspace));
        if (!directory.Exists) throw new DirectoryNotFoundException("Stack workspace must exist.");
        var resolved = directory.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? directory.FullName;
        resolved = Path.TrimEndingDirectorySeparator(resolved);
        return OperatingSystem.IsWindows() ? resolved.ToUpperInvariant() : resolved;
    }
}
