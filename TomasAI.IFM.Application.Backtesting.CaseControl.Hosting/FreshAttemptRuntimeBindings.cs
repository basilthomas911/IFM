using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseContracts;
using TomasAI.IFM.Application.Backtesting.CaseControl;

namespace TomasAI.IFM.Application.Backtesting.CaseControl.Hosting;

public sealed record ControlRuntimeConfiguration(string InfrastructureInstance,string StateRoot,string PostgresHost,int PostgresPort,
    string NatsUrl,string PostgresCredentialHandle,string NatsCredentialHandle,string AccountRole);

/// <summary>Derives fresh runtime bindings from an accepted attempt, never from a previous case's mutable outputs.</summary>
public static class FreshAttemptRuntimeBindings
{
    public static RuntimeBindingRequest Create(ControlAttempt attempt,ControlRuntimeConfiguration configuration)
    {
        if(attempt.RunId==Guid.Empty||attempt.Generation<1||attempt.StartOperationId==Guid.Empty||attempt.OwnerEpoch<1)throw new CaseControlException(409,"CONTROL.BINDING.ATTEMPT_INVALID","An accepted scoped attempt is required.");
        var result=new RuntimeBindingRequest(attempt.RunId,attempt.Generation,attempt.SubmittedRequestSha256,configuration.InfrastructureInstance,
            configuration.StateRoot,configuration.PostgresHost,configuration.PostgresPort,configuration.NatsUrl,configuration.PostgresCredentialHandle,configuration.NatsCredentialHandle,configuration.AccountRole);
        _=result.Validate();return result;
    }
    public static async Task<string> ReserveFreshAsync(ControlAttempt attempt,ControlRuntimeConfiguration configuration,CancellationToken token=default)
    {
        if(attempt.Phase!=ControlPhase.Accepted||attempt.Worker!=ControlWorkerState.NotCreated)throw new CaseControlException(409,"CONTROL.BINDING.NEW_START_REQUIRED","Recovery does not reserve or initialize a new trading namespace.");
        var request=Create(attempt,configuration);var targets=request.Validate();var directory=targets.MutableDirectory;
        QualifiedCaseCatalog.RequireNoLinks(directory);
        if(Directory.Exists(directory)||File.Exists(directory))throw new CaseControlException(409,"CONTROL.BINDING.MUTABLE_STATE_EXISTS","A deliberate new Start cannot reuse an existing trading namespace.");
        Directory.CreateDirectory(directory);QualifiedCaseCatalog.RequireNoLinks(directory);
        var marker=new JsonObject{["Version"]=2,["RunId"]=attempt.RunId.ToString(),["Generation"]=attempt.Generation,
            ["StartOperationId"]=attempt.StartOperationId.ToString(),["SubmittedRequestSha256"]=attempt.SubmittedRequestSha256,
            ["ResolvedCaseSha256"]=attempt.ResolvedCaseSha256,["InfrastructureInstance"]=configuration.InfrastructureInstance,
            ["InitializedByOwnerEpoch"]=attempt.OwnerEpoch,["PostgresDatabase"]=targets.PostgresDatabase,["RuntimePrincipal"]=targets.RuntimePrincipal,
            ["NatsAccount"]=targets.NatsAccount,["Mode"]="Fresh",["TradingAuthorized"]=false,["ResourcesProvisioned"]=false};
        var path=Path.Combine(directory,"fresh-attempt-owner.json");
        await using var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.Asynchronous|FileOptions.WriteThrough);
        await output.WriteAsync(CanonicalJson.Serialize(marker),token);await output.FlushAsync(token);output.Flush(true);return path;
    }
}
