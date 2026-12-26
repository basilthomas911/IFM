using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace Ifm.SnapshotFinancialComposition;
/// <summary>Closed assembly-owned callback join contract; it never allocates another work tracker.</summary>
internal interface IFinancialOriginalDeferredWorkOwner:IReplayDeferredWorkTracker,IReplayClockBinding
{
 void RequireOriginalOwner(SnapshotFinancialClock actualClock,AttemptSupervisor originalOwner);
 ValueTask JoinActualObservedCurrentFrameAsync(SnapshotFinancialClock actualClock,AttemptSupervisor originalOwner,CancellationToken token);
}
