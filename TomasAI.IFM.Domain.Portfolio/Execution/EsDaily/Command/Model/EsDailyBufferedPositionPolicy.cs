using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
namespace TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;

/// <summary>One open position's in-memory reduction latch. Broker fills alone change actual quantity.
/// No prices, stops or entry basis are reset; no daily loss lock is created.</summary>
public sealed class EsDailyBufferedPositionPolicy(EsDailyCapitalPolicy policy)
{
    int? retained;
    long triggeredAt;
    public int? PlannedRetained => retained;
    public EsDailyExecutionExitEvidence? LatchedReductionEvidence {get;private set;}
    public int Observe(decimal equity,int actualQuantity,bool pendingClose,long sequence,DateTime nowUtc,DateTime flatByUtc)
    {
        if(!policy.IsQualifiedPaperPolicy || nowUtc.Kind!=DateTimeKind.Utc || flatByUtc.Kind!=DateTimeKind.Utc || actualQuantity is <0 or >15 || sequence<=0)
            throw new ArgumentException("Invalid StoneX paper position cut.");
        if(actualQuantity==0){retained=null;LatchedReductionEvidence=null;return 0;}
        if(nowUtc>=flatByUtc.AddSeconds(-1))Latch(0,sequence,nowUtc,"RISK.SESSION_FLATTEN_RELEASE");
        else if(EsDailyQuantityModel.NeedsReduction(policy,equity,actualQuantity))Latch(EsDailyQuantityModel.Retain(policy,equity,actualQuantity),sequence,nowUtc,"RISK.CAPITAL_BUFFER_REDUCTION");
        if(retained is{} target && actualQuantity<=target){retained=null;LatchedReductionEvidence=null;return 0;}
        // Keep the target through rebounds and pending effects; never manufacture a fill.
        return !pendingClose && retained is{} keep && sequence>triggeredAt ? actualQuantity-keep : 0;
    }
    void Latch(int keep,long sequence,DateTime nowUtc,string reason)
    {
        if(retained is null||keep<retained||LatchedReductionEvidence?.Reason!=reason)
            LatchedReductionEvidence=new(reason,checked((nowUtc.Ticks-DateTime.UnixEpoch.Ticks)*100),sequence);
        if(retained is null){retained=keep;triggeredAt=sequence;}
        else retained=Math.Min(retained.Value,keep);
    }
}
