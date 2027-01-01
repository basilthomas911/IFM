using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

public sealed partial class EsDailyBoundedAuditSink
{
    /// <summary>Best-effort immutable group observation. Encoding and event writes belong to the
    /// already-owned bounded writer. No executable strategy work is retained or retried.</summary>
    long runtimeContentionDrops;
    public bool TryRecordRuntime(EsDailyRuntimeGroupResult runtime)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        if (!Monitor.TryEnter(gate)) { Interlocked.Increment(ref runtimeContentionDrops); return false; }
        try
        {
            var evaluation = runtime.Group.GroupId.ToString("D");
            var route=runtime.Group.Routing;var expected=route is null?4:route.IsSelected?1:0;
            if(route?.Kind==TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing.EsDailyRouteKind.None)return true;
            if (!accepting || binaryAppend is null || runtime.SnapshotCount!=expected || runtime.DecisionCount<expected || runtime.DecisionCount>expected*5)
            {
                Drop("RuntimeAuditUnavailable", "Typed decision group was not queued; financial evidence has a separate durable owner.", evaluation);
                return false;
            }
            // Queue immutable local references using the same conservative retained-memory
            // estimate as the resident result buffer. Only the single writer materializes
            // binary data; its buffers and the bounded tracking store are reserved separately.
            if(runtime.DeclaredBytes<=0||runtime.DeclaredBytes>options.MaximumBytes-8192){Drop("RuntimeAuditReservationMissing","Typed group has no bounded retained-memory reservation.",evaluation);return false;}
            var reservation = checked(runtime.ReservedBytes + 8192);
            if (retainedItems >= options.MaximumItems || reservation > options.MaximumBytes - WriterReservation - options.MaximumTrackingBytes - reservedBytes ||
                !queue.Writer.TryWrite(new(null, null, reservation, runtime)))
            {
                Drop("RuntimeAuditOverflow", "Typed group exceeded the declared bounded observer capacity; no source wait or replay was introduced.", evaluation);
                return false;
            }
            if (retainedItems == 0) idle = new(TaskCreationOptions.RunContinuationsAsynchronously);
            retainedItems++;
            reservedBytes += reservation;
            return true;
        }
        finally { Monitor.Exit(gate); }
    }
}
