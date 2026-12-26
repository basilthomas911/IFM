namespace Ifm.SnapshotFinancialAggregateAdapter;

/// <summary>Selects only actual completed source observations for bounded physical progress publication.</summary>
public sealed class FinancialSourceProgressCadence
{
    long last;bool observed;
    public bool Select(long timestamp,long frequency,bool actualPrefixOrFinalBoundary)
    {
        if(frequency<=0||timestamp<0||observed&&timestamp<last)throw new ArgumentOutOfRangeException(nameof(timestamp));
        if(observed&&!actualPrefixOrFinalBoundary&&timestamp-last<frequency)return false;
        last=timestamp;observed=true;return true;
    }
}
