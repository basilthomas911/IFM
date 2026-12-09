using System.Security.Cryptography;
using System.Text;

namespace TomasAI.IFM.Application.Backtesting.Replay;

/// <summary>One bounded snapshot at the start of an incomplete wait. These are
/// associated dependency observations, not exclusive CPU or a claim that the
/// initial set remains unchanged throughout the wait. Never completes work.</summary>
public static class ReplayCausalWaitTimings
{
    public static async Task ObserveAsync(Task originalWait,IReplayPendingWorkDiagnostics? diagnostics,
        ReplayStageTimings? timings,ReplayGeneration generation)
    {
        ArgumentNullException.ThrowIfNull(originalWait);
        if(originalWait.IsCompleted||timings is not {Enabled:true})
        {await originalWait.ConfigureAwait(false);return;}
        timings.ObserveDependencyWait();
        var scopes=Capture(diagnostics,timings,generation);
        try
        {
            await originalWait.ConfigureAwait(false);
            foreach(var scope in scopes)scope.Succeed();
        }
        finally{foreach(var scope in scopes)scope.Dispose();}
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design","CA1031",Justification="Optional read-only diagnostics must never replace or skip the original causal wait.")]
    static ReplayStageTimings.Scope[] Capture(IReplayPendingWorkDiagnostics? diagnostics,ReplayStageTimings timings,ReplayGeneration generation)
    {
        var scopes=new List<ReplayStageTimings.Scope>(16);
        try
        {
            if(diagnostics is null)throw new InvalidOperationException("Pending diagnostics unavailable.");
            var snapshot=diagnostics.CapturePendingWork(16);
            if(snapshot.Version!=1||snapshot.Generation!=generation||snapshot.Items.Count>16)
                throw new InvalidDataException("Pending diagnostic scope differs.");
            if(snapshot.Truncated)timings.DependencyCaptureTruncated();
            var names=snapshot.Items.Select(Normalize).Distinct(StringComparer.Ordinal).ToArray();
            if(names.Length==0)names=["UnobservedAtCapture"];
            foreach(var name in names)scopes.Add(timings.BeginOwner(timings.RegisterDependency(name)));
            return scopes.ToArray();
        }
        catch
        {
            foreach(var scope in scopes)scope.Dispose();
            timings.DependencyCaptureFailed();
            return [];
        }
    }

    internal static string Normalize(ReplayPendingWorkItem item)
    {
        var kind=item.Kind is "Delivery" or "Publication" or "Effect" or "Deferred"?item.Kind:"Other";
        var parts=item.Owner.Split('.',4);
        if(parts.Length>=3&&parts[0] is "Command" or "Event" or "Realtime" or "Query" or "Notify" or "Function")
            return Bound(kind+":"+parts[0]+"."+parts[1]+"."+parts[2]);
        // Stable owner labels precede instance IDs in deferred/effect paths.
        // Retain only that label, never an entity, message UUID or frame UUID.
        var owner=item.Owner.Split(['/', '~'],2)[0];
        if(Guid.TryParse(owner,out _)||long.TryParse(owner,out _))owner="Instance";
        return Bound(kind+":"+owner);
    }
    static string Bound(string name)=>name.Length<=128?name:name[..95]+"#"+Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(name)))[..32];
}
