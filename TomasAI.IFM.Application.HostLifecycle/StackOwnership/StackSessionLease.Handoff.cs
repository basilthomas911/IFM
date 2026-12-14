using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace TomasAI.IFM.Application.HostLifecycle.StackOwnership;

public sealed partial class StackSessionLease
{
    sealed record HandoffHello(Guid Nonce, int ProcessId);
    sealed record HandoffDescriptor(int Version, Guid Nonce, Guid Token, StackProcessIdentity Parent, long WorkspaceHandle, long ResourceHandle);
    sealed record HandoffAcknowledgement(Guid Token, bool Committed);

    /// <summary>
    /// Duplicates the held file handles into an explicitly owned startup process.
    /// A three-way handshake transfers ownership without closing/reopening the lock.
    /// Failure leaves child evidence fenced; it never kills or adopts another process.
    /// </summary>
    public async Task ExportToProcessAsync(Process child, string pipeName, Guid nonce, CancellationToken physicalCancellation)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Stack handle handoff requires Windows.");
        ValidateHandoffName(pipeName, nonce);
        var identity = StackProcessIdentity.Capture(child);
        TrackChild(identity);
        lock (sync) { AssertOwned(); transferring = true; }
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15), TimeProvider.System);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(physicalCancellation, deadline.Token);
        var token = linked.Token;
        await using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
        await TransferConnectedAsync(child, identity, pipe, nonce, token).ConfigureAwait(false);
    }

    /// <summary>
    /// Reserves ownership while VS Code creates the prepared Manager. Only a new
    /// process with the exact prepared executable and nonce can receive the locks.
    /// This permits a prelaunch task to finish without releasing the reservation.
    /// </summary>
    public async Task ExportToAwaitingLaunchAsync(string expectedExecutable, string pipeName, Guid nonce, CancellationToken physicalCancellation)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Stack handle handoff requires Windows.");
        ValidateHandoffName(pipeName, nonce);
        if (!Path.IsPathFullyQualified(expectedExecutable) || !File.Exists(expectedExecutable))
            throw new ArgumentException("An existing exact prepared executable is required.", nameof(expectedExecutable));
        // Pin the prepared physical path before waiting: the normal Development
        // package may be reached through an .artifacts directory junction.
        var preparedExecutable = ProcessImagePath.ResolveExistingFile(expectedExecutable);
        var preparedAt = DateTimeOffset.UtcNow.UtcTicks; // Physical startup identity, never business time.
        lock (sync) { AssertOwned(); transferring = true; }
        using var wait = new CancellationTokenSource(TimeSpan.FromMinutes(2), TimeProvider.System);
        using var waitLinked = CancellationTokenSource.CreateLinkedTokenSource(physicalCancellation, wait.Token);
        await using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.WaitForConnectionAsync(waitLinked.Token).ConfigureAwait(false);
        if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var client) || client == 0 || client > int.MaxValue)
            throw new InvalidOperationException("STACK.HANDOFF_CHILD_NOT_VERIFIED");
        using var child = Process.GetProcessById((int)client);
        var identity = StackProcessIdentity.Capture(child);
        if (identity.StartedUtcTicks < preparedAt || !string.Equals(identity.ExecutablePath, preparedExecutable, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("STACK.HANDOFF_CHILD_NOT_PREPARED_EXECUTABLE");
        using var exchange = new CancellationTokenSource(TimeSpan.FromSeconds(15), TimeProvider.System);
        using var exchangeLinked = CancellationTokenSource.CreateLinkedTokenSource(physicalCancellation, exchange.Token);
        await TransferConnectedAsync(child, identity, pipe, nonce, exchangeLinked.Token).ConfigureAwait(false);
    }

    async Task TransferConnectedAsync(Process child, StackProcessIdentity identity, NamedPipeServerStream pipe, Guid nonce, CancellationToken token)
    {
        if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var client) || client != identity.ProcessId ||
            inspector.Inspect(identity) != ProcessIdentityStatus.Live)
            throw new InvalidOperationException("STACK.HANDOFF_CHILD_NOT_VERIFIED");
        var hello = await ReadFrameAsync<HandoffHello>(pipe, token).ConfigureAwait(false);
        if (hello.Nonce != nonce || hello.ProcessId != identity.ProcessId) throw new InvalidOperationException("STACK.HANDOFF_NONCE_MISMATCH");
        HandoffDescriptor descriptor;
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            TrackVerifiedChild(identity);
            var workspaceHandle = DuplicateInto(file, child.SafeHandle);
            var resourceHandle = DuplicateInto(resources, child.SafeHandle);
            descriptor = new(1, nonce, receipt.Token, originalOwner, workspaceHandle, resourceHandle);
            receipt = receipt with { Owner = identity, Children = receipt.Children.Where(value => value != identity).ToArray(), Released = false };
            Save();
        }
        await WriteFrameAsync(pipe, descriptor, token).ConfigureAwait(false);
        var imported = await ReadFrameAsync<HandoffAcknowledgement>(pipe, token).ConfigureAwait(false);
        if (imported.Token != Token || imported.Committed) throw new InvalidOperationException("STACK.HANDOFF_IMPORT_NOT_ACKNOWLEDGED");
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            // The duplicate handles already hold both locks in the child. Do not
            // write Released here: the child becomes the sole physical owner.
            disposed = true;
            file.Dispose(); resources.Dispose();
        }
        await WriteFrameAsync(pipe, new HandoffAcknowledgement(Token, true), token).ConfigureAwait(false);
    }

    /// <summary>Returns only after the exporting owner committed the handoff. No startup work may precede this.</summary>
    public static async Task<StackSessionLease> ReceiveHandoffAsync(string workspace, StackMode mode, string stateDirectory,
        string pipeName, Guid nonce, int expectedParentProcessId, CancellationToken physicalCancellation)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Stack handle handoff requires Windows.");
        ValidateHandoffName(pipeName, nonce);
        if (!Enum.IsDefined(mode) || expectedParentProcessId <= 0) throw new ArgumentException("Explicit handoff owner/mode required.");
        var root = CanonicalWorkspace(workspace);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15), TimeProvider.System);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(physicalCancellation, deadline.Token);
        var token = linked.Token;
        await using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(token).ConfigureAwait(false);
        if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var server) || server != expectedParentProcessId)
            throw new InvalidOperationException("STACK.HANDOFF_PARENT_NOT_VERIFIED");
        await WriteFrameAsync(pipe, new HandoffHello(nonce, Environment.ProcessId), token).ConfigureAwait(false);
        var descriptor = await ReadFrameAsync<HandoffDescriptor>(pipe, token).ConfigureAwait(false);
        var inspector = new StackProcessInspector();
        if (descriptor.Version != 1 || descriptor.Nonce != nonce || descriptor.Token == Guid.Empty ||
            descriptor.Parent.ProcessId != expectedParentProcessId || inspector.Inspect(descriptor.Parent) != ProcessIdentityStatus.Live ||
            descriptor.WorkspaceHandle <= 0 || descriptor.ResourceHandle <= 0 || descriptor.WorkspaceHandle == descriptor.ResourceHandle)
            throw new InvalidOperationException("STACK.HANDOFF_DESCRIPTOR_INVALID");
        FileStream? ownedWorkspace = null, ownedResources = null;
        StackSessionLease? lease = null;
        try
        {
            ownedWorkspace = ImportFile(descriptor.WorkspaceHandle, ReceiptPath(root, stateDirectory));
            ownedResources = ImportFile(descriptor.ResourceHandle, ResourceReceiptPath(stateDirectory));
            var workspaceReceipt = ReadReceipt(ownedWorkspace);
            var resourceReceipt = ReadReceipt(ownedResources);
            if (!workspaceReceipt.AsSpan().SequenceEqual(resourceReceipt)) throw new InvalidDataException("STACK.HANDOFF_RECEIPTS_DIFFER");
            var receipt = JsonSerializer.Deserialize<StackOwnerReceipt>(workspaceReceipt) ?? throw new InvalidDataException("STACK.HANDOFF_RECEIPT_INVALID");
            if (receipt.Version != 1 || receipt.Workspace != root || receipt.Mode != mode || receipt.Token != descriptor.Token || receipt.Released ||
                receipt.Owner.ProcessId != Environment.ProcessId || inspector.Inspect(receipt.Owner) != ProcessIdentityStatus.Live ||
                receipt.Children is null || receipt.Children.Any(value => !ValidIdentity(value)))
                throw new InvalidDataException("STACK.HANDOFF_RECEIPT_INVALID");
            lease = new(ownedWorkspace, ownedResources, inspector, receipt);
            await WriteFrameAsync(pipe, new HandoffAcknowledgement(receipt.Token, false), token).ConfigureAwait(false);
            var committed = await ReadFrameAsync<HandoffAcknowledgement>(pipe, token).ConfigureAwait(false);
            if (committed.Token != receipt.Token || !committed.Committed) throw new InvalidDataException("STACK.HANDOFF_NOT_COMMITTED");
            lease.LaunchOwner = descriptor.Parent;
            return lease;
        }
        catch
        {
            if (lease is not null) lease.Dispose();
            else { ownedWorkspace?.Dispose(); ownedResources?.Dispose(); }
            throw;
        }
    }

    static void ValidateHandoffName(string pipe, Guid nonce)
    {
        if (nonce == Guid.Empty || string.IsNullOrWhiteSpace(pipe) || pipe.Length > 96 || pipe.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('.' or '-' or '_')))
            throw new ArgumentException("A bounded unique handoff pipe/nonce is required.");
    }
    static long DuplicateInto(FileStream source, SafeProcessHandle target)
    {
        if (!DuplicateHandle(GetCurrentProcessHandle(), source.SafeFileHandle.DangerousGetHandle(), target, out var handle, 0, false, 2))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Stack ownership handle duplication failed.");
        return handle.ToInt64();
    }
    static FileStream ImportFile(long rawHandle, string expectedPath)
    {
        var handle = new SafeFileHandle(new nint(rawHandle), ownsHandle: true);
        try
        {
            var path = new StringBuilder(32768);
            var length = GetFinalPathNameByHandle(handle, path, (uint)path.Capacity, 0);
            if (length == 0 || length >= path.Capacity) throw new Win32Exception(Marshal.GetLastWin32Error(), "Stack handle path could not be verified.");
            var actual = path.ToString();
            if (actual.StartsWith(@"\\?\UNC\", StringComparison.Ordinal)) actual = @"\\" + actual[8..];
            else if (actual.StartsWith(@"\\?\", StringComparison.Ordinal)) actual = actual[4..];
            if (!string.Equals(Path.GetFullPath(actual), Path.GetFullPath(expectedPath), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("STACK.HANDOFF_FILE_IDENTITY_MISMATCH");
            return new(handle, FileAccess.ReadWrite);
        }
        catch { handle.Dispose(); throw; }
    }
    static byte[] ReadReceipt(FileStream source)
    {
        if (source.Length is <= 0 or > 65536) throw new InvalidDataException("STACK.HANDOFF_RECEIPT_SIZE_INVALID");
        source.Position = 0;
        var bytes = new byte[(int)source.Length]; source.ReadExactly(bytes); return bytes;
    }
    static async Task WriteFrameAsync<T>(Stream stream, T value, CancellationToken token)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value);
        if (bytes.Length > 65536) throw new InvalidDataException("STACK.HANDOFF_FRAME_SIZE_INVALID");
        var prefix = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(prefix, bytes.Length);
        await stream.WriteAsync(prefix, token).ConfigureAwait(false);
        await stream.WriteAsync(bytes, token).ConfigureAwait(false);
        await stream.FlushAsync(token).ConfigureAwait(false);
    }
    static async Task<T> ReadFrameAsync<T>(Stream stream, CancellationToken token)
    {
        var prefix = new byte[4]; await stream.ReadExactlyAsync(prefix, token).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32LittleEndian(prefix);
        if (length is <= 0 or > 65536) throw new InvalidDataException("STACK.HANDOFF_FRAME_SIZE_INVALID");
        var bytes = new byte[length]; await stream.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
        return JsonSerializer.Deserialize<T>(bytes) ?? throw new InvalidDataException("STACK.HANDOFF_FRAME_INVALID");
    }

    [DllImport("kernel32.dll", EntryPoint = "GetCurrentProcess")]
    static extern nint GetCurrentProcessHandle();
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool DuplicateHandle(nint sourceProcess, nint sourceHandle, SafeProcessHandle targetProcess,
        out nint targetHandle, uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint options);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint processId);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint processId);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern uint GetFinalPathNameByHandle(SafeFileHandle file, StringBuilder path, uint length, uint flags);
}
