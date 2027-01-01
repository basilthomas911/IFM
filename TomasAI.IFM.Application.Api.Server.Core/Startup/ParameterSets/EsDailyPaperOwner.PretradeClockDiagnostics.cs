using System.Threading;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
public sealed record EsDailySnapshotMonitorClockDiagnostics(long Invocations,long Completed);
public sealed partial class EsDailyPaperOwner
{
 public EsDailySnapshotMonitorClockDiagnostics ReadSnapshotMonitorClockDiagnostics()=>new(Interlocked.Read(ref observedSnapshotMonitorInvocations),Interlocked.Read(ref observedSnapshotMonitorCompleted));
 async Task RunObservedSnapshotMonitorOnceAsync(CancellationToken token){Interlocked.Increment(ref observedSnapshotMonitorInvocations);if(replay?.RamSource is not null){ObserveRamClock(token);await ReconcileRamFinancialChangesAsync(token).ConfigureAwait(false);}else await RunOnceAsync(token).ConfigureAwait(false);Interlocked.Increment(ref observedSnapshotMonitorCompleted);}
}
