using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace Ifm.SnapshotFinancialCausality;

/// <summary>Restores persisted/transport frame provenance on the actual actor
/// handler context. This is identity propagation, not durable work completion.</summary>
public sealed class FinancialActorMessageOriginScope : IActorMessageOriginScope
{
    int required;
    readonly SnapshotFinancialClock clock;readonly ReplayGeneration identity;
    readonly FinancialCausalBarrier barrier;

    public FinancialActorMessageOriginScope(SnapshotFinancialClock clock, FinancialCausalBarrier barrier,ReplayGeneration actualIdentity)
    {
        this.clock = clock ?? throw new ArgumentNullException(nameof(clock));identity=actualIdentity;
        this.barrier = barrier ?? throw new ArgumentNullException(nameof(barrier));
        if (identity != barrier.Identity||clock.RunId!=identity.RunId||clock.Generation is null||clock.Generation==Guid.Empty) throw new InvalidOperationException("REPLAY.GENERATION_FENCED");
    }

    /// <summary>Called after infrastructure bootstrap drains and before framed
    /// business startup/replay. Thereafter unknown origins fail closed.</summary>
    public void RequireFrames() => Interlocked.Exchange(ref required, 1);

    public IDisposable? Enter(IActorMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return EnterOrigin(message.Origin);
    }

    public IDisposable? EnterBatch(IReadOnlyList<IActorMessage> messages)
    {
        ArgumentNullException.ThrowIfNull(messages);
        if (messages.Count == 0) throw new ArgumentException("An admitted batch is required.", nameof(messages));
        if (messages.All(message => message.Origin?.ReplayFrameId is null)) return EnterOrigin(null);
        var origin = messages[0].Origin;
        foreach (var message in messages)
        {
            var other = message.Origin;
            if (other?.ReplayFrameId != origin?.ReplayFrameId || other?.RunId != origin?.RunId || other?.Generation != origin?.Generation ||
                other?.ClockDomainId != origin?.ClockDomainId)
                throw new InvalidDataException("REPLAY.BATCH_CONTAINS_DIFFERENT_CAUSAL_SCOPES");
        }
        return EnterOrigin(origin);
    }

    IDisposable? EnterOrigin(MessageOrigin? origin)
    {
        if (origin?.ReplayFrameId is not { } frame)
        {
            if (Volatile.Read(ref required) != 0) throw new InvalidDataException("REPLAY.MESSAGE_ORIGIN_FRAME_MISSING");
            return null;
        }
        if (origin.RunId is not { } run || origin.Generation is not { } generation || origin.ClockDomainId != clock.ClockDomainId)
            throw new InvalidDataException("REPLAY.MESSAGE_ORIGIN_SCOPE_INVALID");
        if (run != identity.RunId || generation != clock.Generation!.Value)
            throw new InvalidOperationException("REPLAY.GENERATION_OR_FRAME_FENCED");
        barrier.RequireFrame(identity, frame);
        return clock.EnterReplayFrame(run, generation, frame);
    }
}
