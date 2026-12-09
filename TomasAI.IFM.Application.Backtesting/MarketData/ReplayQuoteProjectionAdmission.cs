namespace TomasAI.IFM.Application.Backtesting.MarketData;

/// <summary>One run's explicit replay-admission phase. Actor bootstrap alone,
/// an empty ledger or prepared source history never authorizes future buffering.</summary>
internal sealed class ReplayQuoteProjectionAdmission
{
    int phase;
    internal bool IsActive=>Volatile.Read(ref phase)==1;
    internal void Admit()
    {
        if(Interlocked.CompareExchange(ref phase,1,0)!=0)
            throw new InvalidOperationException("REPLAY.QUOTE_PROJECTION_PHASE_FENCED");
    }
    internal void Retire()=>Interlocked.Exchange(ref phase,2);
}
