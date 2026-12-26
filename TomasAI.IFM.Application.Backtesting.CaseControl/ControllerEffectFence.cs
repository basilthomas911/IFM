using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;

namespace TomasAI.IFM.Application.Backtesting.CaseControl;

/// <summary>Concrete actuator-side guard. A boundary must call this again after asynchronous waits and immediately before effects.</summary>
public sealed class ControllerEffectFence(VersionedControlStore store,ControlStoreOwnerLease owner)
{
    static readonly JsonSerializerOptions Json=new(){UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,RespectRequiredConstructorParameters=true,Converters={new JsonStringEnumConverter(allowIntegerValues:false)}};
    public void Require(ControlAttemptAddress address,string kind)=>_=RequireAndRead(address,kind);
    public CaseControlState RequireAndRead(ControlAttemptAddress address,string kind)
    {
        var measured=Measurements.GetValue(store,_=>new());var began=System.Diagnostics.Stopwatch.GetTimestamp();var successful=false;Interlocked.Increment(ref measured.Calls);
        try{var state=RequireCore(address,kind,measured);successful=true;return state;}
        finally{measured.Finish(began,successful);}
    }
    CaseControlState RequireCore(ControlAttemptAddress address,string kind,Counter measured)
    {
        var snapshot=store.ReadCurrent(owner);var serdeBegan=System.Diagnostics.Stopwatch.GetTimestamp();CaseControlState state;Interlocked.Increment(ref measured.Deserializations);
        try{state=snapshot.State.Deserialize<CaseControlState>(Json)??throw new CaseControlException(503,"CONTROL.FENCE_STATE_INVALID","Controller state cannot authorize an effect.");}
        finally{Interlocked.Add(ref measured.DeserializeNs,checked(System.Diagnostics.Stopwatch.GetElapsedTime(serdeBegan).Ticks*100));}
        var current=state.Current;
        if(state.Version!=2||address.OwnerEpoch!=owner.Epoch||snapshot.Epoch!=address.OwnerEpoch||current is null||current.RunId!=address.RunId||current.Generation!=address.Generation||current.SubmittedRequestSha256!=address.SubmittedRequestSha256||current.ResolvedCaseSha256!=address.ResolvedCaseSha256)
            throw new CaseControlException(409,"CONTROL.EFFECT_OWNER_FENCED","Run, generation, controller epoch and immutable request identity must all match.");
        var permitted=kind switch
        {
            "Prepare"=>current.Phase==ControlPhase.Preparing&&!current.UserStopRequested,
            "Start"=>current.Phase==ControlPhase.Launching&&!current.UserStopRequested,
            "CloseAdmission" or "DrainAndJoin"=>current.Phase==ControlPhase.Finalizing||state.ActiveRecovery is{ControllerEpoch:var epoch}&&epoch==owner.Epoch,
            "AuthenticateExisting"=>state.ActiveRecovery is{ControllerEpoch:var epoch}&&epoch==owner.Epoch,
            "ResetFresh"=>state.ActiveReset is{} reset&&reset.RunId==address.RunId&&reset.Generation==address.Generation&&reset.ControllerEpoch==owner.Epoch&&reset.OperationId==address.EffectOperationId,
            _=>false
        };
        if(!permitted||!(state.Effects??[]).Any(effect=>effect.RunId==address.RunId&&effect.Generation==address.Generation&&effect.ControllerEpoch==owner.Epoch&&effect.Kind==kind&&effect.Status=="Pending"))
            throw new CaseControlException(409,"CONTROL.EFFECT_ADMISSION_CLOSED","The durable effect intent is not currently permitted. Admission cannot reopen after Stop/owner loss.");
        return state;
    }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<VersionedControlStore,Counter> Measurements=new();
    public static ControlEffectFenceMeasurements Observe(VersionedControlStore value)=>Measurements.TryGetValue(value,out var counter)?counter.Snapshot():new(0,0,0,0,0,0,0);
    sealed class Counter
    {
        public long Calls,Deserializations,DeserializeNs,Succeeded,Failed,Elapsed,Maximum;
        public void Finish(long began,bool successful){var elapsed=checked(System.Diagnostics.Stopwatch.GetElapsedTime(began).Ticks*100);if(successful)Interlocked.Increment(ref Succeeded);else Interlocked.Increment(ref Failed);Interlocked.Add(ref Elapsed,elapsed);long prior;do{prior=Interlocked.Read(ref Maximum);if(prior>=elapsed)break;}while(Interlocked.CompareExchange(ref Maximum,elapsed,prior)!=prior);}
        public ControlEffectFenceMeasurements Snapshot()=>new(Interlocked.Read(ref Calls),Interlocked.Read(ref Succeeded),Interlocked.Read(ref Failed),Interlocked.Read(ref Deserializations),Interlocked.Read(ref DeserializeNs),Interlocked.Read(ref Elapsed),Interlocked.Read(ref Maximum));
    }

}

public sealed record ControlEffectFenceMeasurements(long Calls,long Succeeded,long Failed,long StateDeserializations,long StateDeserializationNanoseconds,long TotalElapsedNanoseconds,long MaximumElapsedNanoseconds,string DurationAuthority="PhysicalMonotonic");
