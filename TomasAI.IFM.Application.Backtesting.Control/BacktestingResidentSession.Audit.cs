namespace TomasAI.IFM.Application.Backtesting.Control;
public sealed partial class BacktestingResidentSession
{
    readonly Dictionary<Guid,IBacktestingResidentAuditOwner> auditOwners=[];
    BacktestingResidentAuditStatus? CurrentAuditStatus()=>financialScope is IBacktestingResidentAuditOwner active?active.AuditStatus:
        context is not null&&auditOwners.TryGetValue(context.RunId,out var owner)?owner.AuditStatus:null;
    void RequireAuditCapacity()
    {
        foreach(var id in auditOwners.Where(p=>p.Value.AuditCompletion.IsCompletedSuccessfully&&p.Key!=context?.RunId).Select(p=>p.Key).ToArray())auditOwners.Remove(id);
        if(auditOwners.Values.Count(o=>!o.AuditCompletion.IsCompletedSuccessfully)>=2)
            throw Failure(409,"BACKTEST.RESIDENT.AUDIT_CAPACITY_BUSY");
    }
    void OwnAudit(IBacktestingResidentAuditOwner owner,BacktestingResidentRunContext active)
    {
        if(owner.AuditStatus.RunId!=active.RunId||owner.AuditStatus.SourceEpoch!=active.SourceEpoch)
            throw new InvalidOperationException("BACKTEST.RESIDENT.AUDIT_OWNER_MISMATCH");
        lock(gate){auditOwners.Add(active.RunId,owner);AppendStatus("Audit","Financial completion is independent; audit persistence is "+owner.AuditStatus.Phase+".");}
        _=ObserveAuditAsync(owner,active.RunId);
    }
    async Task ObserveAuditAsync(IBacktestingResidentAuditOwner owner,Guid runId)
    {
        try{await owner.AuditCompletion.ConfigureAwait(false);}catch{/* Exact owner remains retained for bounded host shutdown. */}
        lock(gate){AppendStatus("Audit",$"Run {runId:D}: audit {owner.AuditStatus.Phase}; {owner.AuditStatus.CommittedEvents} events, {owner.AuditStatus.FinalizedSnapshots} finalized snapshots.");if(context?.RunId==runId)FinancialObservationUpdated();}
    }
    Task JoinAuditOwnersAsync(CancellationToken token)
    {Task[] owned;lock(gate)owned=auditOwners.Values.Select(o=>o.AuditCompletion).ToArray();return Task.WhenAll(owned).WaitAsync(token);}
}
