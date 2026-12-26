using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;

namespace TomasAI.IFM.Application.Backtesting.CaseResources;

public sealed record CaseResourcePlan(int Version,ControlAttemptAddress Attempt,RuntimeBindingRequest Bindings,string TargetRegistrySha256)
{
    public RuntimeBindingTargets Validate()
    {
        if(Version!=2||Attempt.RunId!=Bindings.RunId||Attempt.Generation!=Bindings.Generation||Attempt.SubmittedRequestSha256!=Bindings.RequestSha256
            ||Attempt.OwnerEpoch<1||!WorkerBridgeFiles.IsHash(Attempt.ResolvedCaseSha256)||!WorkerBridgeFiles.IsHash(TargetRegistrySha256))
            throw new CaseControlException(422,"RESOURCE.PLAN.IDENTITY","Exact accepted attempt and target registry identities required.");
        return DailyFileReplayEnvironmentProfile.Require(Bindings);
    }
}
public sealed record CaseResourceClaim(int Version,Guid RunId,long Generation,string SubmittedRequestSha256,string ResolvedCaseSha256,
    string InfrastructureInstance,string TargetRegistrySha256,string NamespaceKey,string PostgresDatabase,string RuntimePrincipal,string NatsAccount,
    string MutableDirectory,string ScyllaSelection,Guid ControllerId,long ControllerEpoch,Guid PrepareEffectId);
public sealed record CaseResourceEnvironmentProfile(int Version,string InfrastructureInstance,string StateRoot,string ReservationRoot)
{
    public void Require(RuntimeBindingRequest bindings)
    {
        if(Version!=2||InfrastructureInstance is not{Length:32}||!InfrastructureInstance.All(char.IsAsciiHexDigitLower)
            ||InfrastructureInstance!=bindings.InfrastructureInstance||!Path.IsPathFullyQualified(StateRoot)||!Path.IsPathFullyQualified(ReservationRoot)
            ||!Path.GetFullPath(StateRoot).Equals(Path.GetFullPath(bindings.StateRoot),StringComparison.OrdinalIgnoreCase))
            throw new CaseControlException(422,"RESOURCE.PROFILE.UNDECLARED_DESTINATION","Resource effects must use the backend-selected infrastructure and state root.");
        foreach(var path in new[]{StateRoot,ReservationRoot})WorkerBridgeFiles.RequireNoLinks(path);
        var runs=Path.GetFullPath(Path.Combine(StateRoot,"runs"));var reservations=Path.GetFullPath(ReservationRoot);
        if(reservations.Equals(runs,StringComparison.OrdinalIgnoreCase)||reservations.StartsWith(runs+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            throw new CaseControlException(422,"RESOURCE.PROFILE.RESERVATIONS_NOT_DURABLE","Namespace claims must survive retirement of every mutable run.");
    }
}

/// <summary>Actual V2 control intent, never a fabricated legacy SQL Quiesced row.</summary>
public sealed class CaseResourceAuthority(VersionedControlStore store,ControlStoreOwnerLease owner,CaseResourceEnvironmentProfile profile)
{
    public CaseResourceEnvironmentProfile Profile=>profile;
    /// <summary>Positive durable control evidence that Start was never issued; process absence is insufficient.</summary>
    public bool IsNoBusinessAdmission(CaseResourcePlan plan)
    {
        _=Require(plan,"ResetFresh");
        var state=store.Read().State.Deserialize<CaseControlState>(WorkerBridgeFiles.Json)??throw new InvalidDataException("RESOURCE.STATE.INVALID");
        var current=state.Current!;
        return current.Worker==ControlWorkerState.NotCreated&&current.WorkerIdentity is null&&current.FinalCut is null
            &&current.Reconciliation==ControlReconciliation.NotRequired
            &&!(state.Effects??[]).Any(e=>e.RunId==plan.Attempt.RunId&&e.Generation==plan.Attempt.Generation
                &&(e.Kind=="Start"||e.Kind!="ResetFresh"&&e.Status=="Pending"));
    }
    public CaseResourceClaim Require(CaseResourcePlan plan,string effect)
    {
        if(effect is not("Prepare" or "ResetFresh"))throw new CaseControlException(422,"RESOURCE.EFFECT.UNSUPPORTED","Only exact preparation and deliberate owned retirement are resource effects.");
        profile.Require(plan.Bindings);var targets=plan.Validate();var state=new ControllerEffectFence(store,owner).RequireAndRead(plan.Attempt,effect);
        if(effect=="ResetFresh")
        {
            var current=state.Current!;
            if(current.Phase!=ControlPhase.Terminal||current.Worker is not(ControlWorkerState.Joined or ControlWorkerState.NotCreated)
                ||current.Reconciliation is not(ControlReconciliation.Complete or ControlReconciliation.NotRequired)||current.Evidence!=ControlEvidenceState.Complete
                ||current.PendingObligations is{Length:>0}||!current.AdmissionClosed)
                throw new CaseControlException(409,"RESOURCE.RETIRE.CLOSURE_REQUIRED","Retirement needs actual closed admission, join, preserved originals and resolved financial obligations.");
        }
        var pending=(state.Effects??[]).Where(row=>row.RunId==plan.Attempt.RunId&&row.Generation==plan.Attempt.Generation&&row.ControllerEpoch==owner.Epoch&&row.Kind==effect&&row.Status=="Pending").ToArray();
        if(pending.Length!=1)throw new CaseControlException(409,"RESOURCE.EFFECT.UNIQUE_INTENT_REQUIRED","One exact durable resource effect intent required.");
        return new(2,plan.Attempt.RunId,plan.Attempt.Generation,plan.Attempt.SubmittedRequestSha256,plan.Attempt.ResolvedCaseSha256,
            plan.Bindings.InfrastructureInstance,plan.TargetRegistrySha256,targets.NamespaceKey,targets.PostgresDatabase,targets.RuntimePrincipal,targets.NatsAccount,
            targets.MutableDirectory,"NotSelected.FileReplay",owner.ControllerId,owner.Epoch,pending[0].EffectId);
    }
}

/// <summary>Append-only namespace reservation outside mutable stores. It provisions nothing and never deletes a claim.</summary>
public sealed class CaseResourceReservations(string reservationRoot,CaseResourceAuthority authority)
{
    public async Task<CaseResourceClaim> ClaimFreshAsync(CaseResourcePlan plan,CancellationToken token=default)
    {
        if(!Path.IsPathFullyQualified(reservationRoot))throw new ArgumentException("Explicit backend reservation directory required.");
        var claim=authority.Require(plan,"Prepare");var root=Path.GetFullPath(reservationRoot);WorkerBridgeFiles.RequireNoLinks(root);
        if(!root.Equals(Path.GetFullPath(authority.Profile.ReservationRoot),StringComparison.OrdinalIgnoreCase))throw new CaseControlException(422,"RESOURCE.CLAIM.UNDECLARED_ROOT","Namespace claims must use the selected durable reservation root.");
        var mutable=Path.GetFullPath(claim.MutableDirectory);
        if(IsWithin(mutable,root))throw new CaseControlException(422,"RESOURCE.CLAIM.MUST_SURVIVE_RETIREMENT","Reservations must live outside the attempt's mutable files.");
        var path=Path.Combine(root,claim.NamespaceKey+".json");
        if(File.Exists(path))
        {
            var original=await WorkerBridgeFiles.ReadAsync<CaseResourceClaim>(path,token);authority.Require(plan,"Prepare");
            if(original!=claim)throw new CaseControlException(409,"RESOURCE.CLAIM.NAMESPACE_ALREADY_RESERVED","A namespace may never be reused for another owner, intent or attempt.");
            return original;
        }
        if(Directory.Exists(mutable)||File.Exists(mutable))throw new CaseControlException(409,"RESOURCE.CLAIM.EXISTING_MUTABLE_STATE","Fresh resource admission cannot adopt existing mutable state.");
        authority.Require(plan,"Prepare");await WorkerBridgeFiles.WriteImmutableAsync(path,claim,token);authority.Require(plan,"Prepare");return claim;
    }
    /// <summary>Guards every awaited allocation substep. Backend must write its own immutable observed-effect receipt before returning.</summary>
    public async Task<T> ObserveOwnedStepAsync<T>(CaseResourcePlan plan,string effect,Func<Action,CancellationToken,Task<T>> step,CancellationToken token=default)
    {
        var expected=authority.Require(plan,effect);
        var root=Path.GetFullPath(reservationRoot);
        if(!root.Equals(Path.GetFullPath(authority.Profile.ReservationRoot),StringComparison.OrdinalIgnoreCase))throw new CaseControlException(422,"RESOURCE.CLAIM.UNDECLARED_ROOT","Selected durable claim root required.");
        var path=Path.Combine(root,expected.NamespaceKey+".json");
        void Fence()
        {
            if(authority.Require(plan,effect)!=expected)throw new CaseControlException(409,"RESOURCE.EFFECT.FENCED","Resource authority changed across an asynchronous wait.");
            WorkerBridgeFiles.RequireNoLinks(path);WorkerBridgeFiles.RequireNoLinks(expected.MutableDirectory);
            if(!File.Exists(path))throw new CaseControlException(409,"RESOURCE.CLAIM.REQUIRED","A physical resource effect requires a durable fresh namespace claim.");
            var original=ReadClaim(path);
            // Retirement uses a new current reset intent while retaining the original allocation authority verbatim.
            var stable=original with{ControllerId=expected.ControllerId,ControllerEpoch=expected.ControllerEpoch,PrepareEffectId=expected.PrepareEffectId};
            if(stable!=expected||effect=="Prepare"&&original!=expected)throw new CaseControlException(409,"RESOURCE.CLAIM.IDENTITY_CHANGED","The original namespace claim does not belong to this effect.");
        }
        // The callback must be invoked by the backend immediately before each physical subeffect, after its own I/O awaits.
        Fence();var result=await step(Fence,token);Fence();return result;
    }
    static CaseResourceClaim ReadClaim(string path)
    {
        using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(input.Length is <1 or >4194304)throw new CaseControlException(503,"RESOURCE.CLAIM.FILE_BOUND","Namespace claim exceeds its strict file bound.");
        var bytes=new byte[checked((int)input.Length)];input.ReadExactly(bytes);
        var reader=new Utf8JsonReader(bytes,new JsonReaderOptions{MaxDepth=48});var objects=new Stack<HashSet<string>>();
        while(reader.Read())
        {
            if(reader.TokenType==JsonTokenType.StartObject)objects.Push(new(StringComparer.Ordinal));
            else if(reader.TokenType==JsonTokenType.EndObject)objects.Pop();
            else if(reader.TokenType==JsonTokenType.PropertyName&&!objects.Peek().Add(reader.GetString()!))
                throw new CaseControlException(503,"RESOURCE.CLAIM.DUPLICATE_JSON","Namespace claim contains a duplicate JSON property.");
        }
        return JsonSerializer.Deserialize<CaseResourceClaim>(bytes,WorkerBridgeFiles.Json)??throw new InvalidDataException("RESOURCE.CLAIM.INVALID");
    }
    static bool IsWithin(string parent,string child)=>child.Equals(parent,StringComparison.OrdinalIgnoreCase)||child.StartsWith(Path.TrimEndingDirectorySeparator(parent)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
}
