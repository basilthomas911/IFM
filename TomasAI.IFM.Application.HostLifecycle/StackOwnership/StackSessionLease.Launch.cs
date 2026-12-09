namespace TomasAI.IFM.Application.HostLifecycle.StackOwnership;

public sealed partial class StackSessionLease
{
    public const string HandoffPipeVariable = "IFM_STACK_HANDOFF_PIPE";
    public const string HandoffNonceVariable = "IFM_STACK_HANDOFF_NONCE";
    public const string HandoffParentVariable = "IFM_STACK_HANDOFF_PARENT_PID";

    /// <summary>Normal direct launches acquire preparation first; prepared launches require the complete verified transfer.</summary>
    public static async Task<StackSessionLease> AcquireForLaunchAsync(string workspace, StackMode mode, string stateDirectory,
        IEnumerable<StackProcessIdentity> legacyProcesses, Func<string, string?> environment, CancellationToken physicalCancellation)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var legacy = legacyProcesses.ToArray();
        var pipe = environment(HandoffPipeVariable);
        var nonce = environment(HandoffNonceVariable);
        var parent = environment(HandoffParentVariable);
        if (pipe is null && nonce is null && parent is null)
            return Acquire(workspace, mode, stateDirectory, legacy);
        if (string.IsNullOrWhiteSpace(pipe) || !Guid.TryParse(nonce, out var parsedNonce) ||
            !int.TryParse(parent, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var parsedParent) || parsedParent <= 0)
            throw new InvalidOperationException("STACK.HANDOFF_CONFIGURATION_INCOMPLETE");
        var inspector = new StackProcessInspector();
        if (legacy.Any(value => !ValidIdentity(value) || !StackProcessInspector.IsOriginalProcessAbsent(inspector.Inspect(value))))
            throw new InvalidOperationException("STACK.LEGACY_OWNER_OR_WORKERS_ACTIVE");
        return await ReceiveHandoffAsync(workspace, mode, stateDirectory, pipe, parsedNonce, parsedParent, physicalCancellation).ConfigureAwait(false);
    }
}
