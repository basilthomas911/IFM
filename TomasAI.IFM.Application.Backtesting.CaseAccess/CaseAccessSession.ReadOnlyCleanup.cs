namespace TomasAI.IFM.Application.Backtesting.CaseAccess;

public sealed partial class CaseAccessSession
{
    bool disposed;
    internal IDisposable? ObserveReadOnlyCleanup(string route,Action requireOriginalCleanup)
    {
        lock(gate)
        {
            if(disposed)throw new CaseAccessException("ACCESS.CLEANUP.SESSION_DISPOSED");
            requireOriginalCleanup();
            if(Find("postgres-application",route,"connect") is null||Find("postgres-application",route,"read") is null)
                throw CleanupDenied("postgres-readonly-cleanup",route,"observe","ACCESS.CLEANUP.UNDECLARED");
            var activity=observer?.Begin("postgres-readonly-cleanup",route,"observe",true);
            try{CleanupRecord("CleanupAuthorized","postgres-readonly-cleanup","observe",route,null);return activity;}
            catch{activity?.Dispose();throw;}
        }
    }
    internal CaseAccessException CleanupDenied(string capability,string destination,string mode,string code)
    {lock(gate){CleanupRecord("Denied",SafeCapability(capability),Modes.Contains(mode)?mode:"invalid",Digest(System.Text.Encoding.UTF8.GetBytes(destination)),code,true);return new(code);}}
    internal void ReadOnlyCleanupOutcome(string route,string kind)
    {lock(gate)CleanupRecord("Cleanup"+kind,"postgres-readonly-cleanup","observe",route,null);}
    internal void CleanupSqlAuthorized(string destination,bool mapped)
    {lock(gate)CleanupRecord("CleanupAuthorized",mapped?"postgres-readonly-map":"postgres-readonly-sql","read",destination,null);}
    void CleanupRecord(string kind,string capability,string mode,string destination,string? code,bool redacted=false)
    {
        var original=faultCode;var wasFaulted=faulted;
        try{Record(kind,capability,mode,destination,redacted,code);}
        finally{faultCode=original??faultCode;faulted=wasFaulted||faulted;}
    }
}
