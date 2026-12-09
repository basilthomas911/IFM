namespace TomasAI.IFM.Application.HostLifecycle.StackOwnership;

/// <summary>Serializes prepare/stop/launch before either mode can inspect or stop an existing owner.</summary>
public sealed class StackPreparationLease : IDisposable
{
    readonly FileStream file;
    readonly string workspace, state;
    readonly StackMode mode;
    readonly object sync = new();
    bool disposed;
    StackPreparationLease(FileStream file, string workspace, string state, StackMode mode) =>
        (this.file, this.workspace, this.state, this.mode) = (file, workspace, state, mode);

    public static StackPreparationLease Acquire(string workspace, StackMode mode, string stateDirectory)
    {
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        var root = StackSessionLease.CanonicalWorkspace(workspace);
        var state = Path.GetFullPath(stateDirectory);
        Directory.CreateDirectory(state);
        try
        {
            return new(new FileStream(Path.Combine(state, "preparation-v1.lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None), root, state, mode);
        }
        catch (IOException error) { throw new InvalidOperationException("STACK.PREPARATION_ALREADY_OWNED", error); }
    }

    internal IDisposable Enter(string requestedWorkspace, StackMode requestedMode, string requestedState)
    {
        Monitor.Enter(sync);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (requestedMode != mode || StackSessionLease.CanonicalWorkspace(requestedWorkspace) != workspace ||
                !string.Equals(Path.GetFullPath(requestedState), state, comparison))
                throw new InvalidOperationException("STACK.PREPARATION_IDENTITY_MISMATCH");
            return new Borrow(sync);
        }
        catch { Monitor.Exit(sync); throw; }
    }
    sealed class Borrow(object sync) : IDisposable { public void Dispose() => Monitor.Exit(sync); }
    public void Dispose() { lock (sync) { if (disposed) return; disposed = true; file.Dispose(); } }
}
