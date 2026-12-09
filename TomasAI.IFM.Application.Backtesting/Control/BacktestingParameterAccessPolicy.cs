using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Reset;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;

namespace TomasAI.IFM.Application.Backtesting.Control;

/// <summary>Worker-owned parameter publication in the isolated run. It does not
/// reinterpret Backtesting as Development or authorize deletion of published history.</summary>
public sealed class BacktestingParameterAccessPolicy : IParameterAccessPolicy
{
    readonly ReplayTimeProvider clock;
    readonly ReplayCausalBarrier barrier;
    public BacktestingParameterAccessPolicy(string environment, ReplayTimeProvider clock, ReplayCausalBarrier barrier, BacktestingRunTargets targets)
    {
        ArgumentNullException.ThrowIfNull(clock); ArgumentNullException.ThrowIfNull(barrier); ArgumentNullException.ThrowIfNull(targets);
        if (environment != "Backtesting" || targets.Identity != clock.Identity || barrier.Identity != clock.Identity)
            throw new UnauthorizedAccessException("BACKTEST.PARAMETER.RUN_SCOPE_REQUIRED");
        this.clock = clock; this.barrier = barrier;
    }
    public void Demand(ParameterCapability capability)
    {
        if (capability == ParameterCapability.Read) return;
        if (capability is not (ParameterCapability.Author or ParameterCapability.Publish or ParameterCapability.Assign))
            throw new UnauthorizedAccessException("BACKTEST.PARAMETER.CAPABILITY_DENIED");
        if (clock.ReplayFrameId is not { } frame) throw new UnauthorizedAccessException("BACKTEST.PARAMETER.FRAME_REQUIRED");
        barrier.RequireFrame(clock.Identity, frame);
    }
}
