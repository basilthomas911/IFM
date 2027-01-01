using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
namespace TomasAI.IFM.Application.Backtesting.Worker.Preparation;

/// <summary>Actual run-owned metadata capability for normal isolated publication and assignment.
/// It grants no reset, financial or broker capability; effects remain subject to the current W04 policy.
/// The owner lifetime and current replay frame remain required through normal completion/retirement.</summary>
public sealed class BacktestingRamMetadataAccessPolicy:IParameterAccessPolicy
{
 readonly ReplayTimeProvider clock;readonly ReplayCausalBarrier barrier;readonly CancellationToken ownerLifetime;
 public BacktestingRamMetadataAccessPolicy(ReplayGeneration owner,ReplayTimeProvider clock,ReplayCausalBarrier barrier,CancellationToken ownerLifetime)
 {
  ArgumentNullException.ThrowIfNull(owner);ArgumentNullException.ThrowIfNull(clock);ArgumentNullException.ThrowIfNull(barrier);
  if(owner!=clock.Identity||owner!=barrier.Identity)throw new UnauthorizedAccessException("BACKTEST.RAM.METADATA.ORIGINAL_OWNER_REQUIRED");
  this.clock=clock;this.barrier=barrier;this.ownerLifetime=ownerLifetime;
 }
 public void Demand(ParameterCapability capability)
 {
  if(capability is not(ParameterCapability.Read or ParameterCapability.Author or ParameterCapability.Publish or ParameterCapability.Assign))
   throw new UnauthorizedAccessException("BACKTEST.RAM.METADATA.CAPABILITY_NOT_ADMITTED");
  ownerLifetime.ThrowIfCancellationRequested();
  if(clock.ReplayFrameId is not{} frame||frame==Guid.Empty)throw new UnauthorizedAccessException("BACKTEST.RAM.METADATA.CURRENT_FRAME_REQUIRED");
  barrier.RequireFrame(clock.Identity,frame);
 }
}