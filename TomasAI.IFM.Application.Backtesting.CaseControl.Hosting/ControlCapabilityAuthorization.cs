using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Application.Backtesting.CaseControl;

namespace TomasAI.IFM.Application.Backtesting.CaseControl.Hosting;

/// <summary>Capability values stay in the caller's private runtime boundary, never the store or receipts.</summary>
public sealed class ControlCapabilityAuthorization : ICaseControlAuthorization
{
    readonly byte[] digest;readonly HashSet<ControlPermission> permissions;
    public ControlCapabilityAuthorization(string privateCapability,IEnumerable<ControlPermission> permissions)
    {
        if(!Valid(privateCapability))throw new ArgumentException("A 256-bit lowercase hexadecimal capability is required.");
        digest=SHA256.HashData(Encoding.ASCII.GetBytes(privateCapability));this.permissions=permissions.ToHashSet();
        if(this.permissions.Count==0||this.permissions.Any(value=>!Enum.IsDefined(value)))throw new ArgumentException("Explicit bounded capability scopes are required.");
    }
    public ValueTask AuthorizeAsync(string capability,ControlPermission permission,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(!Valid(capability)||!CryptographicOperations.FixedTimeEquals(digest,SHA256.HashData(Encoding.ASCII.GetBytes(capability))))throw new CaseControlException(401,"CONTROL.UNAUTHORIZED","Private control capability required.");
        if(!permissions.Contains(permission))throw new CaseControlException(403,"CONTROL.FORBIDDEN","This capability does not grant the requested control scope.");
        return ValueTask.CompletedTask;
    }
    public static bool Valid(string? token)=>token is{Length:64}&&token.All(char.IsAsciiHexDigitLower);
}

/// <summary>The existing IFM v1 worker cannot prove the v2 epoch/final-cut contract. Never adapt it by asserting support.</summary>
public sealed class UnavailableNormalWorkerBoundary : ICaseControlWorkerBoundary
{
    public bool SupportsEpochFenceAndFinalCut=>false;
    static CaseControlException Blocker()=>new(503,"CONTROL.WORKER.V2_PROTOCOL_REQUIRED","W13 must package and qualify the epoch/final-cut worker bridge before normal IFM admission.");
    public Task PrepareAsync(ControlAttemptAddress attempt,System.Text.Json.Nodes.JsonObject input,CancellationToken token)=>Task.FromException(Blocker());
    public Task<ControlledWorkerIdentity> StartAsync(ControlAttemptAddress attempt,CancellationToken token)=>Task.FromException<ControlledWorkerIdentity>(Blocker());
    public Task<WorkerCloseReceipt> CloseAdmissionAsync(ControlAttemptAddress attempt,ControlledWorkerIdentity? worker,ControlCloseReason reason,CancellationToken token)=>Task.FromException<WorkerCloseReceipt>(Blocker());
    public Task<WorkerDrainReceipt> DrainAndJoinAsync(ControlAttemptAddress attempt,WorkerCloseReceipt closed,CancellationToken token)=>Task.FromException<WorkerDrainReceipt>(Blocker());
    public Task<WorkerRecoveryReceipt> AuthenticateAndFenceExistingAsync(ControlAttemptAddress attempt,ControlledWorkerIdentity? worker,CancellationToken token)=>Task.FromException<WorkerRecoveryReceipt>(Blocker());
    public Task ResetFreshAsync(ControlAttemptAddress predecessor,CancellationToken token)=>Task.FromException(Blocker());
}
