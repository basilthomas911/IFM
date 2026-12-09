namespace TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

public sealed partial class EmulatorLedger
{
    EmulatorLedgerCheckpoint? quoteProjectionEligibilityCheckpoint;
    bool quoteProjectionEligibility;

    /// <summary>Read-only permission to buffer application quote projections in
    /// an explicitly owned replay. Native quotes and emulator matching must still
    /// process every source record. An unresolved or in-flight financial operation
    /// always requires immediate publication. No snapshot arrays are copied here.</summary>
    public bool CanBufferBacktestingQuoteProjection(IBacktestingEmulatorClock owner)
    {
        VerifyBacktestingClock(owner);
        lock (_sync)
        {
            if (_pendingCommit is not null || _transactionDepth != 0 || _dirty || pendingReplayOperations.Count != 0)
                return false;
            // Checkpoint identity changes on every confirmed financial commit or
            // recovery. Historical completed orders are scanned only once per head,
            // never once per quote; unchanged-head reads take constant time.
            if (!ReferenceEquals(quoteProjectionEligibilityCheckpoint, _committed))
            {
                quoteProjectionEligibility = !_committed.Orders.Any(order => !order.Filled && !order.Cancelled)
                    && !_committed.Positions.Any(position => position.SignedQuantity != 0)
                    && _committed.PendingReplayOperations is not { Length: > 0 };
                quoteProjectionEligibilityCheckpoint = _committed;
            }
            return quoteProjectionEligibility;
        }
    }
}
